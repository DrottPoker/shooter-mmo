using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Placement.Tests;

// All sessions of a worker runtime live on one lease, which its registry heartbeat renews. A lease
// that ran out is followed by one of the next epoch, and whoever finds it expired, a join or the
// late worker itself, releases the sessions, so they never come alive again.
public sealed class SimulationSessionLeaseIntegrationTests
{
    private const string WorkerId = JoinedPlayers.WorkerId;
    private const string RuntimeId = JoinedPlayers.RuntimeId;

    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MustStillWaitAfter = TimeSpan.FromSeconds(1.5);

    // The cost of keeping sessions alive must not grow with the number of players, so the
    // heartbeat writes the worker's row and no session.
    [PostgresIntegrationFact]
    public async Task OneHeartbeatRenewsEverySessionAndWritesNoneOfThem()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new List<ConsumedSimulationJoinTicketResponse>();
        for (var index = 0; index < 5; index++)
        {
            sessions.Add(await JoinedPlayers.JoinAsync(context, $"leased{index}"));
        }

        await context.ExecuteAsync(
            "update simulation_workers set session_lease_expires_at = now() + interval '5 seconds';");
        var rowsBefore = await SessionRowVersionsAsync(context);
        var recorder = new SqlTraceRecorder();
        using var loggerFactory = SqlTraceRecorder.CreateLoggerFactory(recorder);
        await using var tracedDataSource = new NpgsqlDataSourceBuilder(context.ConnectionString)
            .UseLoggerFactory(loggerFactory)
            .Build();
        var changes = new SimulationSessionChangeFeed(
            tracedDataSource,
            context.Services.GetRequiredService<SimulationAccounts>());
        var registry = ActivatorUtilities.CreateInstance<SimulationWorkerRegistryService>(
            context.Services,
            tracedDataSource,
            changes);
        await using (await tracedDataSource.OpenConnectionAsync())
        {
            // The first connection loads the database types; the trace holds only the heartbeat.
        }

        recorder.Start();
        var heartbeat = await registry.HeartbeatAsync(
            WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        var trace = recorder.Stop();

        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        Assert.Equal(60, heartbeat.Value!.SessionLeaseSeconds);
        Assert.All(sessions, session => Assert.Equal(heartbeat.Value.SessionLeaseEpoch, session.SessionLeaseEpoch));
        Assert.InRange(await LeaseSecondsAsync(context), 55, 60);
        Assert.Equal(rowsBefore, await SessionRowVersionsAsync(context));
        foreach (var session in sessions)
        {
            Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        }

        string[] expected =
        [
            "c1 begin",
            "for key share of shard",
            "update simulation_workers set node_id",
            "for share of assignment",
            "c1 commit",
            "delete from simulation_session_notes",
            "from simulation_session_notes note"
        ];
        Assert.True(
            trace.Count(line => line.Contains("sql", StringComparison.Ordinal) || line.StartsWith("  >", StringComparison.Ordinal)) < 8
                && expected.All(part => trace.Any(line => line.Contains(part, StringComparison.Ordinal))),
            string.Join(Environment.NewLine, trace));
    }

    // The worker was cut off for longer than its lease and nobody joined meanwhile, so it is the
    // first to find the lease expired. Its players can join again at once.
    [PostgresIntegrationFact]
    public async Task AWorkerThatReturnsAfterItsLeaseTakesTheNextEpochAndItsOldSessionsNeverComeAlive()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "late");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExpireSessionLeasesAsync();
        Assert.Equal("expired", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));

        var returned = await context.HeartbeatWorkerAsync();

        Assert.Equal(session.SessionLeaseEpoch + 1, returned.SessionLeaseEpoch);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        Assert.Equal(
            "invalid_simulation_session",
            (await context.CompareSessionAsync(session))!.Error!.Code);
        Assert.Equal(returned.SessionLeaseEpoch, (await context.HeartbeatWorkerAsync()).SessionLeaseEpoch);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));

        var next = await JoinedPlayers.JoinAsync(context, player);
        Assert.False(next.IsReconnect);
        Assert.NotEqual(session.SimulationSessionId, next.SimulationSessionId);
        Assert.Equal(returned.SessionLeaseEpoch, next.SessionLeaseEpoch);
    }

    // The player comes back before the worker does. The join releases the session, and while the
    // worker holds no lease nobody could keep a new one alive, so the join is refused. When the
    // worker returns, the released session stays released.
    [PostgresIntegrationFact]
    public async Task AJoinThatFindsTheLeaseExpiredReleasesTheSessionAndEntersOnlyOnANewLease()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "early");
        var other = await JoinedPlayers.JoinAsync(context, "other");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExpireSessionLeasesAsync();

        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Assert.False(ticket.IsReconnect);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        Assert.Equal("expired", await JoinedPlayers.StateAsync(context, other.SimulationSessionId));
        var refused = await JoinedPlayers.ConsumeAsync(context, ticket);
        Assert.Equal(StatusCodes.Status409Conflict, refused.StatusCode);
        Assert.Equal("simulation_worker_lease_expired", refused.Error!.Code);

        // The refusal left the ticket, which enters once the worker has a lease again.
        await context.HeartbeatWorkerAsync();
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, other.SimulationSessionId));
        var entered = await JoinedPlayers.ConsumeAsync(context, ticket);
        Assert.True(entered.Succeeded, entered.Error?.Message);
        Assert.NotEqual(session.SimulationSessionId, entered.Value!.SimulationSessionId);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, entered.Value.SimulationSessionId));
    }

    // The worker's renewal arrived in time but has not committed when a join finds the lease of
    // the last commit expired. The join waits for it and finds the session alive.
    [PostgresIntegrationFact]
    public async Task AJoinWaitsForARenewalUnderWayAndReleasesNothing()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "renewing");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExpireSessionLeasesAsync();
        Task<JoinShardResponse> ticket;
        await using (var renewal = await HeldRowLock.WorkerAsync(context, WorkerId))
        {
            await renewal.ExecuteAsync(
                $"update simulation_workers set session_lease_expires_at = now() + interval '60 seconds' where id = '{WorkerId}';");
            ticket = JoinedPlayers.TicketAsync(context, player);
            var first = await Task.WhenAny(ticket, Task.Delay(MustStillWaitAfter));
            Assert.NotSame(ticket, first);
            await renewal.CommitAsync();
        }

        Assert.True((await ticket.WaitAsync(MustFinishWithin)).IsReconnect);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    // A player clicks Enter World at the moment when the worker registers again. The join holds the
    // old session and waits for the worker's row, and the registration, which releases that session,
    // waits without the row, so neither fails.
    [PostgresIntegrationFact]
    public async Task ARegistrationThatWaitsForAnOldSessionLetsTheJoinThatHoldsItFinish()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new[]
        {
            await JoinedPlayers.JoinAsync(context, "first"),
            await JoinedPlayers.JoinAsync(context, "second")
        }.OrderBy(session => session.SimulationSessionId).ToArray();
        await context.ExpireSessionLeasesAsync();
        Task<SimulationWorkerHeartbeatResponse> registration;
        await using (var join = await HeldRowLock.SessionAsync(context, sessions[^1].SimulationSessionId))
        {
            registration = context.HeartbeatWorkerAsync();
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsSessionHeldAsync(context, sessions[0].SimulationSessionId));
            Assert.False(registration.IsCompleted);

            await join.ExecuteAsync(
                $"set local lock_timeout = '10s'; select 1 from simulation_workers where id = '{WorkerId}' for no key update;");
            await join.CommitAsync();
        }

        var registered = await registration.WaitAsync(MustFinishWithin);
        Assert.Equal(sessions[0].SessionLeaseEpoch + 1, registered.SessionLeaseEpoch);
        foreach (var session in sessions)
        {
            Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        }
    }

    // The worker process died and another runtime of the same worker registers, which ends the
    // sessions of the dead one.
    [PostgresIntegrationFact]
    public Task ANewRuntimeOfADeadWorkerEndsTheSessionsWhileTheirLeaseStillRuns()
    {
        return EndTheSessionsOfADeadWorkerAsync(leaseRanOut: false);
    }

    [PostgresIntegrationFact]
    public Task ANewRuntimeOfADeadWorkerEndsTheSessionsAfterTheirLease()
    {
        return EndTheSessionsOfADeadWorkerAsync(leaseRanOut: true);
    }

    private static async Task EndTheSessionsOfADeadWorkerAsync(bool leaseRanOut)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "orphan");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExecuteAsync("update simulation_workers set last_heartbeat_at = now() - interval '1 minute';");
        if (leaseRanOut)
        {
            await context.ExpireSessionLeasesAsync();
        }

        var registered = await context.HeartbeatWorkerAsync(runtimeId: "restarted-runtime");

        Assert.Equal(session.SessionLeaseEpoch + 1, registered.SessionLeaseEpoch);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        var next = await JoinedPlayers.JoinAsync(context, player, "restarted-runtime");
        Assert.False(next.IsReconnect);
        Assert.Equal(registered.SessionLeaseEpoch, next.SessionLeaseEpoch);

        // The dead runtime was only cut off. It owns nothing any more, and its session stays ended.
        var late = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(RuntimeId) with { StartedAt = DateTime.UtcNow.AddHours(-1) },
            CancellationToken.None);
        Assert.Equal("worker_runtime_changed", late.Error!.Code);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, next.SimulationSessionId));
    }

    // Another worker takes the Shard over after the takeover timeout, while the lease of the one
    // that went silent still runs.
    [PostgresIntegrationFact]
    public async Task ATakeoverOfTheShardEndsTheLeaseAndTheSessionsOfTheSilentWorker()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "handed");
        await context.ExecuteAsync("update simulation_workers set last_heartbeat_at = now() - interval '1 minute';");

        var takeover = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "local-simulation-worker-2",
            PostgresIntegrationTestContext.CreateHeartbeatRequest("takeover-runtime", udpPort: 27016),
            CancellationToken.None);

        Assert.True(takeover.Succeeded, takeover.Error?.Message);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from simulation_workers where id = '{WorkerId}' and session_lease_expires_at is not null;"));
        var silent = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        Assert.Equal("shard_assignment_conflict", silent.Error!.Code);
    }

    // A worker that shuts down ends its lease with its sessions, and its runtime is over: its last
    // heartbeat, late in another GameService process, does not take the Shard back, not even when
    // the runtime's registration ran out. A new runtime begins another lease at once.
    [PostgresIntegrationFact]
    public async Task ARuntimeThatWentOfflineNeverComesBackAndANewOneBeginsANewLease()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "stopped");

        var offline = await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            WorkerId,
            new SimulationWorkerOfflineRequest(RuntimeId),
            CancellationToken.None);

        Assert.True(offline.Succeeded, offline.Error?.Message);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
        foreach (var silence in new[] { "0 seconds", "1 hour" })
        {
            await context.ExecuteAsync(
                $"update simulation_workers set last_heartbeat_at = last_heartbeat_at - interval '{silence}';");
            var late = await context.SimulationWorkerRegistryService.HeartbeatAsync(
                WorkerId,
                PostgresIntegrationTestContext.CreateHeartbeatRequest(),
                CancellationToken.None);
            Assert.Equal("worker_runtime_changed", late.Error?.Code);
        }

        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            "select count(*) from simulation_assignments where released_at is null;"));

        var replacement = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("replacement-runtime"),
            CancellationToken.None);
        Assert.Equal(session.SessionLeaseEpoch + 1, replacement.Value?.SessionLeaseEpoch);
        Assert.Equal("released", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    // The stop began before the consume and comes to its session after it, with a time that is older
    // than the session. The release must not lie before the session's own beginning.
    [PostgresIntegrationFact]
    public async Task AStopThatBeganBeforeAConsumeReleasesTheSessionThatItCreated()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "stopping");
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task<ServiceResult<SimulationWorkerOfflineResponse>> stop;
        await using (var shard = await HeldRowLock.ShardAsync(context, JoinedPlayers.ShardId))
        {
            stop = context.SimulationWorkerRegistryService.MarkOfflineAsync(
                WorkerId,
                new SimulationWorkerOfflineRequest(JoinedPlayers.RuntimeId),
                CancellationToken.None);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(context));
            var consumed = await JoinedPlayers.ConsumeAsync(context, ticket);
            Assert.True(consumed.Succeeded, consumed.Error?.Message);
            await shard.CommitAsync();
        }

        var stopped = await stop.WaitAsync(MustFinishWithin);

        Assert.True(stopped.Succeeded, stopped.Error?.Message);
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            "select count(*) from character_simulation_sessions where released_at >= created_at;"));
    }

    // A worker that goes offline waits for its sessions in ascending id order, so it never
    // deadlocks with another statement that waits for several of them.
    [PostgresIntegrationFact]
    public async Task GoingOfflineLocksTheSessionsInAscendingIdOrder()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new[]
        {
            await JoinedPlayers.JoinAsync(context, "first"),
            await JoinedPlayers.JoinAsync(context, "second")
        }.OrderBy(session => session.SimulationSessionId).ToArray();
        Task<ServiceResult<SimulationWorkerOfflineResponse>> offline;
        await using (var releaseInFlight = await HeldRowLock.SessionAsync(context, sessions[^1].SimulationSessionId))
        {
            offline = context.SimulationWorkerRegistryService.MarkOfflineAsync(
                WorkerId,
                new SimulationWorkerOfflineRequest(RuntimeId),
                CancellationToken.None);
            var first = await Task.WhenAny(offline, Task.Delay(MustStillWaitAfter));
            Assert.NotSame(offline, first);

            Assert.True(await HeldRowLock.IsSessionHeldAsync(context, sessions[0].SimulationSessionId));
            await releaseInFlight.CommitAsync();
        }

        var result = await offline.WaitAsync(MustFinishWithin);
        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            "select count(*) from character_simulation_sessions where released_at is null;"));
    }

    // Nothing of the lease is held in memory, so a GameService that restarts between two
    // heartbeats goes on where the one before stopped.
    [PostgresIntegrationFact]
    public async Task ARestartedGameServiceGoesOnWithTheSameLeaseAndTheUnconfirmedChanges()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "survivor");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.SessionService.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            Accounts.Contracts.AccountSessionRevocationReason.Logout,
            CancellationToken.None);

        await using var restartedDataSource = NpgsqlDataSource.Create(context.ConnectionString);
        var restarted = ActivatorUtilities.CreateInstance<SimulationWorkerRegistryService>(
            context.Services,
            restartedDataSource,
            new SimulationSessionChangeFeed(
                restartedDataSource,
                context.Services.GetRequiredService<SimulationAccounts>()));
        var heartbeat = await restarted.HeartbeatAsync(
            WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);

        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        Assert.Equal(session.SessionLeaseEpoch, heartbeat.Value!.SessionLeaseEpoch);
        Assert.Equal(session.SimulationSessionId, Assert.Single(heartbeat.Value.SessionChanges).SimulationSessionId);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    private static Task<string?> SessionRowVersionsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarStringAsync(
            "select string_agg(id || ' ' || xmin, ',' order by id) from character_simulation_sessions;");
    }

    private static Task<int> LeaseSecondsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            $"select round(extract(epoch from session_lease_expires_at - now())) from simulation_workers where id = '{WorkerId}';");
    }
}
