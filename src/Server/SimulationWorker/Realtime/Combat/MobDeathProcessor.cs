using Microsoft.Extensions.Logging;
using Mmorpg.Server.Common.Identity;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Quests;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed record MobCorpseCreated(MobDeath Death, MobDeathCorpse Corpse, MobCorpseCreationResult Result)
    : RealtimeOperationResult(RealtimePeerContext.System);

// The quest items that a new corpse holds for its owner, which the owner is told about.
internal sealed record MobCorpseQuestDrops(
    Guid OwnerCharacterId,
    Guid CorpseId,
    string SourceActorDefinitionId,
    IReadOnlyList<MobCorpseQuestDropSeed> Drops);

// One corpse that a Mob death leaves: the loot of one credited player, or loot for everyone,
// and the quest drops rolled for its owner.
internal sealed class MobDeathCorpse(
    Guid corpseId,
    Guid? ownerCharacterId,
    IReadOnlyList<MobCorpseLootSeed> loot,
    IReadOnlyList<MobCorpseQuestDropSeed> questDrops)
{
    public Guid CorpseId { get; } = corpseId;

    public Guid? OwnerCharacterId { get; } = ownerCharacterId;

    public IReadOnlyList<MobCorpseLootSeed> Loot { get; } = loot;

    public IReadOnlyList<MobCorpseQuestDropSeed> QuestDrops { get; } = questDrops;

    public int Attempts { get; set; }

    // While set, the creation waits for a retry, or for GameService.
    public uint? RetryAtTick { get; set; }

    // Created, or never to be created.
    public bool Finished { get; set; }

    // GameService's available time at the death, from which the retry horizon counts.
    public TimeSpan StartedAt { get; init; }
}

// One Mob death between its lethal hit and its despawn.
internal sealed class MobDeath(
    Combatant combatant,
    WorldActorRuntimeState actor,
    Guid deathEventId,
    IReadOnlyList<MobKillCredit> credits,
    IReadOnlyList<MobDeathCorpse> corpses)
{
    public Combatant Combatant { get; } = combatant;

    public WorldActorRuntimeState Actor { get; } = actor;

    public Guid DeathEventId { get; } = deathEventId;

    // The players the Mob credits with its kill.
    public IReadOnlyList<MobKillCredit> Credits { get; } = credits;

    // Every corpse of the death shares it, so every viewer sees one body.
    public Guid LootGroupId => MobDeathProcessor.LootGroupIdOf(DeathEventId);

    public IReadOnlyList<MobDeathCorpse> Corpses { get; } = corpses;

    public int OpenRolls { get; set; }

    public bool IsFinished => Corpses.All(corpse => corpse.Finished);
}

// A tagged Mob divides one roll between its credited characters. A boss rolls once per owner.
// Quest drops are personal. Every share is a separate protected corpse, live on the worker or
// durable in GameService, and its creation retries with the same corpse id until it succeeds.
// Once every corpse exists, the actor despawns, and its spawn instance respawns after the
// respawn profile's delay. A death whose rolls are empty, or whose quest drops its owner no
// longer needs, leaves no corpse. A creation that needs GameService waits while GameService does
// not answer and goes as soon as it answers again, and one that does not succeed within the retry
// horizon, counted only while GameService answers, is given up. Loop-confined; corpse creation
// runs off the loop.
internal sealed class MobDeathProcessor(
    SimulationWorkerConfig config,
    RealtimeSimulationClock clock,
    WorldActorStore? worldActorStore,
    WorldActorTimerQueue timers,
    IReadOnlyList<WorldActorLootProfileDefinition> lootProfiles,
    IReadOnlyList<WorldActorRespawnProfileDefinition> respawnProfiles,
    CombatantRegistry combatants,
    EntityPresenceReplicator presence,
    MobCorpseLifecycleService? corpses,
    RealtimeCompletionQueue completions,
    RealtimeOperationTracker operationTracker,
    ICombatRandom random,
    ILogger logger,
    GameServiceAvailability availability,
    QuestDropRoller? questDropRoller = null) : IRealtimeCompletionHandler
{
    // The kind of the operation that the retry horizon gives up, as logs and metrics name it.
    public const string MobCorpseOperationKind = "mob_corpse";

    private readonly Dictionary<string, WorldActorLootProfileDefinition> loot = lootProfiles
        .ToDictionary(profile => profile.Id, StringComparer.Ordinal);
    private readonly Dictionary<string, WorldActorRespawnProfileDefinition> respawn = respawnProfiles
        .ToDictionary(profile => profile.Id, StringComparer.Ordinal);
    private readonly Dictionary<Guid, MobDeath> deaths = [];
    private readonly Dictionary<Guid, WorldActorRuntimeState> pendingRespawns = [];
    private readonly List<MobDeath> deathBuffer = [];
    private readonly List<MobDeath> despawnsAfterFlush = [];

    // Hears every Mob that respawned, so combat and presence add it.
    public Action<WorldActorRuntimeState>? Respawned { get; set; }

    // Hears every Mob that left the world, so its brain stops.
    public Action<ulong>? Despawned { get; set; }

    // Hears every created corpse that holds quest items for its owner.
    public Action<MobCorpseQuestDrops>? QuestDropsPlaced { get; set; }

    public PartyLootRolls Rolls { get; } = new(clock, random, config.MovementSimulation.TickRateHz);

    public int PendingDeaths => deaths.Count;

    public int GoldFor(WorldActorRuntimeState actor) =>
        string.IsNullOrEmpty(actor.Definition.LootProfileId) ? 0 : loot.GetValueOrDefault(actor.Definition.LootProfileId)?.Gold ?? 0;

    // The corpse of a death that leaves one, and the id that every corpse of the death shares.
    public static Guid LootGroupIdOf(Guid deathEventId)
    {
        return ScopedGuid.Create("mob-corpse", deathEventId);
    }

    // A rejection that the same corpse request can never get past: its source, authority, or
    // persistence is invalid, GameService refused its content, such as a quest drop that is not
    // a protected quest item, or the request itself is malformed. Every other answer retries,
    // because it may pass once the worker's lease or the database recovers.
    public static bool IsFinalCorpseRejection(string code)
    {
        return code is "mob_corpse_source_invalid"
            or "mob_corpse_authority_invalid"
            or "mob_corpse_persistence_invalid"
            or "mob_corpse_invalid"
            or "item_simulation_operation_invalid";
    }

    public void Begin(Combatant combatant, IReadOnlyList<MobKillCredit> credits)
    {
        var actor = combatant.Actor!;
        if (deaths.ContainsKey(actor.RuntimeActorId))
        {
            return;
        }

        var deathEventId = ScopedGuid.Create("mob-death", actor.RuntimeActorId);
        var planned = new List<MobDeathCorpse>();
        var death = new MobDeath(combatant, actor, deathEventId, credits, planned);
        if (corpses is not null)
        {
            PlanCorpses(death, planned);
        }

        if (death.Corpses.Count == 0)
        {
            // Viewers receive the lethal hit and the death before the despawn.
            despawnsAfterFlush.Add(death);
            return;
        }

        deaths.Add(actor.RuntimeActorId, death);
        if (death.OpenRolls == 0)
        {
            CreateShares(death);
        }
    }

    private void CreateShares(MobDeath death)
    {
        foreach (var corpse in death.Corpses)
        {
            if (corpse.Loot.Count == 0 && corpse.QuestDrops.Count == 0)
            {
                corpse.Finished = true;
                continue;
            }

            Create(death, corpse);
        }
    }

    // Retries durable corpses that did not commit yet; one that needs GameService waits while it
    // does not answer.
    public void ProcessTick()
    {
        Rolls.ProcessTick();
        if (deaths.Count == 0)
        {
            return;
        }

        deathBuffer.Clear();
        deathBuffer.AddRange(deaths.Values);
        var gameServiceAvailable = availability.IsAvailable;
        foreach (var death in deathBuffer)
        {
            foreach (var corpse in death.Corpses)
            {
                if (!corpse.Finished
                    && corpse.RetryAtTick is { } retry
                    && CombatTicks.IsReached(clock.ServerTick, retry)
                    && (gameServiceAvailable || !NeedsGameService(death, corpse)))
                {
                    corpse.RetryAtTick = null;
                    Create(death, corpse);
                }
            }
        }
    }

    // Despawns the Mobs without a corpse that died this tick, after the tick's combat
    // state and events reached their viewers.
    public void DespawnAfterFlush()
    {
        foreach (var death in despawnsAfterFlush)
        {
            Despawn(death);
        }

        despawnsAfterFlush.Clear();
    }

    public void Respawn(WorldActorTimer timer)
    {
        if (worldActorStore is null || !pendingRespawns.Remove(timer.RuntimeActorId, out var previous))
        {
            return;
        }

        var actor = worldActorStore.Respawn(previous);
        Respawned?.Invoke(actor);
    }

    public void Complete(RealtimeOperationResult completion)
    {
        if (completion is not MobCorpseCreated created
            || !deaths.TryGetValue(created.Death.Actor.RuntimeActorId, out var death)
            || !ReferenceEquals(death, created.Death))
        {
            return;
        }

        var corpse = created.Corpse;
        if (created.Result.Succeeded)
        {
            corpse.Finished = true;
            if (corpse.OwnerCharacterId is Guid ownerCharacterId && created.Result.QuestDrops.Count > 0)
            {
                QuestDropsPlaced?.Invoke(new MobCorpseQuestDrops(
                    ownerCharacterId,
                    corpse.CorpseId,
                    death.Actor.Definition.Id,
                    created.Result.QuestDrops));
            }
        }
        else
        {
            var error = created.Result.Error!;
            logger.LogWarning(
                "[SIMULATION] Corpse {CorpseId} of Mob {ActorDefinitionId} ({RuntimeActorId}) was not created on attempt {Attempt}: {Code}.",
                corpse.CorpseId,
                death.Actor.Definition.Id,
                death.Actor.RuntimeActorId,
                corpse.Attempts,
                error.Code);
            if (IsFinalCorpseRejection(error.Code))
            {
                // The Mob can never get this corpse, so it leaves without it.
                corpse.Finished = true;
            }
            else if (availability.AvailableTime - corpse.StartedAt >= config.UncertainOperationRetryHorizon)
            {
                AbandonCorpse(death, corpse, error.Code);
            }
            else
            {
                corpse.RetryAtTick = clock.ServerTick + Backoff(corpse.Attempts);
            }
        }

        if (death.IsFinished)
        {
            deaths.Remove(death.Actor.RuntimeActorId);
            Despawn(death);
        }
    }

    public void Clear()
    {
        Rolls.Clear();
        deaths.Clear();
        despawnsAfterFlush.Clear();
        pendingRespawns.Clear();
    }

    private void PlanCorpses(MobDeath death, List<MobDeathCorpse> planned)
    {
        var actor = death.Actor;
        var credits = death.Credits;
        var profile = string.IsNullOrEmpty(actor.Definition.LootProfileId)
            ? null
            : loot.GetValueOrDefault(actor.Definition.LootProfileId);
        var personal = actor.Definition.KillCredit == WorldActorKillCreditIds.Contributors;
        if (credits.Count == 0 || (!personal && credits.Count == 1))
        {
            Add(death.LootGroupId, credits.Count == 1 ? credits[0] : null, MobLootRoller.Roll(profile, random));
            return;
        }

        if (personal)
        {
            foreach (var credit in credits)
            {
                Add(ShareId(credit), credit, MobLootRoller.Roll(profile, random));
            }

            return;
        }

        var tag = death.Combatant.PartyTag!;
        var shares = credits.Select(_ => new List<MobCorpseLootSeed>()).ToArray();
        foreach (var entry in MobLootRoller.Roll(profile, random))
        {
            if (!entry.Rare)
            {
                shares[tag.Rotation.NextItem(tag, credits)].Add(entry);
                continue;
            }

            death.OpenRolls++;
            Rolls.Start(tag, credits, entry, winner =>
            {
                shares[winner].Add(entry);
                if (--death.OpenRolls == 0)
                {
                    CreateShares(death);
                }
            });
        }

        // Capture the quest candidates now, even if a player disconnects before a roll ends.
        for (var index = 0; index < credits.Count; index++)
        {
            var owner = credits[index];
            Add(ShareId(owner), owner, shares[index]);
        }

        Guid ShareId(MobKillCredit credit) =>
            ScopedGuid.Create("mob-corpse:" + credit.CharacterId.ToString("N"), death.DeathEventId);

        void Add(Guid id, MobKillCredit? owner, IReadOnlyList<MobCorpseLootSeed> items)
        {
            var share = PlanCorpse(id, actor, owner, items, death.OpenRolls > 0);
            if (share is not null)
            {
                planned.Add(share);
            }
        }
    }

    // The owner rolls the Mob's quest drops while the Mob's own loot leaves room in the corpse.
    // GameService keeps the ones the owner still needs before they fill that room, so a drop that
    // is not needed never takes the place of one that is. A corpse without either is not created.
    private MobDeathCorpse? PlanCorpse(
        Guid corpseId,
        WorldActorRuntimeState actor,
        MobKillCredit? owner,
        IReadOnlyList<MobCorpseLootSeed> loot,
        bool pending)
    {
        var ownerSession = owner is { } credit
            && combatants.TryGet(credit.EntityId, out var combatant)
            && combatant.Player?.Session is { } session
            && session.CharacterId == credit.CharacterId
                ? session
                : null;
        IReadOnlyList<MobCorpseQuestDropSeed> questDrops =
            ownerSession is null || questDropRoller is null || loot.Count >= WorldActorCorpseRules.MaximumLootEntries
                ? []
                : questDropRoller.Roll(ownerSession, actor.Definition.Id, random)
                    .Take(WorldActorCorpseRules.MaximumQuestDropCandidates)
                    .ToArray();
        return !pending && loot.Count == 0 && questDrops.Count == 0
            ? null
            : new MobDeathCorpse(corpseId, owner?.CharacterId, loot, questDrops)
            {
                StartedAt = availability.AvailableTime
            };
    }

    // A durable corpse is created in GameService, and a live one asks it which quest drops its
    // owner still needs; a live corpse without quest drops is laid out on the worker alone.
    private static bool NeedsGameService(MobDeath death, MobDeathCorpse corpse)
    {
        return corpse.QuestDrops.Count > 0
            || !string.Equals(
                death.Actor.Definition.CorpsePersistenceMode,
                WorldActorCorpsePersistenceModeIds.Live,
                StringComparison.Ordinal);
    }

    // The Mob leaves without this corpse.
    private void AbandonCorpse(MobDeath death, MobDeathCorpse corpse, string code)
    {
        corpse.Finished = true;
        availability.RecordAbandonedOperation(MobCorpseOperationKind);
        logger.LogError(
            "[SIMULATION] Gave up the {OperationKind} operation {OperationId} for corpse {CorpseId} of Mob {ActorDefinitionId} after {Attempts} attempts, the last with {Code}: it did not succeed within the retry horizon of {Horizon} while GameService answered, so the Mob leaves without it.",
            MobCorpseOperationKind,
            ScopedGuid.Create("mob-corpse-create", corpse.CorpseId),
            corpse.CorpseId,
            death.Actor.Definition.Id,
            corpse.Attempts,
            code,
            config.UncertainOperationRetryHorizon);
    }

    // While GameService does not answer, a creation that needs it holds its place, due at once.
    private void Create(MobDeath death, MobDeathCorpse corpse)
    {
        if (!availability.IsAvailable && NeedsGameService(death, corpse))
        {
            corpse.RetryAtTick = clock.ServerTick;
            return;
        }

        corpse.Attempts++;
        operationTracker.Track(CreateAsync(death, corpse));
    }

    private async Task CreateAsync(MobDeath death, MobDeathCorpse corpse)
    {
        MobCorpseCreationResult result;
        try
        {
            result = await corpses!.CreateAsync(
                new CreateMobCorpseRequest(
                    death.DeathEventId,
                    corpse.CorpseId,
                    death.LootGroupId,
                    death.Actor.RuntimeActorId,
                    corpse.Loot,
                    corpse.OwnerCharacterId)
                {
                    QuestDrops = corpse.QuestDrops
                },
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "[SIMULATION] Unhandled error while creating the corpse of Mob {RuntimeActorId}.",
                death.Actor.RuntimeActorId);
            result = MobCorpseCreationResult.Rejected(new SimulationWorkerErrorResponse(
                "mob_corpse_creation_failed",
                "SimulationWorker could not create the Mob corpse."));
        }

        completions.Post(this, new MobCorpseCreated(death, corpse, result));
    }

    // The actor leaves every view, and its spawn instance returns after the delay.
    private void Despawn(MobDeath death)
    {
        var actor = death.Actor;
        combatants.Remove(actor.NetworkEntityId, out _);
        Despawned?.Invoke(actor.NetworkEntityId);
        if (worldActorStore is null || !worldActorStore.TryDespawn(actor.NetworkEntityId, out _))
        {
            return;
        }

        presence.BroadcastWorldActorDespawn(actor, "died");
        if (string.IsNullOrEmpty(actor.Definition.RespawnProfileId)
            || !respawn.TryGetValue(actor.Definition.RespawnProfileId, out var profile))
        {
            return;
        }

        pendingRespawns[actor.RuntimeActorId] = actor;
        timers.Schedule(
            clock.ServerTick + Math.Max(1u, CombatTicks.FromSeconds(profile.DelaySeconds, config.MovementSimulation.TickRateHz)),
            actor.RuntimeActorId,
            0,
            WorldActorTimerKind.MobRespawn);
    }

    // 0.5 s, doubling up to 10 s.
    private uint Backoff(int attempts)
    {
        var seconds = Math.Min(10d, 0.5d * Math.Pow(2d, Math.Max(0, attempts - 1)));
        return Math.Max(1u, (uint)Math.Ceiling(seconds * config.MovementSimulation.TickRateHz));
    }
}
