using System.Net;
using System.Net.Http.Json;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Quests;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.Tests.Realtime;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class SimulationSessionReleaseServiceTests
{
    [Fact]
    public async Task StaleReconnectGenerationCannotRemoveCurrentCarryState()
    {
        using var httpClient = new HttpClient(new ConflictReleaseHandler())
        {
            BaseAddress = new Uri("http://game-service.test")
        };
        var sessionStore = new ActiveSimulationSessionStore();
        var itemStateStore = new CharacterItemStateStore();
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            sessionStore,
            CharacterStateTestData.SessionStores(itemStateStore));
        var characterId = Guid.NewGuid();
        var simulationSessionId = Guid.NewGuid();
        var stale = CreateSession(
            characterId,
            simulationSessionId,
            "stale-session-token",
            PlayerCarryState.Default);
        var currentCarryState = new PlayerCarryState(1, 210, 200);
        var current = CreateSession(
            characterId,
            simulationSessionId,
            "current-session-token",
            currentCarryState);
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, sessionStore.Register(stale));
        itemStateStore.Register(
            characterId,
            simulationSessionId,
            CharacterStateTestData.ItemState(stale.CarryState),
            out _);
        Assert.Equal(
            ActiveSimulationSessionRegistration.Reconnected,
            sessionStore.Register(current));
        itemStateStore.Register(
            characterId,
            simulationSessionId,
            CharacterStateTestData.ItemState(currentCarryState),
            out _);

        var staleRelease = await service.ReleaseAsync(stale, CancellationToken.None);

        Assert.True(staleRelease.Succeeded);
        Assert.True(sessionStore.TryGet(characterId, out var preservedSession));
        Assert.Equal(current.SimulationSessionToken, preservedSession!.SimulationSessionToken);
        Assert.True(itemStateStore.TryGet(
            characterId,
            simulationSessionId,
            out var preservedCarryState));
        Assert.Same(currentCarryState, preservedCarryState);

        var currentRelease = await service.ReleaseAsync(current, CancellationToken.None);

        Assert.True(currentRelease.Succeeded);
        Assert.False(sessionStore.TryGet(characterId, out _));
        Assert.False(itemStateStore.TryGet(characterId, simulationSessionId, out _));
    }

    // A join whose peer left before it bound releases its session, and the quest log that the
    // join read goes with it instead of waiting for the character to join again.
    [Fact]
    public async Task ADetachedReleaseRemovesTheQuestLogOfTheSession()
    {
        using var httpClient = new HttpClient(new ConflictReleaseHandler())
        {
            BaseAddress = new Uri("http://game-service.test")
        };
        var sessionStore = new ActiveSimulationSessionStore();
        var questLogs = new CharacterQuestLogStore();
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            sessionStore,
            CharacterSessionStores.Create(new CharacterItemStateStore(), new CharacterLookStore(), new CharacterAbilityBarStore(), new CharacterActionBarStore(), questLogs),
            []);
        var session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "session-token", PlayerCarryState.Default);
        sessionStore.Register(session);
        questLogs.Register(
            session.CharacterId,
            session.SimulationSessionId,
            CharacterQuestLog.From(new SimulationQuestLogResponse(session.CharacterId, "catalog-revision", 3, [], [])));

        await service.ReleaseDetachedAsync(session, CancellationToken.None);

        Assert.False(questLogs.TryGet(session.CharacterId, session.SimulationSessionId, out _));
    }

    [Fact]
    public void ReconnectWithANewTokenSupersedesTheOlderConnectionOnly()
    {
        var sessionStore = new ActiveSimulationSessionStore();
        var characterId = Guid.NewGuid();
        var simulationSessionId = Guid.NewGuid();
        var original = CreateSession(
            characterId,
            simulationSessionId,
            "original-token",
            PlayerCarryState.Default);
        var reconnected = CreateSession(
            characterId,
            simulationSessionId,
            "reconnected-token",
            PlayerCarryState.Default);
        var otherSession = CreateSession(
            characterId,
            Guid.NewGuid(),
            "other-token",
            PlayerCarryState.Default);

        sessionStore.Register(original);
        Assert.False(sessionStore.IsSupersededByReconnect(original));
        sessionStore.Register(reconnected);

        Assert.True(sessionStore.IsSupersededByReconnect(original));
        Assert.False(sessionStore.IsSupersededByReconnect(reconnected));
        Assert.False(sessionStore.IsSupersededByReconnect(otherSession));
    }

    // The loop captured the character's final state; the release carries it exactly, and the
    // service forgets it once GameService answered.
    [Fact]
    public async Task AReleaseCarriesTheCapturedFinalStateAndForgetsItOnceAnswered()
    {
        var handler = new RecordingReleaseHandler(HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://game-service.test") };
        var sessionStore = new ActiveSimulationSessionStore();
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            sessionStore,
            CharacterStateTestData.SessionStores(new CharacterItemStateStore()));
        var session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "session-token", PlayerCarryState.Default);
        sessionStore.Register(session);
        var state = new CharacterStateSnapshot(0.1f, BitConverter.Int32BitsToSingle(0x3F800001), -7.25f, 359.5f, 42, 0);
        service.FinalStates.Capture(session.CharacterId, session.SimulationSessionId, new CharacterFinalState(9, state));

        var result = await service.ReleaseAsync(session, CancellationToken.None);

        Assert.True(result.Succeeded);
        var sent = Assert.Single(handler.Releases).FinalState;
        Assert.NotNull(sent);
        Assert.Equal(
            (9L, 0.1f, BitConverter.Int32BitsToSingle(0x3F800001), -7.25f, 359.5f, 42, 0),
            (sent.Sequence, sent.PositionX, sent.PositionY, sent.PositionZ, sent.YawDegrees, sent.Health, sent.Mana));
        Assert.Equal(0, service.FinalStates.Count);
    }

    // A detached release sends the final state with every attempt and forgets it after the last.
    [Fact]
    public async Task ADetachedReleaseSendsTheFinalStateWithEveryAttempt()
    {
        var handler = new RecordingReleaseHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://game-service.test") };
        var sessionStore = new ActiveSimulationSessionStore();
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            sessionStore,
            CharacterStateTestData.SessionStores(new CharacterItemStateStore()),
            [TimeSpan.Zero]);
        var session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "session-token", PlayerCarryState.Default);
        sessionStore.Register(session);
        service.FinalStates.Capture(
            session.CharacterId,
            session.SimulationSessionId,
            new CharacterFinalState(3, new CharacterStateSnapshot(1f, 2f, 3f, 4f, 5, 6)));

        var result = await service.ReleaseDetachedAsync(session, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal([3L, 3L], handler.Releases.Select(release => release.FinalState!.Sequence));
        Assert.Equal(0, service.FinalStates.Count);
    }

    // A release that fails for good forgets the state it sent, but never a newer one that the
    // loop captured meanwhile, and a release without a state sends none.
    [Fact]
    public async Task AReleaseThatGivesUpForgetsOnlyTheStateItSent()
    {
        var handler = new RecordingReleaseHandler(HttpStatusCode.ServiceUnavailable);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://game-service.test") };
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            new ActiveSimulationSessionStore(),
            CharacterStateTestData.SessionStores(new CharacterItemStateStore()),
            []);
        var session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "session-token", PlayerCarryState.Default);
        var other = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "other-token", PlayerCarryState.Default);
        var store = service.FinalStates;
        store.Capture(session.CharacterId, session.SimulationSessionId, new CharacterFinalState(1, default));

        var failed = await service.ReleaseAsync(session, CancellationToken.None);
        Assert.False(failed.Succeeded);
        Assert.True(store.TryGet(session.CharacterId, session.SimulationSessionId, out _));

        handler.BeforeAnswer = () => store.Capture(
            session.CharacterId,
            session.SimulationSessionId,
            new CharacterFinalState(2, default));
        var gaveUp = await service.ReleaseDetachedAsync(session, CancellationToken.None);
        Assert.False(gaveUp.Succeeded);
        Assert.True(store.TryGet(session.CharacterId, session.SimulationSessionId, out var kept));
        Assert.Equal(2, kept.Sequence);

        handler.BeforeAnswer = null;
        await service.ReleaseDetachedAsync(other, CancellationToken.None);
        Assert.Null(handler.Releases[^1].FinalState);
    }

    // GameService refuses the token of a session whose reconnect consumed its ticket. The release
    // saved nothing and the session goes on, so the state stays for the reconnect's join; a
    // release that GameService answered forgets it.
    [Fact]
    public async Task AReleaseWhoseCredentialsGameServiceRefusedKeepsTheFinalState()
    {
        var handler = new RecordingReleaseHandler(HttpStatusCode.Unauthorized, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://game-service.test") };
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            new ActiveSimulationSessionStore(),
            CharacterStateTestData.SessionStores(new CharacterItemStateStore()),
            []);
        var session = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "rotated-token", PlayerCarryState.Default);
        service.FinalStates.Capture(
            session.CharacterId,
            session.SimulationSessionId,
            new CharacterFinalState(7, new CharacterStateSnapshot(0f, 0f, -1f, 0f, 100, 100)));

        var refused = await service.ReleaseDetachedAsync(session, CancellationToken.None);

        Assert.True(refused.Succeeded);
        Assert.Equal(7, Assert.Single(handler.Releases).FinalState!.Sequence);
        Assert.True(service.FinalStates.TryGet(session.CharacterId, session.SimulationSessionId, out var kept));
        Assert.Equal(7, kept.Sequence);

        var answered = await service.ReleaseDetachedAsync(session with { SimulationSessionToken = "reconnect-token" }, CancellationToken.None);

        Assert.True(answered.Succeeded);
        Assert.Equal([7L, 7L], handler.Releases.Select(release => release.FinalState!.Sequence));
        Assert.Equal(0, service.FinalStates.Count);
    }

    // A reconnect that never completes takes the kept state of no one: it stays as long as the
    // session's lease can last and goes with the next release after that, and a newer state of
    // the same session is not bound by the old time.
    [Fact]
    public async Task AKeptFinalStateWhoseReconnectNeverCompletesIsForgotten()
    {
        var clock = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        var handler = new RecordingReleaseHandler(HttpStatusCode.Unauthorized, HttpStatusCode.OK, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://game-service.test") };
        var service = new SimulationSessionReleaseService(
            new GameServiceClient(httpClient),
            new ActiveSimulationSessionStore(),
            CharacterStateTestData.SessionStores(new CharacterItemStateStore()),
            [],
            timeProvider: clock);
        var abandoned = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "rotated-token", PlayerCarryState.Default);
        service.FinalStates.Capture(
            abandoned.CharacterId,
            abandoned.SimulationSessionId,
            new CharacterFinalState(7, new CharacterStateSnapshot(0f, 0f, -1f, 0f, 100, 100)));
        await service.ReleaseDetachedAsync(abandoned, CancellationToken.None);
        var other = CreateSession(Guid.NewGuid(), Guid.NewGuid(), "other-token", PlayerCarryState.Default);

        clock.Advance(SimulationSessionReleaseService.DefaultReconnectStateLifetime - TimeSpan.FromSeconds(1));
        await service.ReleaseDetachedAsync(other, CancellationToken.None);
        Assert.True(service.FinalStates.TryGet(abandoned.CharacterId, abandoned.SimulationSessionId, out _));

        clock.Advance(TimeSpan.FromSeconds(1));
        await service.ReleaseDetachedAsync(other, CancellationToken.None);
        Assert.Equal(0, service.FinalStates.Count);

        var store = new CharacterFinalStateStore();
        var key = (CharacterId: Guid.NewGuid(), SessionId: Guid.NewGuid());
        var now = DateTime.UtcNow;
        store.Capture(key.CharacterId, key.SessionId, new CharacterFinalState(1, default));
        store.KeepUntil(key.CharacterId, key.SessionId, 1, now);
        store.Capture(key.CharacterId, key.SessionId, new CharacterFinalState(2, default));
        Assert.Equal(0, store.RemoveExpired(now.AddHours(1)));
        Assert.True(store.TryGet(key.CharacterId, key.SessionId, out var newer));
        Assert.Equal(2, newer.Sequence);
    }

    // The session lease ran out between the consumption of the ticket and the registration, and the
    // worker already heard of the next one. GameService released the session with the lease before it,
    // so the join is refused, nothing is left to release, and the client may ask for a new ticket.
    [Fact]
    public async Task AJoinWhoseSessionLeaseRanOutIsRefusedAndReleasesNothing()
    {
        using var metrics = new PresenceMetrics();
        using var counts = new PresenceMetricsListener();
        var gameService = new ScriptedGameServiceHandler();
        using var httpClient = new HttpClient(gameService) { BaseAddress = new Uri("http://game-service.test") };
        var client = new GameServiceClient(httpClient);
        var sessionStore = new ActiveSimulationSessionStore();
        sessionStore.RenewLease(2, sessionStore.GetTimestamp(), TimeSpan.FromSeconds(150));
        var itemStates = new CharacterItemStateStore();
        var joinService = new SimulationJoinService(
            client,
            sessionStore,
            itemStates,
            RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions()),
            new SimulationWorkerIdentity(RealtimeServerHarness.RuntimeId, DateTime.UtcNow),
            questLogs: new CharacterQuestLogStore(),
            releaseService: new SimulationSessionReleaseService(
                client,
                sessionStore,
                CharacterStateTestData.SessionStores(itemStates)),
            presenceMetrics: metrics);
        var late = new RealtimeTestCharacter("ticket-of-the-earlier-lease", "Late Joiner") { SessionLeaseEpoch = 1 };
        var current = new RealtimeTestCharacter("ticket-of-this-lease", "Current Joiner") { SessionLeaseEpoch = 2 };
        gameService.AddCharacter(late);
        gameService.AddCharacter(current);

        var refused = await joinService.JoinAsync(RealtimeTestTickets.JoinRequestFor(late.Ticket), CancellationToken.None);
        var joined = await joinService.JoinAsync(RealtimeTestTickets.JoinRequestFor(current.Ticket), CancellationToken.None);

        Assert.False(refused.Succeeded);
        Assert.Equal((409, "simulation_worker_lease_expired"), (refused.StatusCode, refused.Error!.Code));
        Assert.False(sessionStore.TryGet(late.CharacterId, out _));
        Assert.False(itemStates.TryGet(late.CharacterId, late.SimulationSessionId, out _));
        Assert.Empty(gameService.Releases);
        Assert.Equal(1, counts.Of("simulation_worker.presence.joins_refused", "stale_lease"));
        Assert.True(joined.Succeeded, joined.Error?.Message);
    }

    // The reconnect's join could not go on after it consumed its ticket, so it releases the
    // session it took over; the release carries the state that the session's body left, whose own
    // release GameService refused, so GameService keeps that state instead of an older one.
    [Fact]
    public async Task AJoinThatCannotGoOnReleasesItsSessionWithTheStateTheBodyLeft()
    {
        var gameService = new ScriptedGameServiceHandler();
        using var httpClient = new HttpClient(gameService) { BaseAddress = new Uri("http://game-service.test") };
        var client = new GameServiceClient(httpClient);
        var sessionStore = new ActiveSimulationSessionStore();
        var itemStates = new CharacterItemStateStore();
        var releaseService = new SimulationSessionReleaseService(
            client,
            sessionStore,
            CharacterStateTestData.SessionStores(itemStates));
        var joinService = new SimulationJoinService(
            client,
            sessionStore,
            itemStates,
            RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions()),
            new SimulationWorkerIdentity(RealtimeServerHarness.RuntimeId, DateTime.UtcNow),
            questLogs: new CharacterQuestLogStore(),
            releaseService: releaseService);
        var character = new RealtimeTestCharacter("ticket-of-the-reconnect", "Unlucky Returner");
        gameService.AddCharacter(character);
        gameService.OnQuestLog = (_, _, _) => Task.FromResult(ScriptedGameServiceHandler.Problem(
            HttpStatusCode.ServiceUnavailable,
            "database_unavailable",
            "PostgreSQL is unavailable."));
        releaseService.FinalStates.Capture(
            character.CharacterId,
            character.SimulationSessionId,
            new CharacterFinalState(11, new CharacterStateSnapshot(0f, 0f, -1f, 0f, 100, 100)));

        var joined = await joinService.JoinAsync(RealtimeTestTickets.JoinRequestFor(character.Ticket), CancellationToken.None);

        Assert.False(joined.Succeeded);
        var release = Assert.Single(gameService.Releases);
        Assert.Equal(character.SimulationSessionId, release.SimulationSessionId);
        Assert.Equal(character.SimulationSessionToken, release.Request.SessionToken);
        Assert.Equal((11L, 100), (release.Request.FinalState!.Sequence, release.Request.FinalState.Health));
        Assert.Equal(0, releaseService.FinalStates.Count);
        Assert.False(sessionStore.TryGet(character.CharacterId, out _));
    }

    // The reconnect's join fails unexpectedly after it consumed its ticket and before it
    // registered the session. It releases the session with the state that the session's body
    // left, so neither the session nor that state stays until the worker stops.
    [Fact]
    public async Task AJoinThatThrowsAfterItsConsumeReleasesItsSessionWithTheStateTheBodyLeft()
    {
        var gameService = new ScriptedGameServiceHandler();
        using var httpClient = new HttpClient(gameService) { BaseAddress = new Uri("http://game-service.test") };
        var client = new GameServiceClient(httpClient);
        var sessionStore = new ActiveSimulationSessionStore();
        var itemStates = new CharacterItemStateStore();
        var releaseService = new SimulationSessionReleaseService(
            client,
            sessionStore,
            CharacterStateTestData.SessionStores(itemStates),
            []);
        var joinService = new SimulationJoinService(
            client,
            sessionStore,
            itemStates,
            RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions()),
            new SimulationWorkerIdentity(RealtimeServerHarness.RuntimeId, DateTime.UtcNow),
            questLogs: new CharacterQuestLogStore(),
            releaseService: releaseService);
        var character = new RealtimeTestCharacter("ticket-of-the-reconnect", "Thrown Returner");
        gameService.AddCharacter(character);
        gameService.OnQuestLog = (_, _, _) => throw new InvalidOperationException("The quest log could not be read.");
        releaseService.FinalStates.Capture(
            character.CharacterId,
            character.SimulationSessionId,
            new CharacterFinalState(13, new CharacterStateSnapshot(0f, 0f, -1f, 0f, 100, 100)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => joinService.JoinAsync(RealtimeTestTickets.JoinRequestFor(character.Ticket), CancellationToken.None));

        var release = Assert.Single(gameService.Releases);
        Assert.Equal(character.SimulationSessionId, release.SimulationSessionId);
        Assert.Equal(character.SimulationSessionToken, release.Request.SessionToken);
        Assert.Equal(13L, release.Request.FinalState!.Sequence);
        Assert.Equal(0, releaseService.FinalStates.Count);
        Assert.False(sessionStore.TryGet(character.CharacterId, out _));
        Assert.False(itemStates.TryGet(character.CharacterId, character.SimulationSessionId, out _));
    }

    [Fact]
    public void TheFinalStateStoreKeepsTheNewerStateOfASession()
    {
        var store = new CharacterFinalStateStore();
        var characterId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        store.Capture(characterId, sessionId, new CharacterFinalState(5, new CharacterStateSnapshot(5f, 0f, 0f, 0f, 5, 5)));
        store.Capture(characterId, sessionId, new CharacterFinalState(4, new CharacterStateSnapshot(4f, 0f, 0f, 0f, 4, 4)));
        store.Remove(characterId, sessionId, 4);

        Assert.True(store.TryGet(characterId, sessionId, out var kept));
        Assert.Equal(5f, kept.State.PositionX);
        Assert.False(store.TryGet(characterId, Guid.NewGuid(), out _));
        store.Remove(characterId, sessionId, 5);
        Assert.Equal(0, store.Count);
    }

    private static ActiveSimulationSession CreateSession(
        Guid characterId,
        Guid simulationSessionId,
        string simulationSessionToken,
        PlayerCarryState carryState)
    {
        return new ActiveSimulationSession(
            simulationSessionId,
            simulationSessionToken,
            Guid.NewGuid(),
            characterId,
            "Reconnect Hero",
            "local-shard-1",
            "development-world-1",
            "local-simulation-worker-1",
            "runtime-1",
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(1),
            carryState,
            true);
    }

    // Answers each release with the next status, the last one for every later release, and
    // records the request bodies.
    private sealed class RecordingReleaseHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private int answered;

        public List<SimulationSessionReleaseRequest> Releases { get; } = [];

        public Action? BeforeAnswer { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Releases.Add((await request.Content!.ReadFromJsonAsync<SimulationSessionReleaseRequest>(cancellationToken))!);
            BeforeAnswer?.Invoke();
            var status = statuses[Math.Min(answered++, statuses.Length - 1)];
            if (status != HttpStatusCode.OK)
            {
                return new HttpResponseMessage(status)
                {
                    Content = JsonContent.Create(new { code = "database_unavailable", detail = "PostgreSQL is unavailable." })
                };
            }

            var simulationSessionId = Guid.Parse(request.RequestUri!.Segments[3].TrimEnd('/'));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new SimulationSessionLeaseResponse(
                    simulationSessionId,
                    Guid.NewGuid(),
                    "local-shard-1",
                    "local-simulation-worker-1",
                    "runtime-1",
                    DateTime.UtcNow,
                    0,
                    0,
                    200,
                    true)
                {
                    FinalStateSaved = true
                })
            };
        }
    }

    private sealed class ConflictReleaseHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = JsonContent.Create(new
                {
                    code = "simulation_session_changed",
                    detail = "The simulation session generation changed."
                })
            });
        }
    }
}
