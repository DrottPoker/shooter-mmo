using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.Tests.Realtime;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests;

// What the registry heartbeat does for the sessions: it renews the one lease that they all live on,
// brings what changed for them, and confirms what the worker applied. Any request and any answer may
// be lost, so a confirmation goes with every heartbeat until one that carried it was answered, and a
// failed heartbeat ends no session. Everything runs in fake time.
public sealed class SimulationWorkerSessionLeaseTests
{
    private static readonly TimeSpan SessionLease = TimeSpan.FromSeconds(150);

    // GameService keeps a change until it hears the confirmation. Whether it heard one that went with
    // a lost heartbeat, the worker cannot know, so it confirms again until an answer comes.
    [Theory]
    [InlineData(Outcome.LostRequest)]
    [InlineData(Outcome.LostAnswer)]
    [InlineData(Outcome.ServerError)]
    public async Task AConfirmationGoesWithEveryHeartbeatUntilOneOfThemWasAnswered(Outcome failure)
    {
        using var worker = new HeartbeatWorker();
        var session = worker.AddSession();
        worker.GameService.Changes = [Muted(session, revision: 5)];
        await worker.StartAsync();
        Assert.Null(worker.GameService.Heartbeats[0].ConfirmedSessionChanges);
        Assert.Equal("spam", worker.Held(session).ChatMuteReason);

        worker.GameService.Changes = [];
        worker.GameService.Next = failure;
        await worker.AdvanceToNextHeartbeatAsync();
        await worker.AdvanceToNextHeartbeatAsync();
        worker.GameService.Next = Outcome.Answered;
        await worker.AdvanceToNextHeartbeatAsync();
        await worker.AdvanceToNextHeartbeatAsync();

        var confirmation = new SimulationSessionChangeConfirmation(session.SimulationSessionId, 5);
        var heartbeats = worker.GameService.Heartbeats;
        Assert.Equal(5, heartbeats.Count);
        Assert.All(heartbeats.GetRange(1, 3), heartbeat => Assert.Equal([confirmation], heartbeat.ConfirmedSessionChanges!));
        Assert.Null(heartbeats[4].ConfirmedSessionChanges);
        Assert.True(worker.Sessions.IsCurrent(session));
    }

    // A lost answer takes its changes along. The worker knows nothing of them, so it confirms
    // nothing, and GameService names them again in the next answer.
    [Fact]
    public async Task AChangeInALostAnswerIsNotConfirmedAndIsAppliedWhenItComesAgain()
    {
        using var worker = new HeartbeatWorker();
        var session = worker.AddSession();
        await worker.StartAsync();

        worker.GameService.Changes = [Muted(session, revision: 5)];
        worker.GameService.Next = Outcome.LostAnswer;
        await worker.AdvanceToNextHeartbeatAsync();
        Assert.Null(worker.Held(session).ChatMuteReason);
        Assert.Empty(worker.Sessions.ListChangeConfirmations(1_000));

        worker.GameService.Next = Outcome.Answered;
        await worker.AdvanceToNextHeartbeatAsync();
        Assert.Null(worker.GameService.Heartbeats[^1].ConfirmedSessionChanges);
        Assert.Equal("spam", worker.Held(session).ChatMuteReason);
    }

    // The answer to the heartbeat that confirms a change may name the next one for the same session.
    // The delivery of the older confirmation must not take the newer one along.
    [Fact]
    public async Task AChangeInTheAnswerToTheConfirmationOfAnOlderOneIsConfirmedNext()
    {
        using var worker = new HeartbeatWorker();
        var session = worker.AddSession();
        worker.GameService.Changes = [Muted(session, revision: 5)];
        await worker.StartAsync();

        worker.GameService.Changes = [Muted(session, revision: 6)];
        await worker.AdvanceToNextHeartbeatAsync();
        worker.GameService.Changes = [];
        await worker.AdvanceToNextHeartbeatAsync();

        Assert.Equal(
            [5, 6],
            worker.GameService.Heartbeats.Skip(1).Select(heartbeat => Assert.Single(heartbeat.ConfirmedSessionChanges!).Revision));
    }

    // The end of an account session marks the session, which goes on for the character's body.
    [Fact]
    public async Task AnEndedAccountSessionMarksTheSessionWithoutEndingIt()
    {
        using var worker = new HeartbeatWorker();
        var session = worker.AddSession();
        var other = worker.AddSession();
        worker.GameService.Changes =
        [
            new(session.SimulationSessionId, 5, session.Generation, new SimulationSessionFacts("account_session_replaced", null, null, 0, null))
        ];

        await worker.StartAsync();

        Assert.True(worker.Sessions.TryGetAccountSessionEnd(session, out var code));
        Assert.Equal("account_session_replaced", code);
        Assert.True(worker.Sessions.IsCurrent(session));
        Assert.False(worker.Sessions.TryGetAccountSessionEnd(other, out _));
    }

    // GameService grants a new epoch only after the lease before it ran out, and it has released those
    // sessions by then. The worker ends them even though its own clock says that the lease goes on,
    // tells the operator, and keeps a session that joined under the new lease.
    [Fact]
    public async Task AnAnswerWithANewEpochEndsTheSessionsOfTheLeaseBeforeIt()
    {
        using var worker = new HeartbeatWorker();
        var released = worker.AddSession();
        await worker.StartAsync();
        var joinedUnderTheNewLease = worker.AddSession(leaseEpoch: 2);

        worker.GameService.LeaseEpoch = 2;
        await worker.AdvanceToNextHeartbeatAsync();
        await worker.AdvanceToNextHeartbeatAsync();

        Assert.False(worker.Sessions.IsCurrent(released));
        Assert.True(worker.Sessions.TryTakeInvalidation(released.SimulationSessionId, out var invalidation));
        Assert.Equal("session_expired", invalidation!.Code);
        Assert.True(worker.Sessions.IsCurrent(joinedUnderTheNewLease));
        Assert.Single(worker.Logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    // Failed heartbeats neither renew the lease nor end a session before it ran out. It counts from
    // the send time of the last answered heartbeat, since GameService's lease began before its answer
    // came: the answer here takes five seconds.
    [Fact]
    public async Task TheSessionLeaseCountsFromTheSendTimeOfTheLastAnsweredHeartbeat()
    {
        using var worker = new HeartbeatWorker();
        var session = worker.AddSession();
        worker.GameService.AnswerDelay = TimeSpan.FromSeconds(5);
        await worker.StartAsync();
        Assert.Equal(TimeSpan.FromSeconds(5), worker.Time.Elapsed);

        worker.GameService.AnswerDelay = TimeSpan.Zero;
        worker.GameService.Next = Outcome.LostRequest;
        while (worker.Time.Elapsed < SessionLease - TimeSpan.FromSeconds(1))
        {
            await worker.AdvanceAsync();
        }

        Assert.True(worker.Sessions.IsCurrent(session));
        await worker.AdvanceAsync();
        Assert.False(worker.Sessions.IsCurrent(session));
    }

    // What the scripted GameService does with a heartbeat. The worker sees no difference between a
    // request and an answer that got lost, but GameService handled the one whose answer was lost.
    public enum Outcome
    {
        Answered,
        LostRequest,
        LostAnswer,
        ServerError
    }

    private static SimulationSessionChange Muted(ActiveSimulationSession session, long revision)
    {
        return new SimulationSessionChange(
            session.SimulationSessionId,
            revision,
            session.Generation,
            new SimulationSessionFacts(null, DateTime.UnixEpoch.AddYears(100), "spam", 0, null));
    }

    // The registry heartbeat of one worker on a stepped clock.
    private sealed class HeartbeatWorker : IDisposable
    {
        private readonly HttpClient httpClient;
        private readonly SimulationWorkerHeartbeatService service;
        private readonly RealtimeTransportReadiness readiness = new();

        public HeartbeatWorker()
        {
            Sessions = new ActiveSimulationSessionStore(Time);
            GameService = new HeartbeatGameService(Time);
            httpClient = new HttpClient(GameService) { BaseAddress = new Uri("http://game-service.test") };
            service = new SimulationWorkerHeartbeatService(
                new GameServiceClient(httpClient),
                RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions()) with
                {
                    RegistryHeartbeatInterval = TimeSpan.FromSeconds(10)
                },
                new SimulationWorkerIdentity(RealtimeServerHarness.RuntimeId, DateTime.UtcNow.AddMinutes(-1)),
                Sessions,
                readiness,
                CollisionTestWorldFactory.Create(),
                ItemCatalogTestData.CompileFixture(),
                QuestCatalogTestData.CompileFixture(),
                AbilityCatalogTestData.Compile(),
                CombatRulesLoader.Load(Path.Combine(AppContext.BaseDirectory, SimulationWorkerConfig.DefaultCombatRulesPath)),
                new SimulationShardRules(),
                Logger,
                timeProvider: Time);
        }

        public SteppedTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));

        public HeartbeatGameService GameService { get; }

        public ActiveSimulationSessionStore Sessions { get; }

        public CapturingLogger<SimulationWorkerHeartbeatService> Logger { get; } = new();

        public ActiveSimulationSession AddSession(long leaseEpoch = 1)
        {
            var session = RealtimeTestSessions.Create() with { LeaseEpoch = leaseEpoch, Generation = 1 };
            Assert.Equal(ActiveSimulationSessionRegistration.Joined, Sessions.Register(session));
            return session;
        }

        public ActiveSimulationSession Held(ActiveSimulationSession session)
        {
            Assert.True(Sessions.TryGet(session.CharacterId, out var held));
            return held!;
        }

        // Starts the service and lets the first heartbeat be answered.
        public async Task StartAsync()
        {
            await service.StartAsync(TestContext.Current.CancellationToken);
            readiness.MarkListening(27015);
            await SettleAsync(heartbeats: 1);
        }

        public async Task AdvanceToNextHeartbeatAsync()
        {
            var next = GameService.Heartbeats.Count + 1;
            while (GameService.Heartbeats.Count < next)
            {
                await AdvanceAsync();
            }
        }

        // Moves the clock one second and lets the service handle what came due.
        public async Task AdvanceAsync()
        {
            Time.Advance(TimeSpan.FromSeconds(1));
            await SettleAsync(GameService.Heartbeats.Count);
        }

        // The service handled the answer of the last heartbeat and waits on the clock for the next.
        private async Task SettleAsync(int heartbeats)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (GameService.Heartbeats.Count < heartbeats || Time.PendingTimers == 0)
            {
                await Task.Delay(1, timeout.Token);
            }
        }

        public void Dispose()
        {
            service.Dispose();
            httpClient.Dispose();
        }
    }

    private sealed class HeartbeatGameService(SteppedTimeProvider time) : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private readonly List<SimulationWorkerHeartbeatRequest> heartbeats = [];

        // What happens to every heartbeat from now on.
        public Outcome Next { get; set; }

        public long LeaseEpoch { get; set; } = 1;

        public IReadOnlyList<SimulationSessionChange> Changes { get; set; } = [];

        // How far the clock moves between the request and its answer.
        public TimeSpan AnswerDelay { get; set; }

        // Every heartbeat that the worker sent, also those that were lost.
        public List<SimulationWorkerHeartbeatRequest> Heartbeats
        {
            get
            {
                lock (gate)
                {
                    return [.. heartbeats];
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var heartbeat = (await request.Content!.ReadFromJsonAsync<SimulationWorkerHeartbeatRequest>(cancellationToken))!;
            time.Advance(AnswerDelay);
            lock (gate)
            {
                heartbeats.Add(heartbeat);
            }

            return Next switch
            {
                Outcome.LostRequest => throw new HttpRequestException("GameService cannot be reached."),
                Outcome.LostAnswer => throw new TaskCanceledException("The answer did not come in time."),
                Outcome.ServerError => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = JsonContent.Create(new { code = "game_service_failure", detail = "GameService failed." })
                },
                _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Answer(heartbeat)) }
            };
        }

        private SimulationWorkerHeartbeatResponse Answer(SimulationWorkerHeartbeatRequest heartbeat)
        {
            var now = time.GetUtcNow().UtcDateTime;
            return new SimulationWorkerHeartbeatResponse(
                RealtimeServerHarness.WorkerId,
                heartbeat.RuntimeId,
                heartbeat.FleetId,
                heartbeat.NodeId,
                heartbeat.ShardId,
                heartbeat.WorldId,
                "mvp-open-risk",
                heartbeat.Host,
                heartbeat.UdpPort,
                heartbeat.MaxConnections,
                heartbeat.ActiveConnections,
                heartbeat.ProtocolVersion,
                heartbeat.SimulationRevision,
                heartbeat.CollisionRevision,
                heartbeat.ItemCatalogRevision,
                heartbeat.QuestCatalogRevision,
                heartbeat.AbilityCatalogRevision,
                now,
                now.AddSeconds(30),
                (int)SessionLease.TotalSeconds,
                LeaseEpoch)
            {
                SessionChanges = Changes
            };
        }
    }
}
