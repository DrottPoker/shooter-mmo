using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The answer to a registry heartbeat names the sessions whose facts changed, with the current
// facts, and goes on naming them until the worker confirms that change. So a lost answer, a lost
// confirmation, and a restart on either side delay a change and never lose it.
public sealed class SimulationSessionChangeFeedIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    [PostgresIntegrationFact]
    public async Task AChangeIsNamedUntilItIsConfirmed()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "leaving");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await JoinedPlayers.JoinAsync(context, "staying");
        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);

        await LogOutAsync(context, player);
        var first = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        // The first answer was lost.
        var repeated = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);

        Assert.Equal(session.SimulationSessionId, first.SimulationSessionId);
        Assert.Equal(session.SessionGeneration, first.SessionGeneration);
        Assert.Equal(SimulationAccountSessionEndCodes.Ended, first.Facts.AccountSessionEnded);
        Assert.Equal((first.Revision, first.Facts), (repeated.Revision, repeated.Facts));

        Assert.Empty((await context.HeartbeatWorkerAsync([first])).SessionChanges);
        // The confirmation was lost with its heartbeat, or its answer was: it comes again.
        Assert.Empty((await context.HeartbeatWorkerAsync([first])).SessionChanges);
        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal("live", await JoinedPlayers.StateAsync(context, session.SimulationSessionId));
    }

    // A confirmation says that the worker applied that revision, so it never hides a change that
    // came after the answer it confirms.
    [PostgresIntegrationFact]
    public async Task TheConfirmationOfAnEarlierChangeLeavesALaterOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "changing");
        await JoinedPlayers.JoinAsync(context, player);
        Assert.Equal(0, await ChatAsync(context, "chat-mute", player.Registration.AccountId.ToString(), "60", "spam"));
        var muted = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.NotNull(muted.Facts.ChatMutedUntil);

        Assert.Equal(0, await ChatAsync(context, "chat-unmute", player.Registration.AccountId.ToString()));
        var lifted = Assert.Single((await context.HeartbeatWorkerAsync([muted])).SessionChanges);

        Assert.True(lifted.Revision > muted.Revision);
        Assert.Null(lifted.Facts.ChatMutedUntil);
        Assert.Null(lifted.Facts.ChatMuteReason);
        Assert.Empty((await context.HeartbeatWorkerAsync([lifted])).SessionChanges);
    }

    // Every producer of a fact names the session: a new login, a chat mute, and a block filter.
    [PostgresIntegrationFact]
    public async Task EveryChangeOfAFactIsNamedWithAllTheCurrentFacts()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "watched");
        await JoinedPlayers.JoinAsync(context, player);
        var account = player.Registration.AccountId;
        var blocked = Guid.NewGuid();

        await BlockAsync(context, account, blocked);
        var filtered = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(1, filtered.Facts.BlockRevision);
        Assert.Equal([blocked], filtered.Facts.BlockedAccounts!);
        Assert.Empty((await context.HeartbeatWorkerAsync([filtered])).SessionChanges);

        // The same filter again changes nothing.
        await BlockAsync(context, account, blocked);
        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);

        Assert.Equal(0, await ChatAsync(context, "chat-mute", account.ToString(), "60", "spam"));
        var muted = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal("spam", muted.Facts.ChatMuteReason);
        Assert.Equal(1, muted.Facts.BlockRevision);
        Assert.Null(muted.Facts.AccountSessionEnded);
        Assert.Empty((await context.HeartbeatWorkerAsync([muted])).SessionChanges);

        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest("watched_player", "TestPass123!"),
            CancellationToken.None);
        Assert.True(login.Succeeded, login.Error?.Message);
        var replaced = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, replaced.Facts.AccountSessionEnded);
        Assert.Equal("spam", replaced.Facts.ChatMuteReason);
        Assert.Equal([blocked], replaced.Facts.BlockedAccounts!);
    }

    // A join that is on its way has read the block filter and not committed its session, so the
    // block that comes now waits for it and then names the session.
    [PostgresIntegrationFact]
    public async Task ABlockWhileItsAccountIsJoiningReachesTheNewSession()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "blocking");
        var account = player.Registration.AccountId;
        var blocked = Guid.NewGuid();
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> join;
        Task block;
        await using (var worker = await HeldRowLock.WorkerAsync(context, JoinedPlayers.WorkerId))
        {
            // The foreign key of the new session waits for this.
            await worker.ExecuteAsync($"select 1 from simulation_workers where id = '{JoinedPlayers.WorkerId}' for update;");
            join = JoinedPlayers.ConsumeAsync(context, ticket);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsSimulationAccountHeldAsync(context, account));
            block = BlockAsync(context, account, blocked);
            await Task.WhenAny(join, block, Task.Delay(TimeSpan.FromSeconds(1)));
            await worker.CommitAsync();
        }

        await block.WaitAsync(TimeSpan.FromSeconds(20));
        var joined = await join.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(joined.Succeeded, joined.Error?.Message);
        Assert.Equal(0, joined.Value!.BlockRevision);

        var named = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(joined.Value.SimulationSessionId, named.SimulationSessionId);
        Assert.Equal([blocked], named.Facts.BlockedAccounts!);
    }

    // The reconnect belongs to the new account session, so the change of the one before must not
    // end it: the facts are read when the answer is made, and they name the generation.
    [PostgresIntegrationFact]
    public async Task AReconnectBeforeTheHeartbeatIsNamedWithItsOwnGenerationAndNoEnd()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "again");
        var first = await JoinedPlayers.JoinAsync(context, player);
        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest("again_player", "TestPass123!"),
            CancellationToken.None);
        var account = await context.SessionService.AuthenticateTokenAsync(login.Value!.SessionToken, CancellationToken.None);
        var second = await JoinedPlayers.JoinAsync(context, player with { Account = account! });
        Assert.True(second.IsReconnect);

        var change = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);

        Assert.Equal(first.SimulationSessionId, change.SimulationSessionId);
        Assert.Equal(second.SessionGeneration, change.SessionGeneration);
        Assert.Null(change.Facts.AccountSessionEnded);
    }

    // The worker of a released session has nothing left to do about it.
    [PostgresIntegrationFact]
    public async Task TheChangeOfAReleasedSessionIsForgotten()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "gone");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await LogOutAsync(context, player);
        Assert.Equal(1, await NotesAsync(context));
        await JoinedPlayers.ReleaseAsync(context, session);

        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(0, await NotesAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task AWorkerHearsOnlyOfItsOwnSessions()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.AddShardAsync("local-shard-2");
        var player = await JoinedPlayers.RegisterAsync(context, "elsewhere");
        await JoinedPlayers.JoinAsync(context, player);
        await LogOutAsync(context, player);

        var other = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "worker-local-shard-2",
            PostgresIntegrationTestContext.CreateHeartbeatRequest(
                "runtime-local-shard-2",
                udpPort: 27016,
                workerShardId: "local-shard-2"),
            CancellationToken.None);

        Assert.True(other.Succeeded, other.Error?.Message);
        Assert.Empty(other.Value!.SessionChanges);
        Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
    }

    // The group stores that a login ended and has not committed, so it holds the session and its
    // note. The heartbeat, on which the lease of every session depends, passes it by, and the next
    // one brings the change.
    [PostgresIntegrationFact]
    public async Task AHeartbeatNeverWaitsForAChangeThatIsUnderWay()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "underway");
        var session = await JoinedPlayers.JoinAsync(context, player);
        Assert.Equal(0, await ChatAsync(context, "chat-mute", player.Registration.AccountId.ToString(), "60", "spam"));
        var muted = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        var facts = Assert.Single(await context.Services.GetRequiredService<IAccountDirectory>()
            .ReadFactsAsync(ShardGroups.First, [player.Registration.AccountId], CancellationToken.None));
        Task change;
        await using (var note = await HeldRowLock.SessionNoteAsync(context, session.SimulationSessionId))
        {
            change = context.Services.GetRequiredService<IGroupNotes>().StoreAsync(
                [new AccountNote(
                    Guid.NewGuid(),
                    facts,
                    new EndedLogin(player.Registration.SessionId, AccountSessionRevocationReason.SessionReplaced))],
                CancellationToken.None);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(context));
            Assert.True(await HeldRowLock.IsSessionHeldAsync(context, session.SimulationSessionId));

            var meanwhile = Assert.Single(
                (await context.HeartbeatWorkerAsync([muted]).WaitAsync(MustFinishWithin)).SessionChanges);
            Assert.Null(meanwhile.Facts.AccountSessionEnded);
            await note.CommitAsync();
        }

        await change.WaitAsync(MustFinishWithin);
        var replaced = Assert.Single((await context.HeartbeatWorkerAsync([muted])).SessionChanges);
        Assert.True(replaced.Revision > muted.Revision);
        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, replaced.Facts.AccountSessionEnded);
    }

    // A maintenance that changes everybody fills several answers. The oldest come first, and each
    // confirmation makes room for the rest.
    [PostgresIntegrationFact]
    public async Task MoreChangesThanOneAnswerHoldsComeInTheNextOnes()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var lease = await context.HeartbeatWorkerAsync();
        const int Sessions = SimulationSessionChangeFeed.MaximumChanges + 3;
        await context.ExecuteAsync(
            $"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
            select md5('account' || n)::uuid, 'many' || n, 'many' || n, 'many' || n, 'many' || n, 'many'
            from generate_series(1, {Sessions}) n;
            insert into characters (id, account_id, name, normalized_name)
            select md5('character' || n)::uuid, md5('account' || n)::uuid, 'Many' || n, 'many' || n
            from generate_series(1, {Sessions}) n;
            insert into account_characters (id, account_id, name, normalized_name, home_group, home_number)
            select id, account_id, name, normalized_name, 'group-1', 1 from characters;
            insert into simulation_plays (id, account_id, character_id, shard_id, attempt, started_at)
            select md5('play' || n)::uuid, md5('account' || n)::uuid, md5('character' || n)::uuid,
                '{JoinedPlayers.ShardId}', 1, now()
            from generate_series(1, {Sessions}) n;
            insert into character_simulation_sessions (
                play_id, id, session_token_hash, account_id, character_id, shard_id, expires_at,
                simulation_worker_id, worker_runtime_id, session_lease_epoch)
            select md5('play' || n)::uuid, md5('session' || n)::uuid, repeat(md5('session' || n), 2), md5('account' || n)::uuid,
                md5('character' || n)::uuid, '{JoinedPlayers.ShardId}', now() + interval '1 minute',
                '{JoinedPlayers.WorkerId}', '{JoinedPlayers.RuntimeId}', {lease.SessionLeaseEpoch}
            from generate_series(1, {Sessions}) n;
            insert into simulation_session_notes (simulation_session_id)
            select md5('session' || n)::uuid from generate_series(1, {Sessions}) n;
            """);

        var first = (await context.HeartbeatWorkerAsync()).SessionChanges;
        var rest = (await context.HeartbeatWorkerAsync(first)).SessionChanges;

        Assert.Equal(SimulationSessionChangeFeed.MaximumChanges, first.Length);
        Assert.Equal(first.OrderBy(change => change.Revision), first);
        Assert.Equal(3, rest.Length);
        Assert.True(rest.Min(change => change.Revision) > first.Max(change => change.Revision));
        Assert.Empty((await context.HeartbeatWorkerAsync(rest)).SessionChanges);
        Assert.Equal(0, await NotesAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task AMalformedConfirmationIsRefusedBeforeTheLeaseIsRenewed()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var confirmation = new SimulationSessionChangeConfirmation(Guid.NewGuid(), 1);
        var tooMany = Enumerable.Range(0, SimulationSessionChangeFeed.MaximumConfirmations + 1)
            .Select(_ => confirmation with { SimulationSessionId = Guid.NewGuid() })
            .ToArray();

        foreach (var confirmed in new SimulationSessionChangeConfirmation[][] { tooMany, [null!] })
        {
            var refused = await context.SimulationWorkerRegistryService.HeartbeatAsync(
                JoinedPlayers.WorkerId,
                PostgresIntegrationTestContext.CreateHeartbeatRequest() with { ConfirmedSessionChanges = confirmed },
                CancellationToken.None);

            Assert.Equal(400, refused.StatusCode);
        }

        // An unknown confirmation, as of a session that retention deleted, means nothing.
        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            JoinedPlayers.WorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with { ConfirmedSessionChanges = [confirmation] },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
    }

    private static async Task<int?> ChatAsync(PostgresIntegrationTestContext context, params string[] args)
    {
        return await ChatCommandLine.TryRunAsync(context.Services, args);
    }

    private static Task<int> NotesAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from simulation_session_notes;");
    }

    private static async Task LogOutAsync(PostgresIntegrationTestContext context, IntegrationPlayer player)
    {
        var logout = await context.SessionService.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.True(logout.Succeeded, logout.Error?.Message);
    }

    private static Task BlockAsync(PostgresIntegrationTestContext context, Guid account, Guid blocked)
    {
        return SocialEndpoints.Project(
            new BlockFilter(account, 1, [blocked]),
            context.Services.GetRequiredService<AccountNotes>(),
            context.DataSource,
            CancellationToken.None);
    }
}
