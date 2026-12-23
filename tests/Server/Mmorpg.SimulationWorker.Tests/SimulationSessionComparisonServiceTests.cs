using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Tests;

// Once per interval the worker sends the complete list of its sessions in one request and applies
// what GameService says differs, each session on its own: a refusal, an ended account session, a mute
// or block filter, or an item state. It finds what a lost message left behind, so it ends no session
// by itself: a failed request goes again, and a session that changed since the list was sent keeps
// the change.
public sealed class SimulationSessionComparisonServiceTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "test-runtime";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RegistryInterval = TimeSpan.FromSeconds(10);

    // GameService releases a session that is missing from the list, so the list is never split or
    // left out: a full worker's sessions go in one request, and an empty list goes too.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2_000)]
    public async Task TheWholeListGoesInOneRequest(int count)
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var sessions = Enumerable.Range(0, count).Select(_ => worker.AddSession()).ToArray();

        Assert.True(await worker.Service.CompareAsync(TestContext.Current.CancellationToken));

        Assert.Equal($"/api/simulation-workers/{WorkerId}/session-comparison", Assert.Single(gameService.Paths));
        var request = Assert.Single(gameService.Requests);
        Assert.Equal(RuntimeId, request.RuntimeId);
        Assert.Equal(
            sessions.Select(session => (session.SimulationSessionId, session.SimulationSessionToken)).Order(),
            request.Sessions.Select(entry => (entry.SimulationSessionId, entry.SessionToken)).Order());
    }

    // GameService compares what the worker says it knows, so each entry carries all of it.
    [Fact]
    public async Task AnEntrySaysWhatTheWorkerKnowsAboutItsSession()
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var mutedUntil = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var session = worker.AddSession(session => session with { BlockRevision = 4, ChatMutedUntil = mutedUntil });
        worker.EndAccountSession(session);

        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);

        var entry = Assert.Single(Assert.Single(gameService.Requests).Sessions);
        Assert.Equal(
            new SimulationSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken)
            {
                ItemStateRevision = 1,
                BlockRevision = 4,
                ChatMutedUntil = mutedUntil,
                AccountSessionEnded = true
            },
            entry);
    }

    [Fact]
    public async Task AnAnswerThatNamesNothingChangesNothing()
    {
        using var worker = new ComparisonWorker(new ComparisonHandler());
        var sessions = new[]
        {
            worker.AddSession(session => session with { BlockRevision = 4, BlockedAccounts = [Guid.NewGuid()] }),
            worker.AddSession(session => session with { ChatMutedUntil = DateTime.UtcNow.AddHours(1), ChatMuteReason = "spam" })
        };

        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);

        Assert.All(sessions, session => Assert.Equal(session, worker.Held(session)));
        Assert.Equal(sessions.Length, worker.Sessions.ListActiveSessions().Count);
        Assert.Equal(0, worker.Sessions.PendingInvalidationCount);
    }

    // GameService releases a session that the lists miss without its final state. So a session whose
    // release has not come through stays on the list, however long that takes, and what the answer
    // says of it changes nothing. A reconnect that took the session over goes by its own token only.
    [Fact]
    public async Task ASessionStaysOnTheListUntilItsReleaseEnded()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gameService = new ComparisonHandler { ReleaseAnswer = release.Task };
        using var worker = new ComparisonWorker(gameService);
        var playing = worker.AddSession();
        var leaving = worker.AddSession();
        var returning = worker.AddSession();
        var ends = new[] { leaving, returning }
            .Select(session => worker.Releases.ReleaseDetachedAsync(session, TestContext.Current.CancellationToken))
            .ToArray();
        var returned = worker.AddSession(_ => returning with { SimulationSessionToken = "reconnected", Generation = 2 });
        gameService.Answer = _ => [Refusal(leaving)];

        Assert.True(await worker.Service.CompareAsync(TestContext.Current.CancellationToken));

        Assert.False(worker.Sessions.TryGet(leaving.CharacterId, out _));
        Assert.Equal(
            new[] { playing, leaving, returned }.Select(session => session.SimulationSessionToken).Order(),
            gameService.Requests[0].Sessions.Select(entry => entry.SessionToken).Order());
        Assert.Equal(0, worker.Sessions.PendingInvalidationCount);

        release.SetResult();
        await Task.WhenAll(ends);
        gameService.Answer = _ => [];
        Assert.True(await worker.Service.CompareAsync(TestContext.Current.CancellationToken));
        Assert.Equal(
            new[] { playing, returned }.Select(session => session.SimulationSessionToken).Order(),
            gameService.Requests[1].Sessions.Select(entry => entry.SessionToken).Order());
    }

    // A refused session ends, an account session end marks its session, the mute, blocks, and item
    // state are taken over, and an item state that contradicts the stored one ends its session; none
    // of them changes what the others get.
    [Fact]
    public async Task EveryDifferenceIsRepairedOnItsOwn()
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var agreeing = worker.AddSession();
        var refused = worker.AddSession();
        var replaced = worker.AddSession();
        var muted = worker.AddSession();
        var traded = worker.AddSession();
        var conflicting = worker.AddSession();
        var mutedUntil = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var blocked = Guid.NewGuid();
        gameService.Answer = _ =>
        [
            Refusal(refused),
            new(replaced.SimulationSessionId) { Facts = Facts("account_session_replaced") },
            new(muted.SimulationSessionId) { Facts = new(null, mutedUntil, "spam", 5, [blocked]) },
            new(traded.SimulationSessionId) { ItemState = new(2, 30, 250, [new("main_hand", Guid.NewGuid(), "weapon.bronze_sword", 1, 0)]) },
            new(conflicting.SimulationSessionId) { ItemState = new(1, 99, 200, []) }
        ];

        Assert.True(await worker.Service.CompareAsync(TestContext.Current.CancellationToken));

        Assert.Equal(agreeing, worker.Held(agreeing));
        Assert.False(worker.Sessions.TryGetAccountSessionEnd(agreeing, out _));

        Assert.False(worker.Sessions.IsCurrentGeneration(refused));
        Assert.True(worker.Sessions.TryTakeInvalidation(refused.SimulationSessionId, out var refusal));
        Assert.Equal("session_revoked", refusal!.Code);
        Assert.False(worker.ItemStates.TryGet(refused.CharacterId, refused.SimulationSessionId, out _));

        Assert.True(worker.Sessions.IsCurrent(replaced));
        Assert.True(worker.Sessions.TryGetAccountSessionEnd(replaced, out var end));
        Assert.Equal("account_session_replaced", end);

        var held = worker.Held(muted);
        Assert.Equal((mutedUntil, "spam", 5L), (held.ChatMutedUntil, held.ChatMuteReason, held.BlockRevision));
        Assert.Equal([blocked], held.BlockedAccounts!);

        Assert.Equal(new PlayerCarryState(2, 30, 250), worker.Held(traded).CarryState);
        Assert.True(worker.ItemStates.TryGetItemState(traded.CharacterId, traded.SimulationSessionId, out var itemState));
        Assert.Equal("weapon.bronze_sword", Assert.Single(itemState!.Equipment).DefinitionId);

        Assert.False(worker.Sessions.IsCurrentGeneration(conflicting));
        Assert.True(worker.Sessions.TryTakeInvalidation(conflicting.SimulationSessionId, out var conflict));
        Assert.Equal("carry_state_conflict", conflict!.Code);
        Assert.False(worker.ItemStates.TryGet(conflicting.CharacterId, conflicting.SimulationSessionId, out _));
    }

    // A reconnect's join consumed its ticket, which rotated the session's token at GameService, so
    // GameService refuses the old token of the list before the join registered the new one. The
    // refusal waits for the join: the session goes on under the new token with its item state. A
    // refusal that a join ending without the session's new generation leaves ends the session.
    [Fact]
    public async Task ARefusalThatComesWhileAJoinIsInFlightWaitsForTheJoin()
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var reconnecting = worker.AddSession();
        var ended = worker.AddSession();
        gameService.Answer = _ => [Refusal(reconnecting), Refusal(ended)];
        var join = worker.Sessions.BeginJoin();

        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);

        Assert.True(worker.Sessions.IsCurrent(reconnecting));
        Assert.True(worker.Sessions.IsCurrent(ended));
        var reconnected = reconnecting with { SimulationSessionToken = "reconnected-token" };
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, worker.Sessions.Register(reconnected));
        worker.Sessions.EndJoin(join);

        Assert.True(worker.Sessions.IsCurrent(reconnected));
        Assert.True(worker.ItemStates.TryGet(reconnecting.CharacterId, reconnecting.SimulationSessionId, out _));
        Assert.False(worker.Sessions.IsCurrentGeneration(ended));
        Assert.True(worker.Sessions.TryTakeInvalidation(ended.SimulationSessionId, out var refusal));
        Assert.Equal("session_revoked", refusal!.Code);
        Assert.False(worker.ItemStates.TryGet(ended.CharacterId, ended.SimulationSessionId, out _));
    }

    // The answer speaks of the list as it was sent. What happened to a session since then is newer:
    // a reconnect, a change from a registry heartbeat, and a committed item operation all stay.
    [Fact]
    public async Task WhatChangedWhileTheListWasOnItsWayStays()
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var reconnected = worker.AddSession();
        var unmuted = worker.AddSession(session => session with { ChatMutedUntil = DateTime.UtcNow.AddHours(1), ChatMuteReason = "spam" });
        var traded = worker.AddSession();
        var left = worker.AddSession();
        gameService.Answer = request =>
        {
            Assert.Equal(4, request.Sessions.Count);
            worker.Sessions.Register(reconnected with { SimulationSessionToken = "reconnected-token", Generation = 2 });
            worker.Sessions.ApplyChanges([new(unmuted.SimulationSessionId, 9, unmuted.Generation, Facts())]);
            worker.ItemStates.ApplyCommitted(traded.CharacterId, traded.SimulationSessionId, CharacterItemState.Create(new(3, 50, 200), []), out _);
            worker.Sessions.Remove(left.CharacterId, left.SimulationSessionId, left.SimulationSessionToken);
            return
            [
                Refusal(reconnected),
                new(unmuted.SimulationSessionId) { Facts = new(null, DateTime.UtcNow.AddHours(2), "older", 0, null) },
                new(traded.SimulationSessionId) { ItemState = new(2, 30, 200, []) },
                new(left.SimulationSessionId) { Facts = Facts("account_session_ended"), ItemState = new(2, 30, 200, []) }
            ];
        };

        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);

        Assert.Equal("reconnected-token", worker.Held(reconnected).SimulationSessionToken);
        Assert.Null(worker.Held(unmuted).ChatMutedUntil);
        Assert.Equal(new PlayerCarryState(3, 50, 200), worker.Held(traded).CarryState);
        Assert.False(worker.Sessions.TryGet(left.CharacterId, out _));
        Assert.Equal(0, worker.Sessions.PendingInvalidationCount);
    }

    // The interval spreads the lists of workers that started together, so the first one goes after
    // half to one whole interval. A list whose request or answer got lost goes again after the
    // registry heartbeat interval, with the sessions that the worker holds then, and ends nothing.
    [Theory]
    [InlineData("server_error")]
    [InlineData("lost_request")]
    [InlineData("lost_answer")]
    public async Task AFailedComparisonIsSentAgainAfterTheRegistryHeartbeatIntervalAndEndsNoSession(string failure)
    {
        var time = new SteppedTimeProvider(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var gameService = new ComparisonHandler { Time = time, Failure = failure, FailuresBeforeAnswer = 2 };
        using var worker = new ComparisonWorker(gameService, time: time);
        var staying = worker.AddSession();
        var leaving = worker.AddSession();
        await worker.StartAsync(gameService);

        await worker.AdvanceToRequestAsync(1);
        Assert.InRange(gameService.Times[0], Interval / 2, Interval + TimeSpan.FromSeconds(1));
        Assert.True(worker.Sessions.IsCurrent(staying));
        Assert.True(worker.Sessions.IsCurrent(leaving));
        worker.Sessions.Remove(leaving.CharacterId, leaving.SimulationSessionId, leaving.SimulationSessionToken);
        await worker.AdvanceToRequestAsync(4);

        var times = gameService.Times;
        // The clock moves in steps of a second, within which a request may arrive.
        var gaps = times.Zip(times.Skip(1), (earlier, later) => later - earlier).ToArray();
        Assert.Equal(3, gaps.Length);
        Assert.All(
            gaps.Zip([RegistryInterval, RegistryInterval, Interval]),
            gap => Assert.InRange(gap.First, gap.Second - TimeSpan.FromSeconds(1), gap.Second + TimeSpan.FromSeconds(1)));
        Assert.Equal(2, gameService.Requests[0].Sessions.Count);
        Assert.Equal(staying.SimulationSessionId, Assert.Single(gameService.Requests[1].Sessions).SimulationSessionId);
        Assert.Equal(staying, worker.Held(staying));
        Assert.Equal(0, worker.Sessions.PendingInvalidationCount);
        await worker.StopAsync();
    }

    // A failure that the same request cannot get past, such as a malformed request or an answer
    // that does not fit the list, is not sent again before its time, and it ends no session.
    [Theory]
    [InlineData("refused")]
    [InlineData("invalid_answer")]
    public async Task AComparisonThatCannotSucceedIsNotSentAgainSoonerAndEndsNoSession(string failure)
    {
        var gameService = new ComparisonHandler { Failure = failure, FailuresBeforeAnswer = int.MaxValue };
        using var worker = new ComparisonWorker(gameService);
        var session = worker.AddSession();

        Assert.True(await worker.Service.CompareAsync(TestContext.Current.CancellationToken));

        Assert.Single(gameService.Requests);
        Assert.Equal(session, worker.Held(session));
        Assert.Equal(0, worker.Sessions.PendingInvalidationCount);
    }

    // While GameService does not answer the registry heartbeat, a list would only spend its timeout.
    // The one that came due meanwhile goes right after GameService answers again.
    [Fact]
    public async Task NoComparisonGoesWhileGameServiceDoesNotAnswer()
    {
        var time = new SteppedTimeProvider(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var gameService = new ComparisonHandler { Time = time };
        var availability = new GameServiceAvailability(time, NullLogger<GameServiceAvailability>.Instance);
        using var worker = new ComparisonWorker(gameService, availability, time);
        worker.AddSession();
        await worker.StartAsync(gameService);
        availability.HeartbeatFailed("auth_service_unavailable");

        time.Advance(3 * Interval);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Empty(gameService.Requests);

        availability.HeartbeatSucceeded();
        await gameService.WaitForRequestsAsync(1);
        await worker.StopAsync();

        Assert.Equal(3 * Interval, Assert.Single(gameService.Times));
    }

    // GameService learns at once that the players left, so they can enter again without waiting for
    // the lease of the worker that went.
    [Fact]
    public async Task AStoppingWorkerReleasesEverySession()
    {
        var gameService = new ComparisonHandler();
        using var worker = new ComparisonWorker(gameService);
        var sessions = Enumerable.Range(0, 20).Select(_ => worker.AddSession()).ToArray();
        await worker.StartAsync(gameService);

        await worker.StopAsync();

        Assert.Equal(sessions.Select(session => session.SimulationSessionId).Order(), gameService.Released.Order());
        Assert.Empty(worker.Sessions.ListActiveSessions());
        Assert.Empty(gameService.Requests);
    }

    // During an outage every release would spend its timeout, and the lease expires on its own.
    [Fact]
    public async Task AWorkerThatStopsDuringAnOutageReleasesNothing()
    {
        var gameService = new ComparisonHandler();
        var availability = new GameServiceAvailability(TimeProvider.System, NullLogger<GameServiceAvailability>.Instance);
        using var worker = new ComparisonWorker(gameService, availability);
        worker.AddSession();
        await worker.StartAsync(gameService);
        availability.HeartbeatFailed("auth_service_unavailable");

        await worker.StopAsync();

        Assert.Empty(gameService.Released);
    }

    // An operator sees whether the comparisons find differences, which lost messages leave behind,
    // or fail.
    [Fact]
    public async Task AComparisonIsCountedAsAgreedRepairedOrFailed()
    {
        using var metrics = new PresenceMetrics();
        using var counts = new PresenceMetricsListener();
        var gameService = new ComparisonHandler { Failure = "server_error", FailuresBeforeAnswer = 1 };
        using var worker = new ComparisonWorker(gameService, metrics: metrics);
        var session = worker.AddSession();

        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);
        Assert.Equal((0, 0, 1), Outcomes());
        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);
        Assert.Equal((1, 0, 1), Outcomes());
        gameService.Answer = _ => [Refusal(session)];
        await worker.Service.CompareAsync(TestContext.Current.CancellationToken);
        Assert.Equal((1, 1, 1), Outcomes());

        (long Agreed, long Repaired, long Failed) Outcomes()
        {
            const string instrument = "simulation_worker.presence.session_comparisons";
            return (counts.Of(instrument, "agreed"), counts.Of(instrument, "repaired"), counts.Of(instrument, "failed"));
        }
    }

    private static SimulationSessionDifference Refusal(ActiveSimulationSession session)
    {
        return new SimulationSessionDifference(session.SimulationSessionId)
        {
            Error = new SimulationWorkerErrorResponse("invalid_simulation_session", "Gone.")
        };
    }

    private static SimulationSessionFacts Facts(string? accountSessionEnded = null)
    {
        return new SimulationSessionFacts(accountSessionEnded, null, null, 0, null);
    }

    // The worker's session store, item states, and comparison service over a scripted GameService.
    private sealed class ComparisonWorker : IDisposable
    {
        private readonly HttpClient httpClient;
        private readonly SteppedTimeProvider? time;
        private ComparisonHandler? gameService;

        public ComparisonWorker(
            ComparisonHandler gameService,
            GameServiceAvailability? availability = null,
            SteppedTimeProvider? time = null,
            PresenceMetrics? metrics = null)
        {
            this.time = time;
            httpClient = new HttpClient(gameService) { BaseAddress = new Uri("http://game-service.test") };
            var client = new GameServiceClient(httpClient);
            Releases = new SimulationSessionReleaseService(client, Sessions, new CharacterSessionStores());
            Service = new SimulationSessionComparisonService(
                client,
                Releases,
                Sessions,
                ItemStates,
                new SimulationWorkerIdentity(RuntimeId, DateTime.UtcNow),
                CreateConfig(),
                NullLogger<SimulationSessionComparisonService>.Instance,
                availability,
                time,
                metrics);
        }

        public ActiveSimulationSessionStore Sessions { get; } = new();

        public CharacterItemStateStore ItemStates { get; } = new();

        public SimulationSessionComparisonService Service { get; }

        public SimulationSessionReleaseService Releases { get; }

        // A joined session at item-state revision 1.
        public ActiveSimulationSession AddSession(Func<ActiveSimulationSession, ActiveSimulationSession>? configure = null)
        {
            var session = new ActiveSimulationSession(
                Guid.NewGuid(),
                "token-" + Guid.NewGuid().ToString("N"),
                Guid.NewGuid(),
                Guid.NewGuid(),
                "Compared Hero",
                "local-shard-1",
                "development-world-1",
                WorkerId,
                RuntimeId,
                DateTime.UtcNow,
                DateTime.UtcNow.AddMinutes(2),
                new PlayerCarryState(1, 10, 200),
                false)
            {
                Generation = 1,
                LeaseEpoch = 1
            };
            session = configure?.Invoke(session) ?? session;
            Assert.Equal(ActiveSimulationSessionRegistration.Joined, Sessions.Register(session));
            ItemStates.Register(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterItemState.Create(session.CarryState, []),
                out _);
            return session;
        }

        public void EndAccountSession(ActiveSimulationSession session)
        {
            Assert.True(Sessions.MarkAccountSessionEnded(
                session.CharacterId,
                session.SimulationSessionId,
                session.SimulationSessionToken,
                "account_session_ended"));
        }

        public ActiveSimulationSession Held(ActiveSimulationSession session)
        {
            Assert.True(Sessions.TryGet(session.CharacterId, out var held));
            return held!;
        }

        public async Task StartAsync(ComparisonHandler handler)
        {
            gameService = handler;
            await Service.StartAsync(TestContext.Current.CancellationToken);
            await WaitForTimerAsync();
        }

        public Task StopAsync()
        {
            return Service.StopAsync(CancellationToken.None);
        }

        // Moves the clock one second at a time until the request arrived and was answered.
        public async Task AdvanceToRequestAsync(int request)
        {
            while (gameService!.Requests.Count < request)
            {
                time!.Advance(TimeSpan.FromSeconds(1));
                await WaitForTimerAsync();
            }
        }

        // On the stepped clock the service waits for its next comparison again.
        private async Task WaitForTimerAsync()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (time is { PendingTimers: 0 })
            {
                await Task.Delay(1, timeout.Token);
            }
        }

        public void Dispose()
        {
            Service.Dispose();
            httpClient.Dispose();
        }
    }

    // Answers session comparisons: first FailuresBeforeAnswer failures of the given kind, then the
    // differences that Answer names, none by default. Releases always succeed.
    private sealed class ComparisonHandler : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private readonly List<SimulationSessionComparisonRequest> requests = [];
        private readonly List<string> paths = [];
        private readonly List<TimeSpan> times = [];
        private readonly List<Guid> released = [];

        public SteppedTimeProvider? Time { get; init; }

        public string? Failure { get; init; }

        public int FailuresBeforeAnswer { get; init; }

        // A release is answered once this is done.
        public Task ReleaseAnswer { get; init; } = Task.CompletedTask;

        // Runs when a list arrived, before the answer goes back.
        public Func<SimulationSessionComparisonRequest, SimulationSessionDifference[]> Answer { get; set; } = _ => [];

        public List<SimulationSessionComparisonRequest> Requests => Read(requests);

        public List<string> Paths => Read(paths);

        // When each list arrived, since the start of the stepped clock.
        public List<TimeSpan> Times => Read(times);

        public List<Guid> Released => Read(released);

        public async Task WaitForRequestsAsync(int count)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (Requests.Count < count)
            {
                await Task.Delay(1, timeout.Token);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/release", StringComparison.Ordinal))
            {
                var sessionId = Guid.Parse(request.RequestUri.Segments[^2].TrimEnd('/'));
                lock (gate)
                {
                    released.Add(sessionId);
                }

                await ReleaseAnswer;
                return Json(new SimulationSessionLeaseResponse(
                    sessionId,
                    Guid.NewGuid(),
                    "local-shard-1",
                    WorkerId,
                    RuntimeId,
                    DateTime.UtcNow,
                    1,
                    10,
                    200,
                    true));
            }

            var comparison = (await request.Content!.ReadFromJsonAsync<SimulationSessionComparisonRequest>(cancellationToken))!;
            int count;
            lock (gate)
            {
                requests.Add(comparison);
                paths.Add(path);
                times.Add(Time?.Elapsed ?? TimeSpan.Zero);
                count = requests.Count;
            }

            return count > FailuresBeforeAnswer
                ? Json(new SimulationSessionComparisonResponse(Answer(comparison)))
                : Failure switch
                {
                    "server_error" => Problem(HttpStatusCode.ServiceUnavailable),
                    "refused" => Problem(HttpStatusCode.BadRequest),
                    "invalid_answer" => Json(new { differences = new[] { new { simulationSessionId = Guid.NewGuid() } } }),
                    "lost_request" => throw new HttpRequestException("GameService cannot be reached."),
                    "lost_answer" => throw new TaskCanceledException("The answer did not come in time."),
                    _ => throw new InvalidOperationException($"The test names no failure like {Failure}.")
                };
        }

        private List<T> Read<T>(List<T> list)
        {
            lock (gate)
            {
                return [.. list];
            }
        }

        private static HttpResponseMessage Problem(HttpStatusCode status)
        {
            return new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(new { code = "game_service_failure", detail = "GameService failed." })
            };
        }

        private static HttpResponseMessage Json<T>(T value)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        }
    }

    private static SimulationWorkerConfig CreateConfig()
    {
        return new SimulationWorkerConfig(
            WorkerId,
            "local-fleet",
            "local-node-1",
            "local-shard-1",
            "development-world-1",
            "CollisionData",
            27015,
            "127.0.0.1",
            27015,
            100,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(15),
            15,
            new MovementSimulationSettings(30, 5f, 720f, -24f, -2f, 0f, -14f, 14f, -14f, 14f),
            new MovementSpawnConfig(0f, 0f, -1f, 0f),
            [new Uri("http://game-service.test")],
            TimeSpan.FromSeconds(2),
            "test-simulation-worker-secret-at-least-32-characters",
            Interval,
            RegistryInterval);
    }
}
