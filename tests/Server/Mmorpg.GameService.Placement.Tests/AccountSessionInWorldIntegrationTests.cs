using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// A player in the World makes no requests of its own, so the session comparison counts the play as
// activity of the account session: it moves the idle end at most once an hour. It never waits for a
// new login, and names the replacement once the login committed.
public sealed class AccountSessionInWorldIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";

    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    [PostgresIntegrationFact]
    public async Task ChatPolicyFollowsTheAccountFromTheJoinOn()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var id = player.Registration.AccountId;
        Assert.Equal(1, await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", id.ToString(), "60", "free text"]));
        Assert.Equal(1, await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", Guid.NewGuid().ToString(), "60", "spam"]));
        Assert.Equal(0, await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", id.ToString(), "60", "spam"]));
        var session = await JoinAsync(context, player);
        Assert.NotNull(session.AccountCreatedAt);
        Assert.True(session.ChatMutedUntil > session.AccountCreatedAt);
        Assert.Equal("spam", session.ChatMuteReason);
        Assert.Null(await context.CompareSessionAsync(session));

        Assert.Equal(0, await ChatCommandLine.TryRunAsync(context.Services, ["chat-unmute", id.ToString()]));
        var named = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges).Facts;
        var compared = (await context.CompareSessionAsync(session))!.Facts!;
        Assert.Null(named.ChatMutedUntil);
        Assert.Null(named.ChatMuteReason);
        Assert.Null(compared.ChatMutedUntil);
        Assert.Null(compared.ChatMuteReason);
    }

    [PostgresIntegrationFact]
    public async Task TheComparisonMovesTheIdleEndOfAPlayerInTheWorldAtMostOnceAnHour()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player);
        var writes = new WriteCounter(context, player.Account.SessionId);

        // Thirteen days without a request, but in the World: past its idle end.
        await writes.SetAsync("created_at = now() - interval '20 days', expires_at = now() - interval '1 hour'");
        await CompareAsync(context, session);
        await writes.CountAsync();
        Assert.InRange(await IdleShortfallMinutesAsync(context, player.Account.SessionId), -1, 1);
        for (var index = 0; index < 5; index++)
        {
            await CompareAsync(context, session);
            await writes.CountAsync();
        }

        Assert.Equal(1, writes.Count);

        await writes.SetAsync("expires_at = now() + interval '14 days' - interval '59 minutes'");
        await CompareAsync(context, session);
        await writes.CountAsync();
        Assert.Equal(1, writes.Count);

        await writes.SetAsync("expires_at = now() + interval '14 days' - interval '61 minutes'");
        await CompareAsync(context, session);
        await writes.CountAsync();
        await CompareAsync(context, session);
        await writes.CountAsync();
        Assert.Equal(2, writes.Count);
    }

    // The new login holds the account, its account sessions, and the simulation session it marked.
    // The comparison reads what is committed and goes on, and once the login committed it names the
    // replacement, not just an end.
    [PostgresIntegrationFact]
    public async Task AComparisonNeverWaitsForANewLoginAndNamesTheReplacementAfterIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var session = await JoinAsync(context, player);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using (var login = await connection.BeginTransactionAsync())
        {
            await context.SessionService.ReplaceSessionAsync(
                connection,
                login,
                player.Registration.AccountId,
                CancellationToken.None);
            Assert.Null(await context.CompareSessionAsync(session).WaitAsync(MustFinishWithin));
            await login.CommitAsync();
        }

        var difference = await context.CompareSessionAsync(session);

        Assert.Equal(AccountSessionErrorCode.SessionReplaced, difference!.Facts!.AccountSessionEnded);
    }

    private static async Task CompareAsync(
        PostgresIntegrationTestContext context,
        ConsumedSimulationJoinTicketResponse session)
    {
        Assert.Null(await context.CompareSessionAsync(session));
    }

    // How many minutes the stored end lies short of the idle lifetime from now.
    private static async Task<int> IdleShortfallMinutesAsync(PostgresIntegrationTestContext context, Guid accountSessionId)
    {
        return await context.ExecuteScalarIntAsync(
            $"""
            select round(extract(epoch from now() + interval '14 days' - expires_at) / 60)::integer
            from account_sessions
            where id = '{accountSessionId}';
            """);
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(join.Value!, WorkerId, RuntimeId, ShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }

    // Counts the writes of an account session row by its row version, which every update changes.
    private sealed class WriteCounter(PostgresIntegrationTestContext context, Guid accountSessionId)
    {
        private string? version;

        public int Count { get; private set; }

        // Changes the row as a test step, which is not counted.
        public async Task SetAsync(string assignments)
        {
            await context.ExecuteAsync($"update account_sessions set {assignments} where id = '{accountSessionId}';");
            version = await ReadAsync();
        }

        public async Task CountAsync()
        {
            var current = await ReadAsync();
            if (!string.Equals(current, version, StringComparison.Ordinal))
            {
                Count++;
                version = current;
            }
        }

        private Task<string?> ReadAsync()
        {
            return context.ExecuteScalarStringAsync(
                $"select xmin::text from account_sessions where id = '{accountSessionId}';");
        }
    }
}
