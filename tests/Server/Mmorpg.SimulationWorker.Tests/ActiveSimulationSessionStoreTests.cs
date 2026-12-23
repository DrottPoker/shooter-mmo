using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class ActiveSimulationSessionStoreTests
{
    [Fact]
    public void SyntheticBotClassificationFlowsFromTicketToSessionResponse()
    {
        var ticket = new ConsumedSimulationJoinTicketResponse(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Active Bot 1",
            "local-shard-1",
            "development-world-1",
            "local-simulation-worker-1",
            "worker-runtime-1",
            Guid.NewGuid(),
            "session-token",
            DateTime.UtcNow.AddMinutes(1),
            0,
            0,
            200,
            false)
        {
            IsSyntheticBot = true
        };

        var session = ActiveSimulationSession.FromJoinTicket(ticket);
        var response = ActiveSimulationSessionResponse.FromSession(session);

        Assert.True(session.IsSyntheticBot);
        Assert.True(response.IsSyntheticBot);
    }

    // The session lives on the worker's lease at the epoch that the ticket names, and a change names
    // the generation that the ticket gives. The deadline of the ticket is GameService's clock, so it
    // is only passed on and ends nothing here.
    [Fact]
    public void ASessionTakesItsLeaseEpochAndGenerationFromTheTicket()
    {
        var expiresAt = DateTime.UtcNow.AddHours(-5);
        var ticket = new ConsumedSimulationJoinTicketResponse(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Clock Skew Hero",
            "local-shard-1",
            "development-world-1",
            "local-simulation-worker-1",
            "worker-runtime-1",
            Guid.NewGuid(),
            "session-token",
            expiresAt,
            0,
            0,
            200,
            false)
        {
            SessionLeaseEpoch = 7,
            SessionGeneration = 3
        };
        var store = new ActiveSimulationSessionStore();
        store.RenewLease(7, store.GetTimestamp(), TimeSpan.FromMinutes(1));

        var session = ActiveSimulationSession.FromJoinTicket(ticket);

        Assert.Equal((7L, 3L, expiresAt), (session.LeaseEpoch, session.Generation, session.SessionExpiresAt));
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(session));
        Assert.True(store.IsCurrent(session));
    }

    [Fact]
    public void RegisterRejectsADifferentActiveSessionForTheSameCharacter()
    {
        var characterId = Guid.NewGuid();
        var first = CreateSession(characterId: characterId);
        var second = CreateSession(characterId: characterId);
        var store = new ActiveSimulationSessionStore();

        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(first));
        Assert.Equal(ActiveSimulationSessionRegistration.Conflict, store.Register(second));
        Assert.Single(store.List());
        Assert.Equal(first.SimulationSessionId, store.List().Single().SimulationSessionId);
    }

    [Fact]
    public void RegisterUpdatesAnExistingReconnectSession()
    {
        var simulationSessionId = Guid.NewGuid();
        var characterId = Guid.NewGuid();
        var first = CreateSession(
            simulationSessionId: simulationSessionId,
            sessionToken: "first-token",
            characterId: characterId);
        var reconnect = CreateSession(
            simulationSessionId: simulationSessionId,
            sessionToken: "rotated-token",
            characterId: characterId);
        var store = new ActiveSimulationSessionStore();

        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(first));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(reconnect));
        Assert.True(store.TryGet(first.CharacterId, out var stored));
        Assert.Equal("rotated-token", stored!.SimulationSessionToken);
        Assert.Equal(first.JoinedAt, stored.JoinedAt);
        Assert.True(stored.IsReconnect);
        Assert.False(store.Remove(first.CharacterId, simulationSessionId, "first-token"));
        Assert.False(store.RefreshCarryState(
            first.CharacterId,
            simulationSessionId,
            "first-token",
            new PlayerCarryState(9, 10, 200)));
        Assert.Single(store.List());
    }

    // GameService lets a character into a new session once the lease of the old one ran out, which
    // the worker may see on its own clock or by the newer lease that the new session names.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RegisterReplacesASessionWhoseLeaseRanOut(long newLeaseEpoch)
    {
        var time = Clock();
        var store = new ActiveSimulationSessionStore(time);
        store.RenewLease(1, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var characterId = Guid.NewGuid();
        var expired = CreateSession(characterId: characterId, leaseEpoch: 1);
        var replacement = CreateSession(characterId: characterId, leaseEpoch: newLeaseEpoch);
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(expired));
        if (newLeaseEpoch == 1)
        {
            Assert.Equal(ActiveSimulationSessionRegistration.Conflict, store.Register(replacement));
            time.Advance(TimeSpan.FromSeconds(150));
        }

        Assert.Equal(ActiveSimulationSessionRegistration.ReplacedExpired, store.Register(replacement));

        Assert.Equal(replacement.SimulationSessionId, store.List().Single().SimulationSessionId);
        AssertExpired(store, expired);
    }

    [Fact]
    public void RemoveRequiresTheMatchingSimulationSessionId()
    {
        var session = CreateSession();
        var store = new ActiveSimulationSessionStore();
        store.Register(session);

        Assert.False(store.Remove(
            session.CharacterId,
            Guid.NewGuid(),
            session.SimulationSessionToken));
        Assert.True(store.Remove(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken));
        Assert.Empty(store.List());
    }

    [Fact]
    public void InvalidationRemovesTheExactSessionAndPreservesItsDisconnectReason()
    {
        var session = CreateSession();
        var store = new ActiveSimulationSessionStore();
        store.Register(session);

        Assert.False(store.Invalidate(
            session.CharacterId,
            session.SimulationSessionId,
            "wrong-token",
            "account_session_replaced",
            "This account logged in from another client."));
        Assert.True(store.Invalidate(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken,
            "account_session_replaced",
            "This account logged in from another client."));

        Assert.Empty(store.ListActiveSessions());
        Assert.True(store.TryTakeInvalidation(session.SimulationSessionId, out var invalidation));
        Assert.Equal("account_session_replaced", invalidation!.Code);
        Assert.Equal("This account logged in from another client.", invalidation.Message);
        Assert.False(store.TryTakeInvalidation(session.SimulationSessionId, out _));
    }

    // A worker that no heartbeat answer reaches for a whole lease ends every session itself, at the
    // moment when GameService may let the characters into other sessions.
    [Fact]
    public void ALeaseThatIsNotRenewedEndsEverySession()
    {
        var time = Clock();
        var store = new ActiveSimulationSessionStore(time);
        store.RenewLease(1, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var sessions = new[] { CreateSession(leaseEpoch: 1), CreateSession(leaseEpoch: 1) };
        Assert.All(sessions, session => store.Register(session));

        time.Advance(TimeSpan.FromSeconds(150) - TimeSpan.FromTicks(1));
        Assert.All(sessions, session => Assert.True(store.IsCurrent(session)));
        time.Advance(TimeSpan.FromTicks(1));
        Assert.All(sessions, session => Assert.False(store.IsCurrent(session)));

        Assert.Empty(store.ListActiveSessions());
        Assert.All(sessions, session => AssertExpired(store, session));
    }

    // Before the first registry heartbeat was answered there is no lease that could run out.
    [Fact]
    public void NoSessionEndsBeforeALeaseWasGranted()
    {
        var time = Clock();
        var store = new ActiveSimulationSessionStore(time);
        var session = CreateSession(leaseEpoch: 1);
        store.Register(session);

        time.Advance(TimeSpan.FromDays(1));

        Assert.True(store.IsCurrent(session));
    }

    // The lease counts from the heartbeat's send time on the monotonic clock. A host that steps its
    // wall clock forward must not drop every session at once, and one that steps it back must not
    // extend the lease beyond the one GameService keeps.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TheLeaseDoesNotFollowTheWallClock(int stepHours)
    {
        var time = Clock();
        var store = new ActiveSimulationSessionStore(time);
        store.RenewLease(1, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var session = CreateSession(leaseEpoch: 1);
        store.Register(session);
        time.Advance(TimeSpan.FromSeconds(100));

        time.StepWallClock(TimeSpan.FromHours(stepHours));
        Assert.True(store.IsCurrent(session));
        time.Advance(TimeSpan.FromSeconds(49));
        Assert.True(store.IsCurrent(session));
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(store.IsCurrent(session));
        AssertExpired(store, session);
    }

    // A renewal at the same epoch keeps every session, also one that joined between two heartbeats,
    // and it counts from the timestamp of the request, not from the answer: GameService's lease began
    // before the answer came, so a later deadline here could outlive it.
    [Fact]
    public void ARenewalKeepsEverySessionAndCountsFromTheSendTimestamp()
    {
        var time = Clock();
        var store = new ActiveSimulationSessionStore(time);
        store.RenewLease(1, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var first = CreateSession(leaseEpoch: 1);
        store.Register(first);
        time.Advance(TimeSpan.FromSeconds(60));
        var second = CreateSession(leaseEpoch: 1);
        store.Register(second);
        time.Advance(TimeSpan.FromSeconds(40));
        var sentAt = store.GetTimestamp();
        time.Advance(TimeSpan.FromSeconds(5));
        time.StepWallClock(TimeSpan.FromHours(-3));

        Assert.Equal(0, store.RenewLease(1, sentAt, TimeSpan.FromSeconds(150)));

        // 150 seconds from the send, 5 of which passed: 145 remain.
        time.Advance(TimeSpan.FromSeconds(144));
        Assert.True(store.IsCurrent(first));
        Assert.True(store.IsCurrent(second));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(store.IsCurrent(first));
        Assert.False(store.IsCurrent(second));
    }

    // An epoch that grew says that GameService released every session of the lease before it, so they
    // end even when this clock says that the lease goes on, and no later renewal brings them back. A
    // session that joined under the new epoch stays, and so does a development bot, which has a lease
    // of its own.
    [Fact]
    public void ANewerEpochEndsTheSessionsOfTheLeaseBeforeItForGood()
    {
        var store = new ActiveSimulationSessionStore(Clock());
        store.RenewLease(1, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var released = new[] { CreateSession(leaseEpoch: 1), CreateSession(leaseEpoch: 1) };
        var bot = CreateSession() with { IsSyntheticBot = true };
        var joinedUnderTheNewLease = CreateSession(leaseEpoch: 2);
        Assert.All([.. released, bot, joinedUnderTheNewLease], session => store.Register(session));

        Assert.Equal(2, store.RenewLease(2, store.GetTimestamp(), TimeSpan.FromSeconds(150)));
        Assert.Equal(0, store.RenewLease(2, store.GetTimestamp(), TimeSpan.FromSeconds(150)));

        Assert.All(released, session => Assert.False(store.IsCurrent(session)));
        Assert.All(released, session => AssertExpired(store, session));
        Assert.True(store.IsCurrent(bot));
        Assert.True(store.IsCurrent(joinedUnderTheNewLease));
    }

    // A join whose ticket was consumed before the lease ran out may register after the next lease was
    // granted, and GameService released its session. One that names a newer lease than the worker has
    // heard of is valid: the heartbeat answer that brings the new epoch is still on its way.
    [Fact]
    public void ASessionOfAnEarlierLeaseIsRefusedAndOneOfALeaseThatIsNewsIsAccepted()
    {
        var store = new ActiveSimulationSessionStore(Clock());
        store.RenewLease(2, store.GetTimestamp(), TimeSpan.FromSeconds(150));
        var stale = CreateSession(leaseEpoch: 1);
        var newer = CreateSession(leaseEpoch: 3);

        Assert.Equal(ActiveSimulationSessionRegistration.StaleLease, store.Register(stale));
        Assert.False(store.TryGet(stale.CharacterId, out _));
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(newer));

        Assert.Equal(0, store.RenewLease(3, store.GetTimestamp(), TimeSpan.FromSeconds(150)));
        Assert.True(store.IsCurrent(newer));
    }

    // GameService repeats a change until it hears the confirmation, so the same change may come many
    // times; it is applied once, reported once, and confirmed each time.
    [Fact]
    public void AChangeThatComesAgainChangesNothingAndIsConfirmedAgain()
    {
        var store = new ActiveSimulationSessionStore();
        var session = CreateSession() with { Generation = 2 };
        store.Register(session);
        var mutedUntil = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var blocked = Guid.NewGuid();
        var change = new SimulationSessionChange(
            session.SimulationSessionId,
            8,
            2,
            new SimulationSessionFacts("account_session_replaced", mutedUntil, "spam", 4, [blocked]));

        Assert.Equal(
            [new(session.SimulationSessionId, "account_session_replaced")],
            store.ApplyChanges([change]));
        Assert.True(store.TryGet(session.CharacterId, out var applied));
        Assert.Equal((mutedUntil, "spam", 4L), (applied!.ChatMutedUntil, applied.ChatMuteReason, applied.BlockRevision));
        Assert.Equal([blocked], applied.BlockedAccounts!);
        Assert.True(store.TryGetAccountSessionEnd(session, out _));
        Assert.True(store.IsCurrent(session));
        var confirmation = new SimulationSessionChangeConfirmation(session.SimulationSessionId, 8);
        Assert.Equal([confirmation], store.ListChangeConfirmations(1_000));

        store.ForgetChangeConfirmations([confirmation]);
        Assert.Empty(store.ListChangeConfirmations(1_000));
        Assert.Empty(store.ApplyChanges([change]));

        Assert.True(store.TryGet(session.CharacterId, out var again));
        Assert.Equal(applied, again);
        Assert.Equal([confirmation], store.ListChangeConfirmations(1_000));
    }

    // A change speaks of one generation of its session. One for the generation that a reconnect just
    // replaced, or for the one whose join is still in flight, is neither applied nor confirmed, so
    // GameService sends it again until the worker holds the generation that it names.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AChangeForAnotherGenerationIsNeitherAppliedNorConfirmed(long changedGeneration)
    {
        var store = new ActiveSimulationSessionStore();
        var session = CreateSession() with { Generation = 2 };
        store.Register(session);
        var change = new SimulationSessionChange(
            session.SimulationSessionId,
            8,
            changedGeneration,
            new SimulationSessionFacts("account_session_ended", DateTime.UtcNow, "spam", 4, []));

        Assert.Empty(store.ApplyChanges([change, change with { SimulationSessionId = Guid.NewGuid() }]));

        Assert.True(store.TryGet(session.CharacterId, out var held));
        Assert.Equal(session, held);
        Assert.False(store.TryGetAccountSessionEnd(session, out _));
        Assert.Empty(store.ListChangeConfirmations(1_000));

        store.Register(session with { SimulationSessionToken = "joined-token", Generation = 3 });
        Assert.Equal(changedGeneration == 3, store.ApplyChanges([change]).Count == 1);
    }

    // A change that arrives while a heartbeat carries the confirmation of an earlier one replaces
    // it, and the answer to that heartbeat must not take the newer one along: GameService would
    // never hear of it. At most as many confirmations go as GameService accepts in one heartbeat.
    [Fact]
    public void AConfirmationOfANewerChangeOutlivesTheDeliveryOfAnOlderOne()
    {
        var store = new ActiveSimulationSessionStore();
        var session = CreateSession() with { Generation = 1 };
        var other = CreateSession() with { Generation = 1 };
        store.Register(session);
        store.Register(other);
        var facts = new SimulationSessionFacts(null, null, null, 0, null);
        store.ApplyChanges([new(session.SimulationSessionId, 5, 1, facts), new(other.SimulationSessionId, 6, 1, facts)]);
        Assert.Single(store.ListChangeConfirmations(1));
        var delivered = store.ListChangeConfirmations(1_000);
        Assert.Equal(2, delivered.Count);

        store.ApplyChanges([new(session.SimulationSessionId, 7, 1, facts)]);
        store.ForgetChangeConfirmations(delivered);

        Assert.Equal(
            [new SimulationSessionChangeConfirmation(session.SimulationSessionId, 7)],
            store.ListChangeConfirmations(1_000));
    }

    // The answer to a comparison describes the time when the list was sent. A mute or block filter
    // that changed since then is newer and stays, while the end of an account session is final and
    // is taken over whatever else changed.
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("mute", false)]
    [InlineData("blocks", false)]
    public void ComparedFactsDoNotUndoAChangeThatCameAfterTheListWasSent(string changedMeanwhile, bool applied)
    {
        var store = new ActiveSimulationSessionStore();
        var sent = CreateSession() with { Generation = 1, BlockRevision = 2, BlockedAccounts = [] };
        store.Register(sent);
        var newerMute = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        var newerBlocks = new[] { Guid.NewGuid() };
        if (changedMeanwhile != "nothing")
        {
            store.ApplyChanges(
            [
                new(sent.SimulationSessionId, 9, 1, changedMeanwhile == "mute"
                    ? new SimulationSessionFacts(null, newerMute, "newer", 2, null)
                    : new SimulationSessionFacts(null, null, null, 4, newerBlocks))
            ]);
        }

        Assert.True(store.TryGet(sent.CharacterId, out var before));
        var olderMute = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var code = store.ApplyComparedFacts(
            sent,
            new SimulationSessionFacts("account_session_ended", olderMute, "older", 3, [Guid.NewGuid()]));

        Assert.Equal("account_session_ended", code);
        Assert.True(store.TryGetAccountSessionEnd(sent, out _));
        Assert.True(store.TryGet(sent.CharacterId, out var after));
        if (applied)
        {
            Assert.Equal((olderMute, "older", 3L), (after!.ChatMutedUntil, after.ChatMuteReason, after.BlockRevision));
        }
        else
        {
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public void InvalidationsOfDetachedSessionsArePrunedAfterTheRetention()
    {
        var store = new ActiveSimulationSessionStore();
        var detached = CreateSession();
        store.Register(detached);
        Assert.True(store.Invalidate(
            detached.CharacterId,
            detached.SimulationSessionId,
            detached.SimulationSessionToken,
            "session_revoked",
            "No peer owns this session any more."));
        Assert.Equal(1, store.PendingInvalidationCount);

        Assert.Equal(0, store.PruneInvalidations(DateTime.UtcNow - ActiveSimulationSessionStore.InvalidationRetention));
        Assert.Equal(1, store.PendingInvalidationCount);
        Assert.Equal(1, store.PruneInvalidations(DateTime.UtcNow.AddSeconds(1)));
        Assert.Equal(0, store.PendingInvalidationCount);
        Assert.False(store.TryTakeInvalidation(detached.SimulationSessionId, out _));
    }

    // The end of an account session marks the current generation and keeps the session current; an
    // earlier generation is not marked, and a reconnect, a removal, or an invalidation forgets it.
    [Fact]
    public void AnEndedAccountSessionMarksOnlyTheCurrentGenerationAndKeepsItCurrent()
    {
        var store = new ActiveSimulationSessionStore();
        var session = CreateSession();
        store.Register(session);
        Assert.False(store.TryGetAccountSessionEnd(session, out _));

        Assert.False(store.MarkAccountSessionEnded(session.CharacterId, session.SimulationSessionId, "older-token", "account_session_ended"));
        Assert.True(store.MarkAccountSessionEnded(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, "account_session_replaced"));
        Assert.False(store.MarkAccountSessionEnded(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, "account_session_ended"));

        Assert.True(store.TryGetAccountSessionEnd(session, out var code));
        Assert.Equal("account_session_replaced", code);
        Assert.True(store.IsCurrent(session));
        Assert.False(store.TryTakeInvalidation(session.SimulationSessionId, out _));
        Assert.False(store.TryGetAccountSessionEnd(session with { SimulationSessionToken = "older-token" }, out _));

        var reconnected = session with { SimulationSessionToken = "newer-token" };
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(reconnected));
        Assert.False(store.TryGetAccountSessionEnd(reconnected, out _));

        Assert.True(store.MarkAccountSessionEnded(reconnected.CharacterId, reconnected.SimulationSessionId, reconnected.SimulationSessionToken, "account_session_ended"));
        Assert.True(store.Remove(reconnected.CharacterId, reconnected.SimulationSessionId, reconnected.SimulationSessionToken));
        Assert.False(store.TryGetAccountSessionEnd(reconnected, out _));

        var invalidated = CreateSession();
        store.Register(invalidated);
        Assert.True(store.MarkAccountSessionEnded(invalidated.CharacterId, invalidated.SimulationSessionId, invalidated.SimulationSessionToken, "account_session_ended"));
        Assert.True(store.Invalidate(invalidated.CharacterId, invalidated.SimulationSessionId, invalidated.SimulationSessionToken, "session_revoked", "Ended."));
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(invalidated));
        Assert.False(store.TryGetAccountSessionEnd(invalidated, out _));
    }

    // Without a join in flight, a refusal of the session's credentials ends the session at once;
    // a refusal of a token that a reconnect already replaced ends nothing.
    [Fact]
    public void ARefusalOfTheCredentialsEndsTheSessionWhileNoJoinIsInFlight()
    {
        var store = new ActiveSimulationSessionStore();
        var session = CreateSession();
        var reconnected = session with { SimulationSessionToken = "reconnected-token" };
        store.Register(session);
        var ended = 0;

        Assert.Equal(
            SessionCredentialsRefusal.Ended,
            store.RefuseCredentials(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, "session_revoked", "Refused.", () => ended++));

        Assert.Equal(1, ended);
        Assert.False(store.IsCurrentGeneration(session));
        Assert.True(store.TryTakeInvalidation(session.SimulationSessionId, out var invalidation));
        Assert.Equal("session_revoked", invalidation!.Code);
        store.Register(reconnected);
        Assert.Equal(
            SessionCredentialsRefusal.EarlierGeneration,
            store.RefuseCredentials(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, "session_revoked", "Refused.", () => ended++));
        Assert.True(store.IsCurrentGeneration(reconnected));
        Assert.Equal(1, ended);
    }

    // A reconnect's join rotates the token at GameService before it registers the new one, so a
    // refusal that comes while joins are in flight waits for every one of them. The session goes
    // on when one of them registered a newer generation of it, and ends once the last of them
    // ended without one; a join that began after the refusal does not hold it.
    [Fact]
    public void ARefusalWaitsForTheJoinsInFlightAndEndsNothingWhenOneRegisteredTheSessionAgain()
    {
        var store = new ActiveSimulationSessionStore();
        var reconnecting = CreateSession();
        var ending = CreateSession();
        store.Register(reconnecting);
        store.Register(ending);
        var endedSessions = new List<Guid>();
        var first = store.BeginJoin();
        var second = store.BeginJoin();

        foreach (var session in new[] { reconnecting, ending })
        {
            Assert.Equal(
                SessionCredentialsRefusal.WaitsForJoins,
                store.RefuseCredentials(
                    session.CharacterId,
                    session.SimulationSessionId,
                    session.SimulationSessionToken,
                    "session_revoked",
                    "Refused.",
                    () => endedSessions.Add(session.SimulationSessionId)));
        }

        var later = store.BeginJoin();
        Assert.True(store.IsCurrent(reconnecting));
        Assert.True(store.IsCurrent(ending));

        var reconnected = reconnecting with { SimulationSessionToken = "reconnected-token" };
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(reconnected));
        store.EndJoin(first);
        Assert.Empty(endedSessions);
        Assert.True(store.IsCurrent(ending));

        store.EndJoin(second);
        Assert.Equal([ending.SimulationSessionId], endedSessions);
        Assert.False(store.IsCurrentGeneration(ending));
        Assert.True(store.TryTakeInvalidation(ending.SimulationSessionId, out _));
        Assert.True(store.IsCurrent(reconnected));
        Assert.False(store.TryTakeInvalidation(reconnecting.SimulationSessionId, out _));

        store.EndJoin(later);
        store.EndJoin(later);
        Assert.Single(endedSessions);
    }

    // Two joins of one session consume their tickets at GameService in one order and register
    // here in the other: the generation that GameService issued first is refused, and the newer
    // one stays untouched, whichever order the registrations come in.
    [Fact]
    public void ARegistrationOfAnOlderGenerationIsRefusedAndTheNewerOneStays()
    {
        var store = new ActiveSimulationSessionStore();
        var first = CreateSession(sessionToken: "token-1") with { Generation = 1 };
        var second = first with { SimulationSessionToken = "token-2", Generation = 2 };
        var third = first with { SimulationSessionToken = "token-3", Generation = 3 };

        // The losing order: the join that consumed last registers first.
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(second));
        Assert.Equal(ActiveSimulationSessionRegistration.StaleGeneration, store.Register(first));
        Assert.True(store.TryGet(first.CharacterId, out var held));
        Assert.Equal("token-2", held!.SimulationSessionToken);
        Assert.True(store.IsCurrent(second));
        Assert.False(store.IsCurrent(first));

        // The refused generation did not touch what the held one carries.
        Assert.False(store.MarkAccountSessionEnded(first.CharacterId, first.SimulationSessionId, "token-1", "account_session_ended"));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(third));
        Assert.Equal(ActiveSimulationSessionRegistration.StaleGeneration, store.Register(second));
        Assert.True(store.TryGet(first.CharacterId, out held));
        Assert.Equal("token-3", held!.SimulationSessionToken);

        // The order they consumed in: both register, the later one wins.
        var other = new ActiveSimulationSessionStore();
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, other.Register(first));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, other.Register(second));
        Assert.True(other.TryGet(first.CharacterId, out held));
        Assert.Equal("token-2", held!.SimulationSessionToken);
    }

    // A generation of 0 is one that GameService did not number, such as a development bot's: it
    // is never refused and never refuses, as before generations existed.
    [Fact]
    public void AnUnnumberedGenerationIsNeverOrdered()
    {
        var store = new ActiveSimulationSessionStore();
        var numbered = CreateSession(sessionToken: "token-1") with { Generation = 5 };
        var unnumbered = numbered with { SimulationSessionToken = "token-2", Generation = 0 };
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, store.Register(numbered));

        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(unnumbered));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(numbered with { SimulationSessionToken = "token-3", Generation = 1 }));
        Assert.True(store.TryGet(numbered.CharacterId, out var held));
        Assert.Equal("token-3", held!.SimulationSessionToken);
    }

    // The per-session state goes with the generation that ends, never with a newer one that
    // registered meanwhile; the check and the removal are one step against Register.
    [Fact]
    public void StateOfASessionIsRemovedOnlyWhileNoNewerGenerationHoldsIt()
    {
        var store = new ActiveSimulationSessionStore();
        var older = CreateSession(sessionToken: "token-1") with { Generation = 1 };
        var newer = older with { SimulationSessionToken = "token-2", Generation = 2 };
        store.Register(older);
        var removed = 0;

        Assert.True(store.RunUnlessSuperseded(older, () => removed++));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, store.Register(newer));
        Assert.False(store.RunUnlessSuperseded(older, () => removed++));
        Assert.True(store.RunUnlessSuperseded(newer, () => removed++));
        Assert.True(store.RunUnlessSuperseded(CreateSession(), () => removed++));

        Assert.Equal(3, removed);
    }

    private static ActiveSimulationSession CreateSession(
        Guid? simulationSessionId = null,
        string sessionToken = "session-token",
        Guid? characterId = null,
        long? leaseEpoch = null)
    {
        return new ActiveSimulationSession(
            simulationSessionId ?? Guid.NewGuid(),
            sessionToken,
            Guid.NewGuid(),
            characterId ?? Guid.NewGuid(),
            "Hero One",
            "local-shard-1",
            "development-world-1",
            "local-simulation-worker-1",
            "worker-runtime-1",
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(1),
            PlayerCarryState.Default,
            false)
        {
            LeaseEpoch = leaseEpoch
        };
    }

    private static SteppedTimeProvider Clock()
    {
        return new SteppedTimeProvider(new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero));
    }

    // The peer of the session tells its client why it ended.
    private static void AssertExpired(ActiveSimulationSessionStore store, ActiveSimulationSession session)
    {
        Assert.True(store.TryTakeInvalidation(session.SimulationSessionId, out var invalidation));
        Assert.Equal("session_expired", invalidation!.Code);
        Assert.Equal("The simulation session lease expired.", invalidation.Message);
    }
}
