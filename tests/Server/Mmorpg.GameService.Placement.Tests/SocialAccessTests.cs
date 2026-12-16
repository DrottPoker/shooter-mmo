using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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
        var options = context.Services.GetRequiredService<PlacementModuleOptions>();
        var player = await context.RegisterPlayerAsync();
        var session = player.Account.SessionId;
        Task<SocialTicket> Issue() => SocialEndpoints.IssueAsync(player.Account.AccountId, session, db, default);
        Task<IResult> Consume(SocialTicket ticket) => SocialEndpoints.Consume(ticket, db, options, default);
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
        Assert.Empty(Value<IEnumerable<SocialAccount>>(await SocialEndpoints.Validate(new([session]), db, options, default)));
        Assert.Equal(400, Status(await SocialEndpoints.Validate(new(new Guid[251]), db, options, default)));
    }

    [PostgresIntegrationFact]
    public async Task FiltersOnlyAdvanceAndWorkerReceivesAnEmptyChangeAfterJoin()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.InitializeDatabaseAsync();
        var player = await context.RegisterPlayerAsync();
        var db = context.DataSource;
        var policy = context.Services.GetRequiredService<PlacementModuleOptions>();
        var blocked = Guid.NewGuid();
        var filter = new BlockFilter(player.Account.AccountId, 1, [blocked]);
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter, db, default)));
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter, db, default)));
        Assert.Equal(404, Status(await SocialEndpoints.Lookup(new("Integration"), db, default)));
        Assert.Equal(player.Account.AccountId, Value<SocialCharacter>(
            await SocialEndpoints.Lookup(new("integration hero"), db, default)).AccountId);

        const string worker = "local-simulation-worker-1";
        const string runtime = "integration-worker-runtime";
        const string shard = "local-shard-1";
        var join = await context.ShardService.CreateJoinTicketAsync(player.Account, shard,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id), default);
        var lease = (await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(join.Value!, worker, runtime, shard), default)).Value!;
        Assert.Equal(blocked, Assert.Single(lease.BlockedAccounts!));
        Assert.Equal(1, lease.BlockRevision);
        var online = Assert.Single(Value<IEnumerable<SocialAccount>>(
            await SocialEndpoints.Validate(new([player.Account.SessionId]), db, policy, default)));
        Assert.Equal(player.Character.Name, online.Character);
        Assert.NotEmpty(online.Shard!);
        Assert.Equal(shard, online.ShardId);

        async Task<SimulationSessionLeaseResponse> Renew()
        {
            var entry = new SimulationSessionHeartbeatEntry(lease.SimulationSessionId, lease.SimulationSessionToken)
            {
                BlockRevision = 1
            };
            var result = await context.SimulationSessionService.HeartbeatAsync(worker, new(runtime, [entry]), default);
            return Assert.Single(result.Value!.Sessions).Lease!;
        }

        Assert.Null((await Renew()).BlockedAccounts);
        Assert.Equal(200, Status(await SocialEndpoints.Project(filter with { Revision = 2, Accounts = [] }, db, default)));
        Assert.Equal(409, Status(await SocialEndpoints.Project(filter, db, default)));
        var updated = await Renew();
        Assert.Equal(2, updated.BlockRevision);
        Assert.Empty(updated.BlockedAccounts!);
    }

    private static int? Status(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    private static T Value<T>(IResult result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
}
