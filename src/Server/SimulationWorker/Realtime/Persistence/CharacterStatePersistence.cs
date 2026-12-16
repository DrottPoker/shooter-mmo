using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// Keeps the place and vitals of every player a person plays; a synthetic bot has no stored state.
// A new entity starts where the character was saved when the save names this World and the
// collision revision the worker runs, and otherwise at the World spawn; it keeps the saved health
// and mana in any World. The players whose state changed are saved at the checkpoint interval,
// lingering bodies too, since they can still lose health, at most one call at a time, and a failed
// call's players go again with the next one. When the entity of a session the worker still holds
// is removed, such as a lingering body whose time is up or whose death committed, and at shutdown,
// the final state is captured for the release that follows, whichever path runs it. A reconnect
// whose join comes after the entity went places its new entity from that state, also when
// GameService refused the release because the reconnect had rotated the session's token, and the
// new entity takes the state over. A dead player is saved as its respawn leaves it, at the World
// spawn with full health and mana, only once its death committed: before that nothing says that the
// character respawned, so a checkpoint leaves it out and the state that GameService holds stays the
// last one the character had alive. The vitals are read from combat whenever they are needed: the
// removed hooks run in reverse registration order, so this feature, added after combat, sees a
// player go while combat still holds it. Loop-confined; the checkpoint call runs in
// CharacterStateAuthorityOperations.
internal sealed class CharacterStatePersistence(
    SimulationWorkerConfig config,
    string collisionRevision,
    ActiveSimulationSessionStore sessionStore,
    SimulationEntityRegistry entityRegistry,
    CombatSystem combat,
    CharacterFinalStateStore finalStates,
    RealtimeOperationTracker operationTracker,
    CharacterStateAuthorityOperations? operations,
    ILogger logger,
    GameServiceAvailability availability,
    PresenceMetrics? metrics = null) : IRealtimeCompletionHandler
{
    private const float MaximumCoordinate = 1_000_000f;
    private const float MaximumYawDegrees = 360f;

    private readonly uint checkpointIntervalTicks = Math.Max(
        1u,
        CombatTicks.FromSeconds(
            (float)config.CharacterCheckpointInterval.TotalSeconds,
            config.MovementSimulation.TickRateHz));

    private readonly Dictionary<ulong, TrackedPlayer> players = [];

    // What a placement decided for a new entity of the session, until its join hook takes it.
    private readonly Dictionary<Guid, Placement> placements = [];
    private readonly List<Guid> abandonedPlacements = [];

    private long lastSequence;
    private uint nextCheckpointTick;
    private bool checkpointScheduled;
    private bool checkpointInFlight;

    public void AddTickPhase(SimulationTickPhases phases, SimulationTickCadence cadence)
    {
        ArgumentNullException.ThrowIfNull(cadence);
        phases.AddPeriodic(SimulationTickOrder.CharacterCheckpoint, "character checkpoint", (in SimulationTick tick) => Checkpoint(in tick, cadence));
    }

    // Where a joining session's new entity starts. A reconnect keeps its entity and its place.
    // The join places it there once the collision around the place is loaded.
    public PlayerPlace? Place(ActiveSimulationSession session)
    {
        if (session.IsSyntheticBot)
        {
            // Only the stress authority supplies a spawn. Bots have no saved character state.
            return session.SyntheticSpawn is { } spawn && spawn.CollisionRevision == collisionRevision
                && config.Places.IsInPlace(spawn.X, spawn.Z)
                ? new PlayerPlace(spawn.X, 0, spawn.Z, 0)
                : null;
        }

        if (entityRegistry.TryGetPlayerByCharacterId(session.CharacterId, out var existing)
            && existing!.Session.SimulationSessionId == session.SimulationSessionId)
        {
            return null;
        }

        DropAbandonedPlacements();
        var restored = Resolve(session);
        placements[session.SimulationSessionId] = new Placement(session.CharacterId, restored);
        if (restored is not { RestoresPosition: true } placed)
        {
            return null;
        }

        var state = placed.State;
        return new PlayerPlace(state.PositionX, state.PositionY, state.PositionZ, state.YawDegrees);
    }

    // Combat made the player a combatant with full vitals; a new entity takes the saved ones. A
    // new entity placed from the state that the session's earlier entity left takes that state
    // over, so no release sends it any more, and the next checkpoint saves it.
    public void OnPlayerJoined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        var session = entity.Session;
        if (session.IsSyntheticBot)
        {
            return;
        }

        var isNewEntity = placements.Remove(session.SimulationSessionId, out var placement);
        var restored = placement.State;
        if (isNewEntity && restored is { CapturedSequence: { } capturedSequence })
        {
            finalStates.Remove(session.CharacterId, session.SimulationSessionId, capturedSequence);
        }

        if (players.ContainsKey(entity.NetworkEntityId)
            || !combat.TryGetPlayerCombatant(entity.NetworkEntityId, out var combatant))
        {
            return;
        }

        if (isNewEntity && restored is { } state)
        {
            combat.TryRestoreVitals(combatant, state.State.Health, state.State.Mana);
        }

        players.Add(entity.NetworkEntityId, new TrackedPlayer(entity, Stopwatch.GetTimestamp())
        {
            LastSaved = isNewEntity ? restored?.Saved : null
        });
    }

    // A session whose entity went while the worker holds it, such as a lingering body's, is
    // released after this; an invalidated or replaced session is released by nobody here, so a
    // state captured for it is dropped. Combat still holds the player, because its removed hook
    // runs after this one.
    public void OnPlayerRemoved(RealtimePeerContext context, ActiveSimulationSession session, ulong entityId)
    {
        if (!players.Remove(entityId, out var player))
        {
            return;
        }

        if (IsHeld(session))
        {
            Capture(player, session);
        }
        else
        {
            finalStates.Remove(session.CharacterId, session.SimulationSessionId);
        }
    }

    public void Complete(RealtimeOperationResult completion)
    {
        if (completion is not CharacterCheckpointCompleted completed)
        {
            return;
        }

        checkpointInFlight = false;
        var confirmed = Stopwatch.GetTimestamp();
        for (var index = 0; index < completed.AnsweredCount; index++)
        {
            var entry = completed.Entries[index];
            if (players.TryGetValue(entry.EntityId, out var player)
                && player.Entity.Session.SimulationSessionId == entry.Session.SimulationSessionId)
            {
                player.LastSaved = entry.State;
                player.ConfirmedTimestamp = confirmed;
            }
        }

        // Every state of the pass is confirmed, so nothing waits that the pass saw; a change since
        // then shows at the next pass. A pass that failed leaves its players waiting.
        if (completed.AnsweredCount == completed.Entries.Count)
        {
            metrics?.ObserveOldestUnsaved(null);
        }
    }

    // Runs once the loop stopped: the state of every player whose session the worker still
    // holds goes into one last checkpoint and stays for the session's release in case that
    // checkpoint fails. A release after the worker went offline saves nothing, because going
    // offline ends the sessions.
    public async Task FlushOnShutdownAsync()
    {
        var entries = new List<CharacterCheckpointEntry>();
        foreach (var (entityId, player) in players.OrderBy(pair => pair.Key))
        {
            var session = player.Entity.Session;
            if (!IsHeld(session) || Snapshot(player) is not { } snapshot)
            {
                continue;
            }

            var sequence = ++lastSequence;
            finalStates.Capture(session.CharacterId, session.SimulationSessionId, new CharacterFinalState(sequence, snapshot));
            entries.Add(new CharacterCheckpointEntry(entityId, session, sequence, snapshot));
        }

        players.Clear();
        placements.Clear();
        if (operations is null || entries.Count == 0)
        {
            return;
        }

        if (!availability.IsAvailable)
        {
            logger.LogWarning(
                "[SIMULATION] GameService does not answer, so the place and vitals of {Count} players are not saved at shutdown; they continue from their last checkpoint.",
                entries.Count);
            return;
        }

        var answered = await operations.SendAsync(entries);
        for (var index = 0; index < answered; index++)
        {
            var entry = entries[index];
            finalStates.Remove(entry.Session.CharacterId, entry.Session.SimulationSessionId, entry.Sequence);
        }

        logger.LogInformation(
            "[SIMULATION] Saved the place and vitals of {Answered} of {Count} players at shutdown.",
            answered,
            entries.Count);
    }

    // Runs every tick and does nothing until the interval is due, so it allocates nothing per
    // player per tick. A due checkpoint waits while the previous call is in flight, and then for
    // a tick that no snapshot and no other periodic pass takes. A player whose session the worker
    // no longer holds is left out: a session that an exception in the player's own step
    // invalidated has a state that may be broken, and its entity stays until the end of the tick.
    // Returns whether the checkpoint was due.
    private bool Checkpoint(in SimulationTick tick, SimulationTickCadence cadence)
    {
        if (operations is null)
        {
            return false;
        }

        if (!checkpointScheduled)
        {
            nextCheckpointTick = tick.ServerTick + checkpointIntervalTicks;
            checkpointScheduled = true;
            return false;
        }

        // While GameService does not answer, no checkpoint goes, and one is due right after it
        // answers again.
        if (!availability.IsAvailable)
        {
            nextCheckpointTick = tick.ServerTick;
            return false;
        }

        if (checkpointInFlight
            || !CombatTicks.IsReached(tick.ServerTick, nextCheckpointTick)
            || !cadence.IsFreeFor(tick.ServerTick, nextCheckpointTick))
        {
            return false;
        }

        nextCheckpointTick = tick.ServerTick + checkpointIntervalTicks;
        List<CharacterCheckpointEntry>? entries = null;
        var oldestUnsaved = long.MaxValue;
        foreach (var entity in tick.Players)
        {
            if (!players.TryGetValue(entity.NetworkEntityId, out var player)
                || !IsHeld(entity.Session)
                || Snapshot(player) is not { } snapshot
                || player.LastSaved == snapshot)
            {
                continue;
            }

            oldestUnsaved = Math.Min(oldestUnsaved, player.ConfirmedTimestamp);
            (entries ??= []).Add(new CharacterCheckpointEntry(entity.NetworkEntityId, entity.Session, ++lastSequence, snapshot));
        }

        if (entries is null)
        {
            metrics?.ObserveOldestUnsaved(null);
            return true;
        }

        metrics?.ObserveOldestUnsaved(oldestUnsaved);

        checkpointInFlight = true;
        operationTracker.Track(operations.SendCheckpointAsync(this, entries));
        return true;
    }

    private void Capture(TrackedPlayer player, ActiveSimulationSession session)
    {
        if (Snapshot(player) is { } snapshot)
        {
            finalStates.Capture(
                session.CharacterId,
                session.SimulationSessionId,
                new CharacterFinalState(++lastSequence, snapshot));
        }
    }

    // The state as the player has it now, or as the respawn leaves a dead one whose death
    // committed; null when combat does not hold the player, when its death has not committed, or
    // for a state outside what GameService stores, which only a fault in the simulation could make.
    private CharacterStateSnapshot? Snapshot(TrackedPlayer player)
    {
        if (!combat.TryGetPlayerCombatant(player.Entity.NetworkEntityId, out var combatant))
        {
            return null;
        }

        // A death that GameService has not committed is not real yet, so nothing says
        // "respawned" for it: the state that GameService holds stays the last one the character
        // had alive, and a worker that stops or dies before the commit returns the character
        // alive with its items.
        if (!combatant.IsAlive && combat.IsDeathPending(player.Entity.Session))
        {
            return null;
        }

        CharacterStateSnapshot snapshot;
        if (combatant.IsAlive)
        {
            var state = player.Entity.Movement.State;
            snapshot = new CharacterStateSnapshot(
                state.PositionX,
                state.PositionY,
                state.PositionZ,
                state.YawDegrees,
                Math.Max(1, combatant.Health),
                combatant.Mana);
        }
        else
        {
            // What the respawn gives now, from the committed items, whose gear the death took.
            var spawn = config.MovementSpawn;
            var (health, mana) = combat.RespawnVitals(combatant);
            snapshot = new CharacterStateSnapshot(
                spawn.X,
                spawn.Y,
                spawn.Z,
                spawn.YawDegrees,
                health,
                mana);
        }

        if (IsCoordinate(snapshot.PositionX)
            && IsCoordinate(snapshot.PositionY)
            && IsCoordinate(snapshot.PositionZ)
            && float.IsFinite(snapshot.YawDegrees)
            && Math.Abs(snapshot.YawDegrees) <= MaximumYawDegrees)
        {
            return snapshot;
        }

        logger.LogWarning(
            "[SIMULATION] Did not save the state of character {CharacterId}, whose position or facing is not finite.",
            player.Entity.Session.CharacterId);
        return null;
    }

    // A state this worker captured for the session is newer than the one GameService returned:
    // GameService gives a reconnect what it saved before the session's entity went, also the
    // place and health of a body whose death committed since. A saved place counts only in this
    // World with the collision this worker runs, and only inside one of the World's places, so a
    // place that a manifest change removed starts the character at the World spawn; the saved
    // health and mana count everywhere.
    private RestoredState? Resolve(ActiveSimulationSession session)
    {
        if (finalStates.TryGet(session.CharacterId, session.SimulationSessionId, out var captured))
        {
            return new RestoredState(captured.State, RestoresPosition: true, Saved: null, captured.Sequence);
        }

        if (session.SavedState is not { } saved)
        {
            return null;
        }

        var state = new CharacterStateSnapshot(
            saved.PositionX,
            saved.PositionY,
            saved.PositionZ,
            saved.YawDegrees,
            saved.Health,
            saved.Mana);
        var restoresPosition = string.Equals(saved.WorldId, config.WorldId, StringComparison.Ordinal)
            && string.Equals(saved.CollisionRevision, collisionRevision, StringComparison.Ordinal)
            && config.Places.IsInPlace(saved.PositionX, saved.PositionZ);
        return new RestoredState(state, restoresPosition, restoresPosition ? state : null);
    }

    // A join that never finished, such as one whose peer left while it waited for the collision
    // of its place, leaves its placement behind; the next placement drops it once the worker no
    // longer holds its session.
    private void DropAbandonedPlacements()
    {
        abandonedPlacements.Clear();
        foreach (var (sessionId, placement) in placements)
        {
            if (!sessionStore.TryGet(placement.CharacterId, out var current)
                || current!.SimulationSessionId != sessionId)
            {
                abandonedPlacements.Add(sessionId);
            }
        }

        foreach (var sessionId in abandonedPlacements)
        {
            placements.Remove(sessionId);
        }
    }

    private bool IsHeld(ActiveSimulationSession session)
    {
        return sessionStore.TryGet(session.CharacterId, out var current)
            && current!.SimulationSessionId == session.SimulationSessionId;
    }

    private static bool IsCoordinate(float value)
    {
        return float.IsFinite(value) && Math.Abs(value) <= MaximumCoordinate;
    }

    // State restores the vitals and, when RestoresPosition, the place. Saved is what GameService
    // holds as far as the worker knows, so an unchanged player is not saved again.
    // CapturedSequence names the captured final state that State came from.
    private readonly record struct RestoredState(
        CharacterStateSnapshot State,
        bool RestoresPosition,
        CharacterStateSnapshot? Saved,
        long? CapturedSequence = null);

    private readonly record struct Placement(Guid CharacterId, RestoredState? State);

    private sealed class TrackedPlayer(PlayerSimulationEntity entity, long confirmedTimestamp)
    {
        public PlayerSimulationEntity Entity { get; } = entity;

        // What GameService holds for the character as far as the worker knows, or null.
        public CharacterStateSnapshot? LastSaved { get; set; }

        // When GameService last confirmed a state of the player, or when it joined: how long a
        // change that is not saved yet has been waiting.
        public long ConfirmedTimestamp { get; set; } = confirmedTimestamp;
    }
}
