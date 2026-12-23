using System.Diagnostics.CodeAnalysis;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Sessions;

// The sessions the worker holds, by character, and the one lease that they all live on, which
// GameService renews with every registry heartbeat. The lease counts from the send time of the
// heartbeat, on the monotonic clock of the time provider, so a step of the host's wall clock
// neither drops every session at once nor extends the lease beyond GameService's.
public sealed class ActiveSimulationSessionStore(TimeProvider? timeProvider = null, PresenceMetrics? metrics = null)
{
    // An invalidation is only read by a peer that still holds the session, which happens
    // on the next tick, so entries of detached sessions are dropped after this window.
    public static readonly TimeSpan InvalidationRetention = TimeSpan.FromMinutes(1);

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;
    private readonly object syncRoot = new();
    private readonly Dictionary<Guid, ActiveSimulationSession> sessionsByCharacterId = [];
    private readonly Dictionary<Guid, StoredInvalidation> invalidationsBySimulationSessionId = [];

    // The current sessions whose account session ended, with GameService's code for the end. Such
    // a session stays current: only its connection ends, and its body stays.
    private readonly Dictionary<Guid, string> accountSessionEndsBySimulationSessionId = [];
    private int accountSessionEndCount;
    private DateTime nextInvalidationPruneUtc = DateTime.MinValue;

    // Not granted yet while the epoch is 0. No join is accepted before the first registry
    // heartbeat was answered, so a store without a lease holds no session that it could end.
    private long leaseEpoch;
    private long leaseStartedTimestamp;
    private TimeSpan leaseDuration;

    // The revisions of the applied session changes that GameService has not been told of.
    private readonly Dictionary<Guid, long> changeConfirmations = [];

    // The joins that consume a ticket now, by the order they began, and the refusals of a
    // session generation's credentials that wait for them.
    private readonly SortedSet<long> joinsInFlight = [];
    private readonly List<WaitingRefusal> waitingRefusals = [];
    private long lastJoin;

    public int PendingInvalidationCount
    {
        get
        {
            lock (syncRoot)
            {
                return invalidationsBySimulationSessionId.Count;
            }
        }
    }

    // A new generation of a session comes from a ticket of a valid account session, so it carries
    // no account session end. Two joins of one session may consume their tickets at GameService in
    // one order and register here in the other, since the work after the consumption differs, so
    // a generation that GameService issued before the one held is refused, and the held one stays
    // untouched.
    public ActiveSimulationSessionRegistration Register(ActiveSimulationSession session)
    {
        lock (syncRoot)
        {
            if (session.LeaseEpoch < leaseEpoch)
            {
                return ActiveSimulationSessionRegistration.StaleLease;
            }

            if (sessionsByCharacterId.TryGetValue(session.CharacterId, out var held)
                && held.SimulationSessionId == session.SimulationSessionId
                && session.Generation > 0
                && session.Generation < held.Generation)
            {
                return ActiveSimulationSessionRegistration.StaleGeneration;
            }

            invalidationsBySimulationSessionId.Remove(session.SimulationSessionId);
            if (!sessionsByCharacterId.TryGetValue(session.CharacterId, out var existingSession))
            {
                sessionsByCharacterId.Add(session.CharacterId, session);
                return ActiveSimulationSessionRegistration.Joined;
            }

            if (existingSession.SimulationSessionId == session.SimulationSessionId)
            {
                ForgetAccountSessionEndLocked(session.SimulationSessionId);
                sessionsByCharacterId[session.CharacterId] = session with
                {
                    BlockRevision = Math.Max(session.BlockRevision, existingSession.BlockRevision),
                    BlockedAccounts = session.BlockRevision < existingSession.BlockRevision
                        ? existingSession.BlockedAccounts : session.BlockedAccounts,
                    JoinedAt = existingSession.JoinedAt,
                    IsReconnect = true
                };
                return ActiveSimulationSessionRegistration.Reconnected;
            }

            // GameService gives a character a second session only after the first one was over, so
            // a session of a newer lease says that the lease of the held one ran out.
            if (IsLeaseOver() || existingSession.LeaseEpoch < session.LeaseEpoch)
            {
                ForgetAccountSessionEndLocked(existingSession.SimulationSessionId);
                StoreInvalidation(existingSession.SimulationSessionId, SessionExpiredInvalidation());
                metrics?.RecordSessionEnded(PresenceMetrics.SessionLeaseExpired);
                sessionsByCharacterId[session.CharacterId] = session;
                return ActiveSimulationSessionRegistration.ReplacedExpired;
            }

            return ActiveSimulationSessionRegistration.Conflict;
        }
    }

    public bool TryGet(Guid characterId, out ActiveSimulationSession? session)
    {
        lock (syncRoot)
        {
            return sessionsByCharacterId.TryGetValue(characterId, out session);
        }
    }

    // The store's monotonic clock, from which the lease counts: whoever sends the request that
    // renews the lease takes the timestamp right before it sends.
    public long GetTimestamp()
    {
        return time.GetTimestamp();
    }

    // GameService renewed the session lease with the heartbeat that was sent at the timestamp. An
    // epoch that grew says that the lease before it ran out at GameService, which released every
    // session of it for good, so those end here too, whatever this clock says. Returns how many.
    public int RenewLease(long epoch, long requestedTimestamp, TimeSpan duration)
    {
        lock (syncRoot)
        {
            leaseStartedTimestamp = requestedTimestamp;
            leaseDuration = duration;
            if (epoch <= leaseEpoch)
            {
                return 0;
            }

            leaseEpoch = epoch;
            var released = sessionsByCharacterId.Values.Where(session => session.LeaseEpoch < epoch).ToArray();
            foreach (var session in released)
            {
                ExpireLocked(session);
            }

            return released.Length;
        }
    }

    // Applies what GameService says changed for the sessions, and remembers to confirm it. A change
    // holds for one generation of its session: one for a generation that the worker does not hold,
    // such as that of a join in flight, is neither applied nor confirmed, and comes again. Returns
    // the sessions whose account session ended with a change, with GameService's code for the end.
    public IReadOnlyList<KeyValuePair<Guid, string>> ApplyChanges(IReadOnlyList<SimulationSessionChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Count == 0)
        {
            return [];
        }

        var accountSessionEnds = new List<KeyValuePair<Guid, string>>();
        lock (syncRoot)
        {
            var characterIds = sessionsByCharacterId.Values.ToDictionary(
                session => session.SimulationSessionId,
                session => session.CharacterId);
            foreach (var change in changes)
            {
                if (!characterIds.TryGetValue(change.SimulationSessionId, out var characterId)
                    || sessionsByCharacterId[characterId] is not { } session
                    || session.Generation != change.SessionGeneration)
                {
                    continue;
                }

                sessionsByCharacterId[characterId] = WithFacts(session, change.Facts);
                if (change.Facts.AccountSessionEnded is { } code
                    && MarkAccountSessionEndedLocked(change.SimulationSessionId, code))
                {
                    accountSessionEnds.Add(new(change.SimulationSessionId, code));
                }

                changeConfirmations[change.SimulationSessionId] = change.Revision;
            }
        }

        return accountSessionEnds;
    }

    // The applied changes that the next heartbeat confirms.
    public IReadOnlyList<SimulationSessionChangeConfirmation> ListChangeConfirmations(int maximum)
    {
        lock (syncRoot)
        {
            return changeConfirmations
                .Take(maximum)
                .Select(confirmation => new SimulationSessionChangeConfirmation(confirmation.Key, confirmation.Value))
                .ToArray();
        }
    }

    // GameService answered the heartbeat that confirmed them.
    public void ForgetChangeConfirmations(IReadOnlyList<SimulationSessionChangeConfirmation> delivered)
    {
        ArgumentNullException.ThrowIfNull(delivered);
        lock (syncRoot)
        {
            foreach (var confirmation in delivered)
            {
                if (changeConfirmations.TryGetValue(confirmation.SimulationSessionId, out var revision)
                    && revision == confirmation.Revision)
                {
                    changeConfirmations.Remove(confirmation.SimulationSessionId);
                }
            }
        }
    }

    // Applies the facts that differed from what the worker sent of the session. A change that
    // arrived since then may be newer than the answer, so its mute and block filter stay; the next
    // comparison settles them. Returns the code of an account session end that was news.
    public string? ApplyComparedFacts(ActiveSimulationSession sent, SimulationSessionFacts facts)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(facts);
        lock (syncRoot)
        {
            if (!IsCurrentGenerationLocked(sent.CharacterId, sent.SimulationSessionId, sent.SimulationSessionToken))
            {
                return null;
            }

            var session = sessionsByCharacterId[sent.CharacterId];
            if (session.BlockRevision == sent.BlockRevision && session.ChatMutedUntil == sent.ChatMutedUntil)
            {
                sessionsByCharacterId[sent.CharacterId] = WithFacts(session, facts);
            }

            return facts.AccountSessionEnded is { } code && MarkAccountSessionEndedLocked(sent.SimulationSessionId, code)
                ? code
                : null;
        }
    }

    // Whether the exact session generation is held and the lease has not run out. A lease that ran
    // out ends the session here: it is removed, and its invalidation says session_expired.
    public bool IsCurrent(ActiveSimulationSession expectedSession)
    {
        lock (syncRoot)
        {
            if (!sessionsByCharacterId.TryGetValue(expectedSession.CharacterId, out var current)
                || current.SimulationSessionId != expectedSession.SimulationSessionId
                || !string.Equals(
                    current.SimulationSessionToken,
                    expectedSession.SimulationSessionToken,
                    StringComparison.Ordinal))
            {
                return false;
            }

            if (!IsLeaseOver())
            {
                return true;
            }

            ExpireLocked(current);
            return false;
        }
    }

    // Whether the session is its character's current generation, whatever the local lease says.
    public bool IsCurrentGeneration(ActiveSimulationSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (syncRoot)
        {
            return IsCurrentGenerationLocked(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken);
        }
    }

    // Runs the action unless a newer generation of the session is registered, and says whether it
    // ran. The state that the worker keeps per character belongs to the session, not to one
    // generation of it, and a join that registers a newer generation fills it in right after it
    // registered. So whoever ends an entity of an older generation removes that state only through
    // here: the check and the action are one step against Register, which takes the same lock, and
    // the state that a newer generation stores stays. The action runs under the lock, so it may
    // take the locks of the per-character stores, which never call back into this store.
    public bool RunUnlessSuperseded(ActiveSimulationSession session, Action action)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(action);
        lock (syncRoot)
        {
            if (sessionsByCharacterId.TryGetValue(session.CharacterId, out var current)
                && current.SimulationSessionId == session.SimulationSessionId
                && !string.Equals(current.SimulationSessionToken, session.SimulationSessionToken, StringComparison.Ordinal))
            {
                return false;
            }

            action();
            return true;
        }
    }

    // Records that the account session of the current session generation ended, with GameService's
    // code for the end. The session stays current. True only when this call recorded it: false
    // when the generation is not the current one or its end was recorded already, whose code stays.
    public bool MarkAccountSessionEnded(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        lock (syncRoot)
        {
            if (!IsCurrentGenerationLocked(characterId, simulationSessionId, simulationSessionToken))
            {
                return false;
            }

            return MarkAccountSessionEndedLocked(simulationSessionId, code);
        }
    }

    private bool MarkAccountSessionEndedLocked(Guid simulationSessionId, string code)
    {
        if (!accountSessionEndsBySimulationSessionId.TryAdd(simulationSessionId, code))
        {
            return false;
        }

        Volatile.Write(ref accountSessionEndCount, accountSessionEndsBySimulationSessionId.Count);
        return true;
    }

    // GameService's code for the end of the account session of the session's current generation,
    // which the loop reads for every connected peer, so it takes no lock while no account session
    // ended.
    public bool TryGetAccountSessionEnd(ActiveSimulationSession session, [NotNullWhen(true)] out string? code)
    {
        ArgumentNullException.ThrowIfNull(session);
        code = null;
        if (Volatile.Read(ref accountSessionEndCount) == 0)
        {
            return false;
        }

        lock (syncRoot)
        {
            return IsCurrentGenerationLocked(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken)
                && accountSessionEndsBySimulationSessionId.TryGetValue(session.SimulationSessionId, out code);
        }
    }

    // True when a reconnect re-registered the same session with a newer token, so the
    // older connection must detach without removing the shared entity or carry state.
    public bool IsSupersededByReconnect(ActiveSimulationSession session)
    {
        lock (syncRoot)
        {
            return sessionsByCharacterId.TryGetValue(session.CharacterId, out var current)
                && current.SimulationSessionId == session.SimulationSessionId
                && !string.Equals(
                    current.SimulationSessionToken,
                    session.SimulationSessionToken,
                    StringComparison.Ordinal);
        }
    }

    public bool RefreshCarryState(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        PlayerCarryState carryState)
    {
        ArgumentNullException.ThrowIfNull(carryState);
        lock (syncRoot)
        {
            if (!sessionsByCharacterId.TryGetValue(characterId, out var session)
                || session.SimulationSessionId != simulationSessionId
                || !string.Equals(
                    session.SimulationSessionToken,
                    simulationSessionToken,
                    StringComparison.Ordinal))
            {
                return false;
            }

            sessionsByCharacterId[characterId] = session with { CarryState = carryState };
            return true;
        }
    }

    public bool Remove(Guid characterId, Guid simulationSessionId, string simulationSessionToken)
    {
        lock (syncRoot)
        {
            if (!sessionsByCharacterId.TryGetValue(characterId, out var session)
                || session.SimulationSessionId != simulationSessionId
                || !string.Equals(
                    session.SimulationSessionToken,
                    simulationSessionToken,
                    StringComparison.Ordinal))
            {
                return false;
            }

            invalidationsBySimulationSessionId.Remove(simulationSessionId);
            ForgetAccountSessionEndLocked(simulationSessionId);
            return sessionsByCharacterId.Remove(characterId);
        }
    }

    public bool Invalidate(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        string code,
        string message)
    {
        lock (syncRoot)
        {
            return InvalidateLocked(characterId, simulationSessionId, simulationSessionToken, code, message);
        }
    }

    // A join consumes a ticket from now on until EndJoin. Consuming the ticket of a reconnect
    // rotates the token of its session at GameService before the join registers the new token
    // here, so GameService may refuse the old token of a session that goes on.
    public long BeginJoin()
    {
        lock (syncRoot)
        {
            var join = ++lastJoin;
            joinsInFlight.Add(join);
            return join;
        }
    }

    // The join registered its session or failed. A refused generation that waited only for joins
    // that ended now ends, unless one of them registered a newer generation of its session.
    public void EndJoin(long join)
    {
        List<WaitingRefusal>? ended = null;
        lock (syncRoot)
        {
            if (!joinsInFlight.Remove(join))
            {
                return;
            }

            var oldestInFlight = joinsInFlight.Count == 0 ? long.MaxValue : joinsInFlight.Min;
            for (var index = waitingRefusals.Count - 1; index >= 0; index--)
            {
                var refusal = waitingRefusals[index];
                if (refusal.LastJoinBefore >= oldestInFlight)
                {
                    continue;
                }

                waitingRefusals.RemoveAt(index);
                if (InvalidateLocked(
                        refusal.CharacterId,
                        refusal.SimulationSessionId,
                        refusal.SimulationSessionToken,
                        refusal.Code,
                        refusal.Message))
                {
                    (ended ??= []).Add(refusal);
                }
            }
        }

        if (ended is not null)
        {
            foreach (var refusal in ended)
            {
                refusal.Ended?.Invoke();
            }
        }
    }

    // GameService refused the credentials of the session generation: it ended the session, or a
    // reconnect consumed its ticket, which rotated the token there before the reconnect's join
    // registers the new token here. Only a join of this worker consumes a ticket of a session that
    // it holds, so the generation ends at once while no join is in flight, and otherwise once
    // every join that was in flight has ended, unless one of them registered a newer generation
    // of the session, which goes on. Ended runs when the generation ends this way, outside the
    // store's lock.
    public SessionCredentialsRefusal RefuseCredentials(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        string code,
        string message,
        Action? ended = null)
    {
        lock (syncRoot)
        {
            if (!IsCurrentGenerationLocked(characterId, simulationSessionId, simulationSessionToken))
            {
                return SessionCredentialsRefusal.EarlierGeneration;
            }

            if (joinsInFlight.Count > 0)
            {
                waitingRefusals.Add(new WaitingRefusal(
                    characterId,
                    simulationSessionId,
                    simulationSessionToken,
                    code,
                    message,
                    lastJoin,
                    ended));
                return SessionCredentialsRefusal.WaitsForJoins;
            }

            InvalidateLocked(characterId, simulationSessionId, simulationSessionToken, code, message);
        }

        ended?.Invoke();
        return SessionCredentialsRefusal.Ended;
    }

    private bool InvalidateLocked(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        string code,
        string message)
    {
        if (!IsCurrentGenerationLocked(characterId, simulationSessionId, simulationSessionToken))
        {
            return false;
        }

        sessionsByCharacterId.Remove(characterId);
        ForgetAccountSessionEndLocked(simulationSessionId);
        StoreInvalidation(
            simulationSessionId,
            new ActiveSimulationSessionInvalidation(code, message));
        metrics?.RecordSessionEnded(PresenceMetrics.SessionInvalidated);
        return true;
    }

    public bool TryTakeInvalidation(
        Guid simulationSessionId,
        out ActiveSimulationSessionInvalidation? invalidation)
    {
        lock (syncRoot)
        {
            if (!invalidationsBySimulationSessionId.Remove(simulationSessionId, out var stored))
            {
                invalidation = null;
                return false;
            }

            invalidation = stored.Invalidation;
            return true;
        }
    }

    public int PruneInvalidations(DateTime recordedBeforeUtc)
    {
        lock (syncRoot)
        {
            return PruneInvalidationsLocked(recordedBeforeUtc);
        }
    }

    public IReadOnlyCollection<ActiveSimulationSession> ListActiveSessions()
    {
        lock (syncRoot)
        {
            return sessionsByCharacterId.Values.ToArray();
        }
    }

    // Every session with whether its account session is known to have ended, at one moment.
    public IReadOnlyList<KeyValuePair<ActiveSimulationSession, bool>> ListForComparison()
    {
        lock (syncRoot)
        {
            return sessionsByCharacterId.Values
                .Select(session => new KeyValuePair<ActiveSimulationSession, bool>(
                    session,
                    accountSessionEndsBySimulationSessionId.ContainsKey(session.SimulationSessionId)))
                .ToArray();
        }
    }

    public IReadOnlyCollection<ActiveSimulationSessionResponse> List()
    {
        lock (syncRoot)
        {
            return sessionsByCharacterId.Values
                .OrderBy(session => session.JoinedAt)
                .Select(ActiveSimulationSessionResponse.FromSession)
                .ToArray();
        }
    }

    // Whether the time since the request that renewed the lease was sent reached its length.
    private bool IsLeaseOver()
    {
        return leaseEpoch > 0 && time.GetElapsedTime(leaseStartedTimestamp) >= leaseDuration;
    }

    private void ExpireLocked(ActiveSimulationSession session)
    {
        sessionsByCharacterId.Remove(session.CharacterId);
        ForgetAccountSessionEndLocked(session.SimulationSessionId);
        StoreInvalidation(session.SimulationSessionId, SessionExpiredInvalidation());
        metrics?.RecordSessionEnded(PresenceMetrics.SessionLeaseExpired);
    }

    private static ActiveSimulationSession WithFacts(ActiveSimulationSession session, SimulationSessionFacts facts)
    {
        var blocksChanged = facts.BlockRevision > session.BlockRevision && facts.BlockedAccounts is not null;
        return session with
        {
            BlockRevision = blocksChanged ? facts.BlockRevision : session.BlockRevision,
            BlockedAccounts = blocksChanged ? facts.BlockedAccounts : session.BlockedAccounts,
            ChatMutedUntil = facts.ChatMutedUntil,
            ChatMuteReason = facts.ChatMuteReason
        };
    }

    private bool IsCurrentGenerationLocked(Guid characterId, Guid simulationSessionId, string simulationSessionToken)
    {
        return sessionsByCharacterId.TryGetValue(characterId, out var current)
            && current.SimulationSessionId == simulationSessionId
            && string.Equals(current.SimulationSessionToken, simulationSessionToken, StringComparison.Ordinal);
    }

    private void ForgetAccountSessionEndLocked(Guid simulationSessionId)
    {
        if (accountSessionEndsBySimulationSessionId.Remove(simulationSessionId))
        {
            Volatile.Write(ref accountSessionEndCount, accountSessionEndsBySimulationSessionId.Count);
        }
    }

    private static ActiveSimulationSessionInvalidation SessionExpiredInvalidation()
    {
        return new ActiveSimulationSessionInvalidation(
            "session_expired",
            "The simulation session lease expired.");
    }

    private void StoreInvalidation(
        Guid simulationSessionId,
        ActiveSimulationSessionInvalidation invalidation)
    {
        var now = DateTime.UtcNow;
        if (now >= nextInvalidationPruneUtc)
        {
            PruneInvalidationsLocked(now - InvalidationRetention);
            nextInvalidationPruneUtc = now + TimeSpan.FromSeconds(1);
        }

        invalidationsBySimulationSessionId[simulationSessionId] = new StoredInvalidation(
            invalidation,
            now);
    }

    private int PruneInvalidationsLocked(DateTime recordedBeforeUtc)
    {
        var removed = 0;
        foreach (var pair in invalidationsBySimulationSessionId.ToArray())
        {
            if (pair.Value.RecordedAtUtc < recordedBeforeUtc)
            {
                invalidationsBySimulationSessionId.Remove(pair.Key);
                removed++;
            }
        }

        return removed;
    }

    private readonly record struct StoredInvalidation(
        ActiveSimulationSessionInvalidation Invalidation,
        DateTime RecordedAtUtc);

    // A refused generation that waits for the joins up to LastJoinBefore, the last join that
    // began before the refusal came.
    private sealed record WaitingRefusal(
        Guid CharacterId,
        Guid SimulationSessionId,
        string SimulationSessionToken,
        string Code,
        string Message,
        long LastJoinBefore,
        Action? Ended);
}

// What a refusal of a session generation's credentials did: the generation ended, it waits for
// the joins in flight, or a newer generation of the session already replaced it.
public enum SessionCredentialsRefusal
{
    Ended,
    WaitsForJoins,
    EarlierGeneration
}

public enum ActiveSimulationSessionRegistration
{
    Joined,
    Reconnected,
    ReplacedExpired,
    Conflict,

    // A newer generation of the same session is registered already: GameService issued this one's
    // token before it, so the join that holds it consumed its ticket first and lost the session.
    StaleGeneration,

    // The worker runtime's session lease ran out after GameService granted the session, which
    // released it.
    StaleLease
}

public sealed record ActiveSimulationSessionInvalidation(string Code, string Message);
