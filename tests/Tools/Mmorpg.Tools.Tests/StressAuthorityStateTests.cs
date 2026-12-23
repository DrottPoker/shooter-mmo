using Mmorpg.GameProtocol;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class StressAuthorityStateTests
{
    [Fact]
    public void TicketIsExactRuntimeBoundAndOneUse()
    {
        var (state, options, registration) = CreateRegisteredState();
        var issued = state.IssueTicket(7);
        var wrongRuntime = state.ConsumeTicket(Consume(issued, options, "wrong-runtime"));

        Assert.False(wrongRuntime.Succeeded);
        Assert.Equal("wrong_simulation_assignment", wrongRuntime.Problem!.Code);

        // A proof made with another key neither consumes the ticket nor joins.
        var forged = state.ConsumeTicket(Consume(issued, options, registration.RuntimeId, RealtimeTransportKeys.CreateTransportKey()));
        Assert.False(forged.Succeeded);
        Assert.Equal("invalid_join_ticket", forged.Problem!.Code);

        var consumed = state.ConsumeTicket(Consume(issued, options, registration.RuntimeId));
        Assert.True(consumed.Succeeded);
        Assert.True(consumed.Value!.IsSyntheticBot);
        Assert.Equal(issued.TransportKey, consumed.Value.TransportKey);
        Assert.Equal(0, consumed.Value.ItemStateRevision);
        Assert.Equal(0, consumed.Value.CarriedWeight);
        Assert.Equal(200, consumed.Value.CarryCapacity);

        var consumedAgain = state.ConsumeTicket(Consume(issued, options, registration.RuntimeId));
        Assert.False(consumedAgain.Succeeded);
        Assert.Equal("invalid_join_ticket", consumedAgain.Problem!.Code);
    }

    // The consume request a worker forwards from the bot's join request, proved with the
    // ticket's key unless another key is given.
    private static StressConsumeTicketRequest Consume(
        StressIssuedTicket issued,
        StressGeneratorOptions options,
        string runtimeId,
        byte[]? transportKey = null)
    {
        using var keys = RealtimeTransportKeys.Derive(transportKey ?? issued.TransportKey);
        var request = RealtimeJoinProof.CreateRequest(keys.ProofKey, issued.TicketId, options.ShardId);
        return new StressConsumeTicketRequest(
            request.TicketId,
            request.ClientNonce,
            request.Proof,
            RealtimeProtocol.Version,
            options.WorkerId,
            runtimeId,
            options.ShardId);
    }

    // The comparison names only the sessions that the worker must end, each on its own.
    [Fact]
    public void SessionComparisonAndReleaseRequireExactCredentialsPerSession()
    {
        var (state, options, registration) = CreateRegisteredState();
        var issued = state.IssueTicket(11);
        var consumed = state.ConsumeTicket(Consume(issued, options, registration.RuntimeId));

        Assert.True(consumed.Succeeded);
        var session = consumed.Value!;
        var unknown = Guid.NewGuid();
        var comparison = state.CompareSessions(
            options.WorkerId,
            new StressSessionComparisonRequest(
                registration.RuntimeId,
                [
                    new StressSessionComparisonEntry(session.SimulationSessionId, "wrong-token"),
                    new StressSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken),
                    new StressSessionComparisonEntry(unknown, session.SimulationSessionToken)
                ]));
        Assert.True(comparison.Succeeded);
        Assert.Collection(
            comparison.Value!.Differences,
            difference => Assert.Equal(
                (session.SimulationSessionId, "simulation_session_changed"),
                (difference.SimulationSessionId, difference.Error.Code)),
            difference => Assert.Equal(unknown, difference.SimulationSessionId));
        Assert.Equal((1L, 1L), (state.CaptureCounters().ComparedSessions, state.CaptureCounters().SessionComparisons));

        // A worker without sessions compares its empty list too.
        var empty = state.CompareSessions(options.WorkerId, new StressSessionComparisonRequest(registration.RuntimeId, []));
        Assert.True(empty.Succeeded);
        Assert.Empty(empty.Value!.Differences);
        Assert.Equal((1L, 2L), (state.CaptureCounters().ComparedSessions, state.CaptureCounters().SessionComparisons));

        var release = state.ReleaseSession(
            session.SimulationSessionId,
            new StressSessionCredentialRequest(
                registration.RuntimeId,
                session.SimulationSessionToken));
        Assert.True(release.Succeeded);
        Assert.True(release.Value!.Released);
        Assert.Equal(0, state.CaptureCounters().ActiveSessions);
    }

    // The authority grants the worker its session lease as GameService does: every heartbeat of a
    // runtime renews the same epoch, and a worker that went offline gets a new one without sessions.
    [Fact]
    public void TheSessionLeaseKeepsItsEpochUntilItEnds()
    {
        var (state, options, registration) = CreateRegisteredState();
        var issued = state.IssueTicket(11);
        Assert.True(state.ConsumeTicket(Consume(issued, options, registration.RuntimeId)).Succeeded);

        Assert.Equal((150, 1L), Renew());
        Assert.Equal((150, 1L), Renew());
        Assert.Equal(1, state.CaptureCounters().ActiveSessions);

        Assert.True(state.MarkWorkerOffline(options.WorkerId, new StressWorkerOfflineRequest(registration.RuntimeId)).Succeeded);
        Assert.Equal((150, 2L), Renew());
        Assert.Equal(0, state.CaptureCounters().ActiveSessions);

        (int Seconds, long Epoch) Renew()
        {
            var heartbeat = state.RegisterWorker(options.WorkerId, Heartbeat(options, registration));
            Assert.True(heartbeat.Succeeded);
            return (heartbeat.Value!.SessionLeaseSeconds, heartbeat.Value.SessionLeaseEpoch);
        }
    }

    [Fact]
    public void StressIdentityUsesReadableBotNameWithoutDatabaseRecords()
    {
        var (state, _, _) = CreateRegisteredState();

        var issued = state.IssueTicket(42);

        Assert.Equal("Stress Bot 42", issued.CharacterName);
        Assert.NotEqual(Guid.Empty, issued.AccountId);
        Assert.NotEqual(Guid.Empty, issued.CharacterId);
    }

    [Fact]
    public void CapturedWorkerRegistrationUsesLatestHeartbeat()
    {
        var (state, options, registration) = CreateRegisteredState();
        var heartbeat = state.RegisterWorker(options.WorkerId, Heartbeat(options, registration, activeConnections: 7));

        Assert.True(heartbeat.Succeeded);
        Assert.Equal(7, state.CaptureWorkerRegistration()!.ActiveConnections);
        Assert.Equal(2, state.CaptureCounters().WorkerHeartbeats);
    }

    private static StressWorkerHeartbeatRequest Heartbeat(
        StressGeneratorOptions options,
        StressWorkerRegistration registration,
        int activeConnections = 0)
    {
        return new StressWorkerHeartbeatRequest(
            options.FleetId,
            options.NodeId,
            options.ShardId,
            registration.RuntimeId,
            registration.StartedAt,
            options.WorkerHost,
            options.WorkerUdpPort,
            100,
            activeConnections,
            RealtimeProtocol.Version,
            "simulation-revision",
            "collision-revision",
            "item-catalog-revision",
            "quest-catalog-revision",
            "ability-catalog-revision");
    }

    private static (
        StressAuthorityState State,
        StressGeneratorOptions Options,
        StressWorkerRegistration Registration) CreateRegisteredState()
    {
        var options = StressGeneratorOptions.Parse(
            ["--worker-secret", "0123456789abcdef0123456789abcdef"],
            Directory.GetCurrentDirectory());
        var state = new StressAuthorityState(options);
        const string runtimeId = "stress-runtime-1";
        var heartbeat = state.RegisterWorker(
            options.WorkerId,
            new StressWorkerHeartbeatRequest(
                options.FleetId,
                options.NodeId,
                options.ShardId,
                runtimeId,
                DateTime.UtcNow,
                options.WorkerHost,
                options.WorkerUdpPort,
                100,
                0,
                RealtimeProtocol.Version,
                "simulation-revision",
                "collision-revision",
                "item-catalog-revision",
                "quest-catalog-revision",
                "ability-catalog-revision"));

        Assert.True(heartbeat.Succeeded);
        var value = heartbeat.Value!;
        return (
            state,
            options,
            new StressWorkerRegistration(
                value.WorkerId,
                value.RuntimeId,
                value.FleetId,
                value.NodeId,
                value.ShardId,
                value.WorldId,
                value.Host,
                value.UdpPort,
                value.MaxConnections,
                value.ActiveConnections,
                value.ProtocolVersion,
                value.SimulationRevision,
                value.CollisionRevision,
                DateTime.UtcNow,
                value.LastHeartbeatAt,
                value.OnlineUntil,
                value.ItemCatalogRevision,
                value.QuestCatalogRevision,
                value.AbilityCatalogRevision));
    }
}
