using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The login of a request that a client sends straight to its Shard Group, which only the directory
// knows, as docs/GAME_SERVICE_MODULES.md describes under The Login Of A Request To A Group.
public sealed class GroupLoginIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task AReadUsesAnAnswerForTenSecondsAndAChangeAlwaysAsks()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, token) = await RegisterAsync(game, "reads");
        var clock = new SkippingClock();
        using var recent = new RecentLogins(clock);
        var logins = LoginsOf(game.First, recent);
        var known = new ActiveLogin(account.AccountId, account.SessionId);

        Assert.Equal(known, (await logins.CheckAsync(token, isRead: true, CancellationToken.None)).Login);
        clock.Skip(TimeSpan.FromSeconds(9));
        Assert.Equal(known, (await logins.CheckAsync(token, isRead: true, CancellationToken.None)).Login);
        Assert.Equal(1, Asked(game.First));

        clock.Skip(TimeSpan.FromSeconds(1));
        Assert.Equal(known, (await logins.CheckAsync(token, isRead: true, CancellationToken.None)).Login);
        Assert.Equal(2, Asked(game.First));

        Assert.Equal(known, (await logins.CheckAsync(token, isRead: false, CancellationToken.None)).Login);
        Assert.Equal(known, (await logins.CheckAsync(token, isRead: false, CancellationToken.None)).Login);
        Assert.Equal(4, Asked(game.First));
    }

    // The answer of a change replaces what a read would still have used.
    [PostgresIntegrationFact]
    public async Task ALoginThatWasReplacedIsRefusedWithItsReason()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, token) = await RegisterAsync(game, "replaced");
        using var recent = new RecentLogins(TimeProvider.System);
        var logins = LoginsOf(game.First, recent);
        Assert.NotNull((await logins.CheckAsync(token, isRead: true, CancellationToken.None)).Login);

        await game.LogInAsync("replaced");

        foreach (var isRead in new[] { false, true })
        {
            var answer = await logins.CheckAsync(token, isRead, CancellationToken.None);
            Assert.Null(answer.Login);
            Assert.Equal(AccountSessionErrorCode.SessionReplaced, answer.ErrorCode);
        }

        Assert.Null((await logins.CheckAsync("no-such-token", isRead: true, CancellationToken.None)).Login);
    }

    // The inventory and the quests of a player in the World are read while the directory is gone. A
    // change is not made on an old answer, and nobody is told that the login is over.
    [PostgresIntegrationFact]
    public async Task APlayerInTheWorldReadsWithoutTheDirectory()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, token) = await RegisterAsync(game, "inworld");
        var character = await game.CreateCharacterAsync(account, game.First, "Inworld");
        var session = await game.EnterAsync(account, game.First, character);
        game.First.ToDirectory.Fault = LineFault.LosesTheRequest;

        Assert.Equal(
            new ActiveLogin(account.AccountId, account.SessionId),
            (await CheckAsync(game.First, token, isRead: true)).Login);
        await AssertUnansweredAsync(game.First, token, isRead: false);
        await AssertUnansweredAsync(game.First, "somebody-else", isRead: true);

        await game.First.ReleaseAsync(session);
        await AssertUnansweredAsync(game.First, token, isRead: true);
    }

    // The group stops answering for a login that it heard the end of, and for one that another login
    // of the account takes the place of in the World.
    [PostgresIntegrationFact]
    public async Task ALoginThatNoLongerPlaysIsNotAnsweredByTheGroup()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (first, firstToken) = await RegisterAsync(game, "newer");
        var character = await game.CreateCharacterAsync(first, game.First, "Newer");
        await game.EnterAsync(first, game.First, character);
        var (second, secondToken) = await LogInAsync(game, "newer");
        await game.First.Context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
        var ticket = await game.JoinAsync(second, game.First, character);
        game.First.ToDirectory.Fault = LineFault.LosesTheRequest;

        // The new login has a ticket, and the character is still played by the old one.
        await AssertUnansweredAsync(game.First, firstToken, isRead: true);
        await AssertUnansweredAsync(game.First, secondToken, isRead: true);

        Assert.True((await game.First.ConsumeAsync(ticket.Value!)).Succeeded);
        await AssertUnansweredAsync(game.First, firstToken, isRead: true);
        Assert.Equal(
            new ActiveLogin(second.AccountId, second.SessionId),
            (await CheckAsync(game.First, secondToken, isRead: true)).Login);
    }

    private static int Asked(SplitShardGroup group)
    {
        return group.ToDirectory.CallsOf(nameof(IAccountLogins.CheckAsync)).Count;
    }

    // Asks as a process that has not answered for the login before.
    private static async Task<LoginAnswer> CheckAsync(SplitShardGroup group, string token, bool isRead)
    {
        using var recent = new RecentLogins(TimeProvider.System);
        return await LoginsOf(group, recent).CheckAsync(token, isRead, CancellationToken.None);
    }

    private static async Task AssertUnansweredAsync(SplitShardGroup group, string token, bool isRead)
    {
        var unavailable = await Assert.ThrowsAsync<ServiceUnavailableException>(() => CheckAsync(group, token, isRead));
        Assert.Equal("directory_unavailable", unavailable.Code);
    }

    private static GroupLogins LoginsOf(SplitShardGroup group, RecentLogins recent)
    {
        return ActivatorUtilities.CreateInstance<GroupLogins>(group.Context.Services, recent);
    }

    private static async Task<(AuthenticatedAccount Account, string Token)> RegisterAsync(SplitGameService game, string name)
    {
        await game.RegisterAsync(name);
        return await LogInAsync(game, name);
    }

    private static async Task<(AuthenticatedAccount Account, string Token)> LogInAsync(SplitGameService game, string name)
    {
        var login = await game.Directory.AccountService.LoginAsync(
            new LoginAccountRequest($"{name}@example.com", "TestPass123!"), CancellationToken.None);
        var token = login.Value!.SessionToken;
        return ((await game.Directory.SessionService.AuthenticateTokenAsync(token, CancellationToken.None))!, token);
    }
}
