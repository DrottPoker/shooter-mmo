using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The retention tasks of session history in Placement: join tickets, simulation sessions, and
// SimulationAssignments, each counted from the moment it ended. Rows are made due by moving their
// end back past a one-day window.
public sealed class PlacementRetentionIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    [PostgresIntegrationFact]
    public async Task ALiveSessionAndAPendingTicketAreNeverDueAndAReleasedSessionCountsFromItsRelease()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var waiting = await context.RegisterPlayerAsync("waiting@example.com", "waiting_player", "Waiting Hero");
        var session = await JoinAsync(context, player.Account, player.Character.Id);
        var pending = await TicketAsync(context, waiting.Account, waiting.Character.Id);
        Assert.True(pending.Succeeded, pending.Error?.Message);
        await using var connection = await context.DataSource.OpenConnectionAsync();

        // A zero window makes every ended row due: the consumed ticket of the join goes, while the
        // live session and the pending ticket stay.
        var live = await RetentionPasses.RunAsync(context, Day, TimeSpan.Zero);
        Assert.Equal(1, live.Task("join_tickets").Deleted);
        Assert.Equal(0, live.Task("simulation_sessions").Deleted);
        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from character_simulation_sessions where id = @SessionId;",
                new { SessionId = session.SimulationSessionId }));
        Assert.Equal(
            1,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from simulation_join_tickets where consumed_at is null and account_id = @AccountId;",
                new { waiting.Account.AccountId }));

        var released = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            WorkerId,
            new SimulationSessionReleaseRequest(RuntimeId, session.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(released.Succeeded, released.Error?.Message);
        await connection.ExecuteAsync(
            """
            update character_simulation_sessions
            set created_at = now() - interval '3 days',
                last_heartbeat_at = now() - interval '3 days',
                released_at = now() - interval '2 days'
            where id = @SessionId;
            """,
            new { SessionId = session.SimulationSessionId });

        var ended = await RetentionPasses.RunAsync(context, Day, Day);

        Assert.Equal(1, ended.Task("simulation_sessions").Deleted);
        Assert.InRange(ended.Task("simulation_sessions").Lag!.Value, TimeSpan.FromMinutes(1439), TimeSpan.FromMinutes(1441));
        Assert.Equal(
            0,
            await connection.ExecuteScalarAsync<int>(
                "select count(*) from character_simulation_sessions where id = @SessionId;",
                new { SessionId = session.SimulationSessionId }));
    }

    // The lease end that a session started with passes while its worker renews the lease, so a player
    // who stays in the World for longer than the window keeps the session.
    [PostgresIntegrationFact]
    public async Task ALiveSessionIsNeverDueHoweverLongAgoItStarted()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player.Account, player.Character.Id);
        await context.ExecuteAsync(
            """
            update character_simulation_sessions
            set created_at = now() - interval '3 days',
                last_heartbeat_at = now() - interval '3 days',
                expires_at = now() - interval '2 days';
            delete from simulation_join_tickets;
            """);

        var live = await RetentionPasses.RunAsync(context, Day, Day);

        Assert.Equal(0, live.Task("simulation_sessions").Deleted);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));

        await context.ExpireSessionLeasesAsync();
        var ended = await RetentionPasses.RunAsync(context, Day, Day);
        Assert.Equal(1, ended.Task("simulation_sessions").Deleted);
    }

    // A session that lost its lease unreleased counts from the lease end that it started with. One
    // that a join ticket still names waits for the ticket, whose key would refuse the delete.
    [PostgresIntegrationFact]
    public async Task AnExpiredSessionCountsFromItsFirstLeaseEndAndWaitsForTheTicketThatNamesIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player.Account, player.Character.Id);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await connection.ExecuteAsync(
            """
            update character_simulation_sessions
            set created_at = now() - interval '3 days',
                last_heartbeat_at = now() - interval '3 days',
                expires_at = now() - interval '2 days'
            where id = @SessionId;
            """,
            new { SessionId = session.SimulationSessionId });

        await context.ExpireSessionLeasesAsync();

        // The consumed ticket ended today, so it is not due and holds the session.
        var held = await RetentionPasses.RunAsync(context, Day, Day);
        Assert.Equal(0, held.Task("simulation_sessions").Deleted);

        await connection.ExecuteAsync(
            """
            update simulation_join_tickets
            set created_at = now() - interval '3 days',
                expires_at = now() - interval '3 days' + interval '30 seconds',
                consumed_at = now() - interval '3 days' + interval '1 second'
            where simulation_session_id = @SessionId;
            """,
            new { SessionId = session.SimulationSessionId });
        var due = await RetentionPasses.RunAsync(context, Day, Day);

        Assert.Equal(1, due.Task("join_tickets").Deleted);
        Assert.Equal(1, due.Task("simulation_sessions").Deleted);
    }

    // A play goes on both sides once it is over. One that is open stays however old it is, and so
    // does one whose end the directory has not heard of.
    [PostgresIntegrationFact]
    public async Task APlayGoesOnlyWhenItIsOverAndReported()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await JoinedPlayers.JoinAsync(context, "open");
        await JoinedPlayers.ReleaseAsync(context, await JoinedPlayers.JoinAsync(context, "over"));
        await JoinedPlayers.TicketAsync(context, await JoinedPlayers.RegisterAsync(context, "waiting"));
        var unheard = await JoinedPlayers.JoinAsync(context, "unheard");
        var release = await context.SimulationSessionService.ReleaseAsync(
            unheard.SimulationSessionId,
            WorkerId,
            new SimulationSessionReleaseRequest(RuntimeId, unheard.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(release.Succeeded, release.Error?.Message);

        // The play of the ticket never began, so in the group it is over with its ticket.
        var pass = await RetentionPasses.RunAsync(context, Day, TimeSpan.Zero);

        Assert.Equal(1, pass.Task("account_plays").Deleted);
        Assert.Equal(2, pass.Task("simulation_plays").Deleted);
        Assert.Equal(3, await context.ExecuteScalarIntAsync("select count(*) from account_plays where ended_at is null;"));
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;"));

        await context.ReportPlaysAsync();
        Assert.Equal(1, (await RetentionPasses.RunAsync(context, Day, TimeSpan.Zero)).Task("simulation_plays").Deleted);
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from simulation_plays;"));
    }

    [PostgresIntegrationFact]
    public async Task AReleasedAssignmentGoesAndTheActiveOneStays()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var active = await connection.QuerySingleAsync<string>(
            "select id from simulation_assignments where released_at is null and shard_id = @ShardId;",
            new { ShardId });
        await connection.ExecuteAsync(
            """
            insert into simulation_assignments (id, worker_id, shard_id, assigned_at, released_at)
            values ('assignment-retention-old', @WorkerId, @ShardId, now() - interval '3 days', now() - interval '2 days');
            """,
            new { WorkerId, ShardId });

        var pass = await RetentionPasses.RunAsync(context, Day, TimeSpan.Zero);

        Assert.Equal(1, pass.Task("simulation_assignments").Deleted);
        Assert.Equal(
            new[] { active },
            (await connection.QueryAsync<string>("select id from simulation_assignments;")).ToArray());
    }

    private static Task<ServiceResult<JoinShardResponse>> TicketAsync(
        PostgresIntegrationTestContext context,
        AuthenticatedAccount account,
        Guid characterId)
    {
        return context.PlayService.JoinAsync(
            account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            CancellationToken.None);
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        AuthenticatedAccount account,
        Guid characterId)
    {
        var join = await TicketAsync(context, account, characterId);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(join.Value!, WorkerId, RuntimeId, ShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }
}
