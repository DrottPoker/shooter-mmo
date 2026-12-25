using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

public sealed class SocialAccessTests
{
    [PostgresIntegrationFact]
    public async Task TicketsAreHashedSingleUseAndBoundToAnActiveSession()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.InitializeDatabaseAsync();
        var db = context.DataSource;
        var player = await context.RegisterPlayerAsync();
        var session = player.Account.SessionId;
        Task<SocialTicket> Issue() => SocialEndpoints.IssueAsync(player.Account.AccountId, session, db, default);
        Task<IResult> Consume(SocialTicket ticket) => SocialEndpoints.Consume(ticket, db, default);
        var old = await Issue();
        var fresh = await Issue();
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            "select count(*) from social_tickets where length(ticket_hash) = 64 and expires_at <= now() + interval '30 seconds'"));
        Assert.Equal(401, Status(await Consume(old)));
        var attempts = await Task.WhenAll(Consume(fresh), Consume(fresh));
        var account = Value<SocialAccount>(Assert.Single(attempts, result => Status(result) == 200));
        Assert.Equal(player.Account.AccountId, account.AccountId);
        Assert.Equal(player.Character.Name, Assert.Single(account.Names));
        Assert.Equal(player.Character.Id, Assert.Single(account.CharacterIds));
        Assert.Null(account.Character);
        Assert.Null(account.ShardId);
        Assert.Equal(401, Status(Assert.Single(attempts, result => Status(result) != 200)));

        var expired = await Issue();
        await using (var command = db.CreateCommand("update social_tickets set expires_at = now()"))
        {
            await command.ExecuteNonQueryAsync();
        }
        Assert.Equal(401, Status(await Consume(expired)));
        var revoked = await Issue();
        await using (var command = db.CreateCommand("update account_sessions set revoked_at = now()"))
        {
            await command.ExecuteNonQueryAsync();
        }
        Assert.Equal(401, Status(await Consume(revoked)));
        Assert.Empty(Value<IEnumerable<SocialAccount>>(await SocialEndpoints.Validate(new([session]), db, default)));
        Assert.Equal(400, Status(await SocialEndpoints.Validate(new(new Guid[251]), db, default)));
    }

    [PostgresIntegrationFact]
    public async Task FiltersOnlyAdvanceAndTheWorkerReceivesAnEmptyOneAfterItsJoin()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.InitializeDatabaseAsync();
        var player = await context.RegisterPlayerAsync();
        var db = context.DataSource;
        var blocked = Guid.NewGuid();
        var filter = new BlockFilter(player.Account.AccountId, 1, [blocked]);
        var notes = context.Services.GetRequiredService<AccountNotes>();
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter, notes, db, default)));
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter, notes, db, default)));
        Assert.Equal(404, Status(await SocialEndpoints.Lookup(new("Integration"), db, default)));
        Assert.Equal(player.Account.AccountId, Value<SocialCharacter>(
            await SocialEndpoints.Lookup(new("integration hero"), db, default)).AccountId);

        var joined = await JoinedPlayers.JoinAsync(context, player);
        Assert.Equal(blocked, Assert.Single(joined.BlockedAccounts!));
        Assert.Equal(1, joined.BlockRevision);
        var online = Assert.Single(Value<IEnumerable<SocialAccount>>(
            await SocialEndpoints.Validate(new([player.Account.SessionId]), db, default)));
        Assert.Equal(player.Character.Name, online.Character);
        Assert.NotEmpty(online.Shard!);
        Assert.Equal(JoinedPlayers.ShardId, online.ShardId);
        Assert.Equal(1, online.BlockRevision);

        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Null(await context.CompareSessionAsync(joined));
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter with { Revision = 2, Accounts = [] }, notes, db, default)));
        Assert.Equal(409, Status(await SocialEndpoints.Project(filter, notes, db, default)));
        var named = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges).Facts;
        var compared = (await context.CompareSessionAsync(joined))!.Facts!;
        Assert.Equal((2, 2), (named.BlockRevision, compared.BlockRevision));
        Assert.Empty(named.BlockedAccounts!);
        Assert.Empty(compared.BlockedAccounts!);
    }

    // SocialService asks for the accounts that changed instead of asking about every connection.
    // An answer or a confirmation that is lost only makes GameService name the account again.
    [PostgresIntegrationFact]
    public async Task EveryChangeOfAnAccountIsNamedUntilSocialServiceConfirmsIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "social");
        var account = player.Registration.AccountId;
        async Task<SocialAccountChange> NextAsync()
        {
            var first = Assert.Single((await ChangesAsync(context)).Changes);
            Assert.Equal(first, Assert.Single((await ChangesAsync(context)).Changes));
            Assert.Equal(account, first.AccountId);
            Assert.Empty((await ChangesAsync(context, first)).Changes);
            return first;
        }

        await ChangesAsync(context, (await ChangesAsync(context)).Changes);
        var joined = await JoinedPlayers.JoinAsync(context, player);
        var join = await NextAsync();
        Assert.Equal(0, await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", account.ToString(), "60", "spam"]));
        var mute = await NextAsync();
        Assert.True(mute.Revision > join.Revision);
        await JoinedPlayers.ReleaseAsync(context, joined);
        await NextAsync();
        var login = await context.AccountService.LoginAsync(new("social_player", "TestPass123!"), default);
        Assert.True(login.Succeeded, login.Error?.Message);
        await NextAsync();
        var logout = await context.SessionService.RevokeAsync(
            account, login.Value!.SessionId, AccountSessionRevocationReason.Logout, default);
        Assert.True(logout.Succeeded, logout.Error?.Message);
        await NextAsync();

        // A change after the answer survives the confirmation of the one before.
        await JoinedPlayers.RegisterAsync(context, "bystander");
        await context.ExecuteAsync($"insert into social_account_changes (account_id) values ('{account}');");
        var early = Assert.Single((await ChangesAsync(context)).Changes, change => change.AccountId == account);
        await context.ExecuteAsync($"update social_account_changes set revision = default where account_id = '{account}';");
        var late = Assert.Single((await ChangesAsync(context, early)).Changes, change => change.AccountId == account);
        Assert.True(late.Revision > early.Revision);
    }

    // A dead worker, one that shut down, and one that came back too late each take their players
    // out of the World at once, and SocialService hears of every one of them.
    [PostgresIntegrationFact]
    public async Task TheEndOfAWorkerNamesTheAccountsOfItsSessions()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var players = new[]
        {
            await JoinedPlayers.RegisterAsync(context, "one"),
            await JoinedPlayers.RegisterAsync(context, "two")
        };
        Guid[] accounts = [.. players.Select(player => player.Registration.AccountId).Order()];
        var runtime = JoinedPlayers.RuntimeId;
        async Task AssertNamedAsync(Func<Task> endAsync)
        {
            foreach (var player in players)
            {
                await JoinedPlayers.JoinAsync(context, player, runtime);
            }

            await ChangesAsync(context, (await ChangesAsync(context)).Changes);
            await endAsync();
            await context.ReportPlaysAsync();
            var changes = (await ChangesAsync(context)).Changes;
            Assert.Equal(accounts, changes.Select(change => change.AccountId).Order());
            Assert.All(
                Value<IEnumerable<SocialAccount>>(await SocialEndpoints.Validate(
                    new([.. players.Select(player => player.Account.SessionId)]),
                    context.DataSource,
                    default)),
                online => Assert.Null(online.Character));
        }

        await AssertNamedAsync(async () =>
        {
            await context.ExpireSessionLeasesAsync();
            await context.HeartbeatWorkerAsync();
        });
        await AssertNamedAsync(async () =>
        {
            await context.ExecuteAsync("update simulation_workers set last_heartbeat_at = now() - interval '1 minute';");
            runtime = "restarted-runtime";
            await context.HeartbeatWorkerAsync(runtimeId: runtime);
        });
        await AssertNamedAsync(async () => Assert.True((await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            JoinedPlayers.WorkerId, new(runtime), default)).Succeeded));
    }

    // A worker that does not answer keeps its sessions for the length of the lease. Meanwhile its
    // Shard is not among the online ones, so its characters are not shown in the World.
    [PostgresIntegrationFact]
    public async Task OnlyTheShardsOfWorkersThatAnswerAreOnline()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.AddShardAsync("local-shard-2");
        await context.ReportShardsAsync();
        Assert.Equal([JoinedPlayers.ShardId, "local-shard-2"], (await ChangesAsync(context)).OnlineShards);

        await context.ExecuteAsync(
            $"update simulation_workers set last_heartbeat_at = now() - interval '1 minute' where id = '{JoinedPlayers.WorkerId}';");
        await context.ReportShardsAsync();
        Assert.Equal(["local-shard-2"], (await ChangesAsync(context)).OnlineShards);

        await context.HeartbeatWorkerAsync();
        await context.ReportShardsAsync();
        Assert.Equal([JoinedPlayers.ShardId, "local-shard-2"], (await ChangesAsync(context)).OnlineShards);
    }

    // SocialService waits four seconds for its exchange and closes every connection after enough
    // failed ones, so it must not depend on any single group.
    [PostgresIntegrationFact]
    public async Task AGroupThatHangsDoesNotDelayTheExchange()
    {
        await using var game = await SplitGameService.CreateAsync();
        game.First.FromDirectory.Fault = LineFault.Hangs;
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(4));

        var changes = Value<SocialChanges>(await SocialEndpoints.Changes(
            new([]),
            game.Directory.DataSource,
            game.Directory.Services.GetRequiredService<ShardGroupReports>(),
            patience.Token));

        Assert.Contains(game.Second.ShardId, changes.OnlineShards);
        Assert.Empty(game.First.FromDirectory.CallsOf(nameof(IGroupShards.ReadOnlineIdsAsync)));
    }

    [PostgresIntegrationFact]
    public async Task AMalformedConfirmationOfChangesIsRefused()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var reports = context.Services.GetRequiredService<ShardGroupReports>();
        var tooMany = Enumerable.Repeat(new SocialAccountChange(Guid.NewGuid(), 1), SocialChanges.MaximumChanges + 1).ToArray();

        foreach (var confirmed in new SocialAccountChange[]?[] { null, tooMany, [null!] })
        {
            Assert.Equal(400, Status(await SocialEndpoints.Changes(new(confirmed!), context.DataSource, reports, default)));
        }
    }

    private static async Task<SocialChanges> ChangesAsync(
        PostgresIntegrationTestContext context,
        params SocialAccountChange[] confirmed)
    {
        return Value<SocialChanges>(await SocialEndpoints.Changes(
            new(confirmed),
            context.DataSource,
            context.Services.GetRequiredService<ShardGroupReports>(),
            default));
    }

    private static int? Status(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    private static T Value<T>(IResult result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
}
