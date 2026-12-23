using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// The worker's store of sessions and GameService's database agree again after every message that
// can get lost between them: the answer to a heartbeat, a confirmation, a join, and a release.
// And a worker that is cut off for longer than its lease loses its sessions on both sides.
public sealed class WorkerSessionLeaseFlowIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task AChangeReachesTheWorkerOnceThroughLostAnswersAndConfirmations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        using var worker = new InProcessWorkerSessions(context);
        await worker.HeartbeatAsync(cancellationToken);
        var session = await worker.ConsumeAsync(player.Account, player.Character.Id, cancellationToken);
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, worker.Sessions.Register(session));
        await LogOutAsync(context, player, cancellationToken);

        await worker.LoseHeartbeatAnswerAsync(cancellationToken);
        Assert.False(worker.Sessions.TryGetAccountSessionEnd(session, out _));

        var ended = await worker.HeartbeatAsync(cancellationToken);
        Assert.Equal(GameServiceOutcome.AccountSessionEndedCode, ended[session.SimulationSessionId]);
        Assert.True(worker.Sessions.IsCurrent(session));

        // The heartbeat that confirms the change reaches GameService, but the worker cannot know,
        // so it confirms the change again.
        await worker.LoseHeartbeatAnswerAsync(cancellationToken);
        Assert.Single(worker.Sessions.ListChangeConfirmations(10));
        Assert.Empty(await worker.HeartbeatAsync(cancellationToken));
        Assert.Empty(worker.Sessions.ListChangeConfirmations(10));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from simulation_session_notes;"));
        Assert.Empty(await worker.CompareAsync(cancellationToken));
    }

    // GameService granted the next epoch, so both sides end the sessions of the one before, and the
    // players join again on the new one.
    [PostgresIntegrationFact]
    public async Task AWorkerCutOffForLongerThanItsLeaseLosesItsSessionsOnBothSides()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        using var worker = new InProcessWorkerSessions(context);
        await worker.HeartbeatAsync(cancellationToken);
        var session = await worker.ConsumeAsync(player.Account, player.Character.Id, cancellationToken);
        worker.Sessions.Register(session);
        await context.ExpireSessionLeasesAsync();

        // The heartbeat that got through first had its answer lost: the next one says the same.
        await worker.LoseHeartbeatAnswerAsync(cancellationToken);
        Assert.True(worker.Sessions.IsCurrent(session));
        await worker.HeartbeatAsync(cancellationToken);

        Assert.False(worker.Sessions.IsCurrent(session));
        Assert.Empty(worker.Sessions.ListActiveSessions());
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_simulation_sessions where id = '{session.SimulationSessionId}' and released_at is not null;"));
        Assert.Empty(await worker.CompareAsync(cancellationToken));

        var next = await worker.ConsumeAsync(player.Account, player.Character.Id, cancellationToken);
        Assert.False(next.IsReconnect);
        Assert.Equal(session.LeaseEpoch + 1, next.LeaseEpoch);
        Assert.Equal(ActiveSimulationSessionRegistration.Joined, worker.Sessions.Register(next));
        Assert.Empty(await worker.CompareAsync(cancellationToken));

        await EconomyAudit.AssertCleanAsync(context);
    }

    // The answer to a join is lost, so GameService holds a session that the worker never got. Two
    // of its lists miss it and the character is free, for the account's other character too.
    [PostgresIntegrationFact]
    public async Task ASessionWhoseJoinAnswerWasLostEndsWithTheSecondListThatMissesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        using var worker = new InProcessWorkerSessions(context);
        await worker.HeartbeatAsync(cancellationToken);
        await worker.LoseConsumeAnswerAsync(player.Account, player.Character.Id, cancellationToken);
        Assert.Equal(1, await LiveSessionsAsync(context));

        Assert.Empty(await worker.CompareAsync(cancellationToken));
        Assert.Equal(1, await LiveSessionsAsync(context));
        await context.ExecuteAsync(
            "update character_simulation_sessions set missing_since = missing_since - interval '1 minute';");
        Assert.Empty(await worker.CompareAsync(cancellationToken));

        Assert.Equal(0, await LiveSessionsAsync(context));
    }

    // GameService released the session and the worker never heard of it.
    [PostgresIntegrationFact]
    public async Task ASessionThatOnlyTheWorkerHoldsIsRefusedByTheNextList()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        using var worker = new InProcessWorkerSessions(context);
        await worker.HeartbeatAsync(cancellationToken);
        var session = await worker.ConsumeAsync(player.Account, player.Character.Id, cancellationToken);
        worker.Sessions.Register(session);
        await context.ExecuteAsync("update character_simulation_sessions set released_at = now();");

        var difference = Assert.Single(await worker.CompareAsync(cancellationToken));

        Assert.Equal(session.SimulationSessionId, difference.SimulationSessionId);
        Assert.Equal("invalid_simulation_session", difference.Error!.Code);
    }

    // A change of the account session before the reconnect must not end the connection after it,
    // whatever order the answers of the heartbeat and of the join arrive in.
    [PostgresIntegrationFact]
    public async Task AChangeOfTheEarlierGenerationNeverEndsTheReconnect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        using var worker = new InProcessWorkerSessions(context);
        await worker.HeartbeatAsync(cancellationToken);
        var first = await worker.ConsumeAsync(player.Account, player.Character.Id, cancellationToken);
        worker.Sessions.Register(first);
        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest("integration_player", "TestPass123!"),
            cancellationToken);
        var account = await context.SessionService.AuthenticateTokenAsync(login.Value!.SessionToken, cancellationToken);

        // The reconnect is stored at GameService, and its answer waits while a heartbeat passes it.
        var second = await worker.ConsumeAsync(account!, player.Character.Id, cancellationToken);
        Assert.Empty(await worker.HeartbeatAsync(cancellationToken));
        Assert.Equal(ActiveSimulationSessionRegistration.Reconnected, worker.Sessions.Register(second));
        Assert.Empty(await worker.HeartbeatAsync(cancellationToken));

        Assert.True(worker.Sessions.IsCurrent(second));
        Assert.False(worker.Sessions.TryGetAccountSessionEnd(second, out _));
        Assert.Empty(await worker.CompareAsync(cancellationToken));
    }

    private static Task<int> LiveSessionsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            "select count(*) from character_simulation_sessions where released_at is null;");
    }

    private static async Task LogOutAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player,
        CancellationToken cancellationToken)
    {
        var logout = await context.SessionService.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            cancellationToken);
        Assert.True(logout.Succeeded, logout.Error?.Message);
    }
}
