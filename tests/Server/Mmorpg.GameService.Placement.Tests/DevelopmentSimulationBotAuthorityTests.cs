using Microsoft.Extensions.Configuration;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Placement.Tests;

public sealed class DevelopmentSimulationBotAuthorityTests
{
    [Fact]
    public void ConfigurationRejectsEnabledBotsOutsideDevelopment()
    {
        var configuration = CreateConfiguration(
            new Dictionary<string, string?>
            {
                ["DevelopmentSimulationBots:Enabled"] = "true",
                ["ACTIVE_SIMULATION_BOTS_SECRET"] = new string('s', 32)
            });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            DevelopmentSimulationBotOptions.FromConfiguration(
                configuration,
                isDevelopment: false));

        Assert.Contains("only be true in the Development environment", exception.Message);
    }

    [Fact]
    public void ConfigurationRejectsShortAuthoritySecretWhenEnabled()
    {
        var configuration = CreateConfiguration(
            new Dictionary<string, string?>
            {
                ["DevelopmentSimulationBots:Enabled"] = "true",
                ["ACTIVE_SIMULATION_BOTS_SECRET"] = "too-short"
            });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            DevelopmentSimulationBotOptions.FromConfiguration(
                configuration,
                isDevelopment: true));

        Assert.Contains("non-placeholder secret of at least 32 characters", exception.Message);
    }

    [Fact]
    public void TicketIsOneUseAndSessionSupportsHeartbeatAndRelease()
    {
        var timeProvider = new TestTimeProvider(new DateTimeOffset(
            2026,
            7,
            14,
            10,
            0,
            0,
            TimeSpan.Zero));
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            timeProvider);
        var botInstanceId = Guid.NewGuid();
        var issued = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(
                botInstanceId,
                7,
                "local-shard-1"),
            CreatePlacement());

        Assert.True(issued.Succeeded);
        Assert.Equal("Active Bot 7", issued.Value!.CharacterName);

        var consumeRequest = JoinTicketProofs.Consume(
            issued.Value,
            "worker-1",
            "runtime-1",
            "local-shard-1");
        Assert.True(authority.TryConsumeTicket(consumeRequest, out var consumed));
        Assert.True(consumed.Succeeded);
        Assert.False(consumed.Value!.IsReconnect);
        Assert.True(consumed.Value.IsSyntheticBot);

        Assert.True(authority.TryConsumeTicket(consumeRequest, out var consumedAgain));
        Assert.False(consumedAgain.Succeeded);
        Assert.Equal("invalid_join_ticket", consumedAgain.Error!.Code);

        timeProvider.Advance(TimeSpan.FromSeconds(5));
        var credentials = new SimulationSessionCredentialRequest(
            "runtime-1",
            consumed.Value.SimulationSessionToken);
        var entry = new SimulationSessionComparisonEntry(
            consumed.Value.SimulationSessionId,
            consumed.Value.SimulationSessionToken);
        Assert.Null(Assert.Single(authority.CompareSessions("worker-1", "runtime-1", [entry]).Values));

        // The comparison is what renews a bot session, so it outlives the end it started with.
        timeProvider.Advance(TimeSpan.FromSeconds(28));
        Assert.True(consumed.Value.SessionExpiresAt < timeProvider.GetUtcNow().UtcDateTime);
        Assert.Null(Assert.Single(authority.CompareSessions("worker-1", "runtime-1", [entry]).Values));

        Assert.True(authority.TryReleaseSession(
            consumed.Value.SimulationSessionId,
            "worker-1",
            credentials,
            out var release));
        Assert.True(release.Succeeded);
        Assert.True(release.Value!.Released);

        var snapshot = authority.CaptureSnapshot();
        Assert.Equal(1, snapshot.Identities);
        Assert.Equal(0, snapshot.PendingTickets);
        Assert.Equal(0, snapshot.ActiveSessions);
        Assert.Equal(1, snapshot.ReleasedOrExpiredSessions);

        var reissued = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(
                botInstanceId,
                7,
                "local-shard-1"),
            CreatePlacement());
        Assert.True(reissued.Succeeded);
        Assert.Equal(issued.Value.AccountId, reissued.Value!.AccountId);
        Assert.Equal(issued.Value.CharacterId, reissued.Value.CharacterId);
        Assert.Equal(issued.Value.CharacterName, reissued.Value.CharacterName);
    }

    // A session comparison answers only its bot sessions, each on its own: the bot session with its
    // token is renewed, one with another token is refused, and an id that is no bot session is
    // left to the database.
    [Fact]
    public void ASessionComparisonAnswersEveryBotSessionOnItsOwnAndLeavesTheOthers()
    {
        var timeProvider = new TestTimeProvider(DateTimeOffset.UtcNow);
        var authority = new DevelopmentSimulationBotAuthority(CreateOptions(), timeProvider);
        var renewed = JoinBot(authority, 1);
        var refused = JoinBot(authority, 2);
        var unknown = Guid.NewGuid();

        var comparison = authority.CompareSessions(
            "worker-1",
            "runtime-1",
            [
                new SimulationSessionComparisonEntry(unknown, "not-a-bot-token"),
                new SimulationSessionComparisonEntry(renewed.SimulationSessionId, renewed.SimulationSessionToken),
                new SimulationSessionComparisonEntry(refused.SimulationSessionId, "another-token")
            ]);

        Assert.Equal(2, comparison.Count);
        Assert.False(comparison.ContainsKey(unknown));
        Assert.Null(comparison[renewed.SimulationSessionId]);
        Assert.Equal("invalid_simulation_session", comparison[refused.SimulationSessionId]!.Code);

        var otherRuntime = authority.CompareSessions(
            "worker-1",
            "runtime-2",
            [new SimulationSessionComparisonEntry(renewed.SimulationSessionId, renewed.SimulationSessionToken)]);
        Assert.Equal("invalid_simulation_session", otherRuntime[renewed.SimulationSessionId]!.Code);
    }

    // As a player's ticket: only the proof that the ticket's key makes consumes it, and the
    // consume hands the worker that key.
    [Fact]
    public void AProofOfAnotherKeyLeavesTheBotTicketAndTheRightOneHandsOverItsKey()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var issued = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, "local-shard-1"),
            CreatePlacement());

        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                JoinTicketProofs.JoinRequest(
                    issued.Value!.JoinTicketId,
                    Mmorpg.GameProtocol.RealtimeTransportKeys.CreateTransportKey(),
                    "local-shard-1"),
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var forged));
        Assert.Equal("invalid_join_ticket", forged.Error!.Code);
        Assert.Equal(1, authority.CaptureSnapshot().PendingTickets);

        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(issued.Value, "worker-1", "runtime-1", "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded);
        Assert.Equal(issued.Value.TransportKey, consumed.Value!.TransportKey);
    }

    [Fact]
    public void WrongWorkerDoesNotConsumeTicket()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var issued = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(
                Guid.NewGuid(),
                1,
                "local-shard-1"),
            CreatePlacement());

        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                issued.Value!,
                "other-worker",
                "runtime-1",
                "local-shard-1"),
            out var wrongWorker));
        Assert.Equal("wrong_simulation_assignment", wrongWorker.Error!.Code);

        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                issued.Value!,
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded);
    }

    [Fact]
    public void ANewTicketSupersedesTheUnconsumedTicketOfTheSameBot()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var request = new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, "local-shard-1");
        var abandoned = authority.IssueTicket(request, CreatePlacement());

        var reissued = authority.IssueTicket(request, CreatePlacement());

        Assert.True(abandoned.Succeeded && reissued.Succeeded, reissued.Error?.Message);
        Assert.Equal(abandoned.Value!.CharacterId, reissued.Value!.CharacterId);
        Assert.Equal(1, authority.CaptureSnapshot().PendingTickets);
        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                abandoned.Value,
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var consumedAbandoned));
        Assert.Equal("invalid_join_ticket", consumedAbandoned.Error!.Code);
        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                reissued.Value,
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded);
    }

    [Fact]
    public void ASupersededTicketStopsHoldingAConnection()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var placement = CreatePlacement() with { MaxConnections = 1 };
        var request = new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, "local-shard-1");
        Assert.True(authority.IssueTicket(request, placement).Succeeded);

        var reissued = authority.IssueTicket(request, placement);
        var otherBot = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 2, "local-shard-1"),
            placement);

        Assert.True(reissued.Succeeded, reissued.Error?.Message);
        Assert.Equal("development_bot_worker_capacity_reached", otherBot.Error!.Code);
    }

    [Fact]
    public void ABotWithAnActiveSessionGetsNoSecondTicket()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var request = new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, "local-shard-1");
        var issued = authority.IssueTicket(request, CreatePlacement());
        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                issued.Value!,
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded);

        var second = authority.IssueTicket(request, CreatePlacement());

        Assert.Equal("development_bot_already_active", second.Error!.Code);
        Assert.Equal(0, authority.CaptureSnapshot().PendingTickets);
    }

    [Fact]
    public void ReservationsGroupPendingTicketsAndActiveSessionsPerRuntime()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var first = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 1, "local-shard-1"),
            CreatePlacement());
        var second = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 2, "local-shard-1"),
            CreatePlacement());
        Assert.True(first.Succeeded && second.Succeeded);
        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(
                first.Value!,
                "worker-1",
                "runtime-1",
                "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded);

        var reservation = Assert.Single(authority.CaptureReservations());

        Assert.Equal("worker-1", reservation.WorkerId);
        Assert.Equal("runtime-1", reservation.WorkerRuntimeId);
        Assert.Equal(1, reservation.ActiveSessions);
        Assert.Equal(1, reservation.PendingTickets);
    }

    [Fact]
    public void WorkerConnectionCapacityRejectsAdditionalBotTicket()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var placement = CreatePlacement() with
        {
            MaxConnections = 10,
            ReportedActiveConnections = 10
        };

        var result = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(
                Guid.NewGuid(),
                1,
                "local-shard-1"),
            placement);

        Assert.False(result.Succeeded);
        Assert.Equal("development_bot_worker_capacity_reached", result.Error!.Code);
    }

    [Fact]
    public void MoreThanTwoHundredDistinctBotIdentitiesCanReceiveTickets()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var placement = CreatePlacement() with { MaxConnections = 1_000 };

        for (var index = 1; index <= 500; index++)
        {
            var issued = authority.IssueTicket(
                new DevelopmentSimulationBotTicketRequest(
                    Guid.NewGuid(),
                    index,
                    "local-shard-1"),
                placement);

            Assert.True(issued.Succeeded, issued.Error?.Message);
        }

        var snapshot = authority.CaptureSnapshot();
        Assert.Equal(500, snapshot.Identities);
        Assert.Equal(500, snapshot.PendingTickets);
    }

    [Fact]
    public void ActiveInMemorySessionsCountBeforeNextWorkerHeartbeat()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var placement = CreatePlacement() with { MaxConnections = 4 };

        for (var index = 1; index <= 4; index++)
        {
            var issued = authority.IssueTicket(
                new DevelopmentSimulationBotTicketRequest(
                    Guid.NewGuid(),
                    index,
                    "local-shard-1"),
                placement);
            Assert.True(issued.Succeeded);
            Assert.True(authority.TryConsumeTicket(
                JoinTicketProofs.Consume(
                    issued.Value!,
                    "worker-1",
                    "runtime-1",
                    "local-shard-1"),
                out var consumed));
            Assert.True(consumed.Succeeded);
        }

        var rejected = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(
                Guid.NewGuid(),
                5,
                "local-shard-1"),
            placement);

        Assert.False(rejected.Succeeded);
        Assert.Equal("development_bot_worker_capacity_reached", rejected.Error!.Code);
    }

    [Fact]
    public void BotsLeaveTheReservedConnectionsForRealPlayers()
    {
        var authority = new DevelopmentSimulationBotAuthority(
            CreateOptions(reservedPlayerConnections: 2),
            new TestTimeProvider(DateTimeOffset.UtcNow));
        var placement = CreatePlacement() with { MaxConnections = 4 };

        for (var index = 1; index <= 2; index++)
        {
            Assert.True(authority.IssueTicket(
                new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), index, "local-shard-1"),
                placement).Succeeded);
        }

        var rejected = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), 3, "local-shard-1"),
            placement);

        Assert.False(rejected.Succeeded);
        Assert.Equal("development_bot_worker_capacity_reached", rejected.Error!.Code);
    }

    private static ConsumedSimulationJoinTicketResponse JoinBot(DevelopmentSimulationBotAuthority authority, int botIndex)
    {
        var issued = authority.IssueTicket(
            new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), botIndex, "local-shard-1"),
            CreatePlacement());
        Assert.True(issued.Succeeded, issued.Error?.Message);
        Assert.True(authority.TryConsumeTicket(
            JoinTicketProofs.Consume(issued.Value!, "worker-1", "runtime-1", "local-shard-1"),
            out var consumed));
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }

    private static DevelopmentSimulationBotOptions CreateOptions(int reservedPlayerConnections = 0)
    {
        return new DevelopmentSimulationBotOptions(
            true,
            new string('s', 32),
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(30),
            "Active Bot",
            reservedPlayerConnections);
    }

    private static DevelopmentSimulationBotPlacement CreatePlacement()
    {
        return new DevelopmentSimulationBotPlacement(
            "local-shard-1",
            "development-world-1",
            "worker-1",
            "runtime-1",
            "127.0.0.1",
            27015,
            100,
            0,
            0,
            0,
            1,
            "simulation-revision",
            "collision-revision");
    }

    private static IConfiguration CreateConfiguration(
        IEnumerable<KeyValuePair<string, string?>> values)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }

    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset current = utcNow;

        public override DateTimeOffset GetUtcNow()
        {
            return current;
        }

        public void Advance(TimeSpan duration)
        {
            current = current.Add(duration);
        }
    }
}
