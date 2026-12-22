using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The account lock of the lock order in docs/GAME_SERVICE_MODULES.md. An item operation holds the
// character and the simulation session of its player when its log row refers to the account. With
// the account locked FOR UPDATE that deadlocked with a login, a logout and a join of the player.
public sealed class AccountRowLockIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";
    private const string Username = "integration_player";
    private const string Password = "TestPass123!";

    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    [PostgresIntegrationFact]
    public Task AnItemOperationInFlightNeverWaitsForALogout() => CheckAsync("logout");

    [PostgresIntegrationFact]
    public Task AnItemOperationInFlightNeverWaitsForALogin() => CheckAsync("login");

    [PostgresIntegrationFact]
    public Task AnItemOperationInFlightNeverWaitsForAJoin() => CheckAsync("join");

    private static async Task CheckAsync(string change)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var accountId = player.Registration.AccountId;
        var ticket = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        var session = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(ticket.Value!, WorkerId, RuntimeId, ShardId),
            CancellationToken.None);
        Assert.True(session.Succeeded, session.Error?.Message);

        await using var itemOperation = change == "join"
            ? await HeldRowLock.CharacterAsync(context, player.Character.Id)
            : await HeldRowLock.SessionAsync(context, session.Value!.SimulationSessionId);
        var changing = change switch
        {
            "logout" => LogOutAsync(),
            "login" => LogInAsync(),
            _ => JoinAsync()
        };
        await HeldRowLock.ReachedAsync(() => HeldRowLock.IsAccountHeldAsync(context, accountId));

        // The foreign key lock of the log row.
        await itemOperation.ExecuteAsync(
            $"set local lock_timeout = '10s'; select 1 from accounts where id = '{accountId}' for key share;");
        Assert.False(changing.IsCompleted);
        await itemOperation.CommitAsync();
        await changing.WaitAsync(MustFinishWithin);

        async Task LogOutAsync()
        {
            var result = await context.SessionService.RevokeAsync(
                accountId,
                player.Registration.SessionId,
                AccountSessionRevocationReason.Logout,
                CancellationToken.None);
            Assert.True(result.Succeeded, result.Error?.Message);
        }

        async Task LogInAsync()
        {
            var result = await context.AccountService.LoginAsync(
                new LoginAccountRequest(Username, Password),
                CancellationToken.None);
            Assert.True(result.Succeeded, result.Error?.Message);
        }

        async Task JoinAsync()
        {
            var result = await context.ShardService.CreateJoinTicketAsync(
                player.Account,
                ShardId,
                PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
                CancellationToken.None);
            Assert.True(result.Succeeded, result.Error?.Message);
        }
    }
}
