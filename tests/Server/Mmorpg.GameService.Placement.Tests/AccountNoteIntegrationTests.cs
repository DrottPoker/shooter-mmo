using System.Diagnostics;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Line = Mmorpg.GameService.Placement.Tests.UnreliableGroupNotes.Line;

namespace Mmorpg.GameService.Placement.Tests;

// What the directory tells a group, as docs/SCALING_DESIGN.md describes under Notes To A Group: the
// change commits in the directory with its note, and the group hears of it whatever happens to the
// call that brings it.
public sealed class AccountNoteIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    // The process stops after its commit, or the call never arrives. The group asks for the note.
    [PostgresIntegrationFact]
    public Task ANewLoginWhoseNoteWasLostIsFetchedByTheGroup() => CheckLostAsync("login");

    [PostgresIntegrationFact]
    public Task ALogoutWhoseNoteWasLostIsFetchedByTheGroup() => CheckLostAsync("logout");

    [PostgresIntegrationFact]
    public Task AMuteWhoseNoteWasLostIsFetchedByTheGroup() => CheckLostAsync("mute");

    [PostgresIntegrationFact]
    public Task AFilterWhoseNoteWasLostIsFetchedByTheGroup() => CheckLostAsync("filter");

    private static async Task CheckLostAsync(string change)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "lost");
        var session = await JoinedPlayers.JoinAsync(context, player);
        var (_, notes) = UnreliableGroupNotes.Create(context, Line.LosesTheRequest);

        await ChangeAsync(context, notes, player.Registration, change);

        Assert.Equal(1, await WaitingAsync(context));
        Assert.Empty((await context.HeartbeatWorkerAsync()).SessionChanges);

        Assert.Equal(1, await CollectAsync(context));

        Assert.Equal(0, await WaitingAsync(context));
        AssertNames(change, Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges).Facts);
        Assert.Equal(0, await CollectAsync(context));
        var difference = await context.CompareSessionAsync(session);
        AssertNames(change, difference!.Facts!);
    }

    // The group stored the note and the directory never heard so. The note comes again and writes
    // neither the session, the copy nor the ended login a second time.
    [PostgresIntegrationFact]
    public Task TheNoteOfANewLoginThatComesAgainChangesNothing() => CheckRepeatedAsync("login");

    [PostgresIntegrationFact]
    public Task TheNoteOfALogoutThatComesAgainChangesNothing() => CheckRepeatedAsync("logout");

    [PostgresIntegrationFact]
    public Task TheNoteOfAMuteThatComesAgainChangesNothing() => CheckRepeatedAsync("mute");

    [PostgresIntegrationFact]
    public Task TheNoteOfAFilterThatComesAgainChangesNothing() => CheckRepeatedAsync("filter");

    private static async Task CheckRepeatedAsync(string change)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "again");
        await JoinedPlayers.JoinAsync(context, player);
        var (line, notes) = UnreliableGroupNotes.Create(context, Line.LosesTheAnswer);

        await ChangeAsync(context, notes, player.Registration, change);
        var stored = await StoredAsync();
        Assert.Equal(1, await WaitingAsync(context));

        Assert.Equal(1, await CollectAsync(context));
        await context.Services.GetRequiredService<IGroupNotes>().StoreAsync(line.Sent, CancellationToken.None);

        Assert.Equal(stored, await StoredAsync());
        Assert.Equal(0, await WaitingAsync(context));
        AssertNames(change, Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges).Facts);

        Task<string?> StoredAsync() => context.ExecuteScalarStringAsync(
            """
            select concat_ws('|',
                (select concat_ws(' ', account_session_ended_at, account_session_end_reason) from character_simulation_sessions),
                (select concat_ws(' ', revision, facts_revision) from simulation_accounts),
                (select string_agg(concat_ws(' ', account_session_id, end_reason, noted_at), ',') from simulation_ended_logins));
            """);
    }

    // The notes of two changes overtake each other, and each brings the facts of its own time.
    [PostgresIntegrationFact]
    public async Task ALateNoteNeverTakesTheFactsBack()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "late");
        await JoinedPlayers.JoinAsync(context, player);
        var (line, notes) = UnreliableGroupNotes.Create(context, Line.LosesTheRequest);
        await ChangeAsync(context, notes, player.Registration, "mute");
        await ChangeAsync(context, notes, player.Registration, "filter");
        var group = context.Services.GetRequiredService<IGroupNotes>();
        Assert.Equal((0, 1), (line.Sent[0].Facts.BlockRevision, line.Sent[1].Facts.BlockRevision));

        await group.StoreAsync([line.Sent[1]], CancellationToken.None);
        await group.StoreAsync([line.Sent[0]], CancellationToken.None);
        await group.StoreAsync([line.Sent[0], line.Sent[1]], CancellationToken.None);

        Assert.Equal("spam|1", await context.ExecuteScalarStringAsync(
            "select chat_mute_reason || '|' || block_revision from simulation_accounts;"));
    }

    // The note came before the join that is on its way with the ended login. Only that login is
    // refused, and it hears why.
    [PostgresIntegrationFact]
    public Task AJoinWithALoginThatTheGroupKnowsWasReplacedIsRefused() =>
        CheckJoinAsync(AccountSessionRevocationReason.SessionReplaced, AccountSessionErrorCode.SessionReplaced);

    [PostgresIntegrationFact]
    public Task AJoinWithALoginThatTheGroupKnowsLoggedOutIsRefused() =>
        CheckJoinAsync(AccountSessionRevocationReason.Logout, AccountSessionErrorCode.InvalidToken);

    private static async Task CheckJoinAsync(string reason, string expected)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "ended");
        var other = await JoinedPlayers.RegisterAsync(context, "other");
        var facts = Assert.Single(await context.Services.GetRequiredService<IAccountDirectory>()
            .ReadFactsAsync([player.Registration.AccountId], CancellationToken.None));
        var group = context.Services.GetRequiredService<IGroupNotes>();
        await group.StoreAsync(
            [new AccountNote(Guid.NewGuid(), facts, new EndedLogin(player.Registration.SessionId, reason))],
            CancellationToken.None);

        var refused = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            JoinedPlayers.ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, refused.StatusCode);
        Assert.Equal(expected, refused.Error!.Code);
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from simulation_join_tickets;"));
        await JoinedPlayers.TicketAsync(context, other);
    }

    // Two processes ask at the same time, for more notes than one answer holds.
    [PostgresIntegrationFact]
    public async Task TwoProcessesThatFetchTheSameNotesStoreAndConfirmAll()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        const int Accounts = DirectoryNoteInbox.BatchSize + 30;
        await context.ExecuteAsync(
            $"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash,
                chat_muted_until, chat_mute_reason, facts_revision)
            select md5('account' || n)::uuid, 'many' || n, 'many' || n, 'many' || n, 'many' || n, 'many',
                now() + interval '1 hour', 'spam', nextval('account_facts_revisions')
            from generate_series(1, {Accounts}) n;
            insert into account_notes (id, group_id, account_id)
            select gen_random_uuid(), '{ShardGroups.First}', md5('account' || n)::uuid
            from generate_series(1, {Accounts}) n;
            insert into account_notes (id, group_id, account_id)
            values (gen_random_uuid(), 'another-group', md5('account1')::uuid);
            """);

        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CollectAsync(context))).WaitAsync(MustFinishWithin);

        Assert.Equal(Accounts, await context.ExecuteScalarIntAsync(
            "select count(*) from simulation_accounts where chat_mute_reason = 'spam';"));
        Assert.Equal("another-group", await context.ExecuteScalarStringAsync("select string_agg(group_id, ',') from account_notes;"));
    }

    // A group that does not answer never keeps a player from logging in, nor an administrator from
    // muting. The one who asked waits its time and is answered.
    [PostgresIntegrationFact]
    public async Task AGroupThatDoesNotAnswerHoldsUpNobodyForLong()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "hanging");
        await JoinedPlayers.JoinAsync(context, player);
        var (_, notes) = UnreliableGroupNotes.Create(context, Line.Hangs);
        var started = Stopwatch.GetTimestamp();

        await ChangeAsync(context, notes, player.Registration, "login").WaitAsync(MustFinishWithin);

        Assert.True(Stopwatch.GetElapsedTime(started) < 3 * AccountNotes.DeliveryTime);
        Assert.Equal(1, await CollectAsync(context));
        AssertNames("login", Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges).Facts);
    }

    // One player's session is held by a slow operation. The notes of everyone else arrive, and that
    // player's own once the operation ends.
    [PostgresIntegrationFact]
    public async Task APlayerWhoseSessionIsHeldDelaysOnlyTheirOwnNotes()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var held = await JoinedPlayers.RegisterAsync(context, "held");
        var other = await JoinedPlayers.RegisterAsync(context, "other");
        var heldSession = await JoinedPlayers.JoinAsync(context, held);
        var otherSession = await JoinedPlayers.JoinAsync(context, other);
        var (_, notes) = UnreliableGroupNotes.Create(context, Line.LosesTheRequest);
        await ChangeAsync(context, notes, held.Registration, "logout");
        await ChangeAsync(context, notes, other.Registration, "logout");

        // The held player's notes alone fill the first batch, and all of them are older.
        await context.ExecuteAsync($"""
            insert into account_notes (id, group_id, account_id, account_session_id, end_reason, noted_at)
            select gen_random_uuid(), group_id, account_id, account_session_id, end_reason, now() - interval '1 hour'
            from account_notes, generate_series(1, {DirectoryNoteInbox.BatchSize})
            where account_id = '{held.Registration.AccountId}';
            """);

        await using (await HeldRowLock.SessionAsync(context, heldSession.SimulationSessionId))
        {
            Assert.Equal(1, await CollectAsync(context).WaitAsync(MustFinishWithin));
            Assert.Equal(otherSession.SimulationSessionId.ToString(), await MarkedAsync());
        }

        Assert.Equal(DirectoryNoteInbox.BatchSize + 1, await CollectAsync(context));
        Assert.Equal(0, await WaitingAsync(context));
        Assert.Equal(2, await context.ExecuteScalarIntAsync(
            "select count(*) from character_simulation_sessions where account_session_ended_at is not null;"));

        Task<string?> MarkedAsync() => context.ExecuteScalarStringAsync(
            "select string_agg(id::text, ',') from character_simulation_sessions where account_session_ended_at is not null;");
    }

    // The slots bound how many callers write to Redis inside their transaction. One that waits for
    // the group has given its slot back.
    [PostgresIntegrationFact]
    public async Task ALogoutThatWaitsForTheGroupHoldsNoSlotOfTheOthers()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "slot");
        var (line, notes) = UnreliableGroupNotes.Create(context, Line.Hangs);
        using var bulkhead = new SessionRevocationBulkhead(new RedisAccelerationOptions(
            true, "slot-test", true, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), true, TimeSpan.FromSeconds(30))
        {
            SessionRevocationMaxConcurrency = 1,
            SessionRevocationWait = TimeSpan.Zero
        });
        var sessions = new SessionService(
            context.DataSource,
            context.Services.GetRequiredService<AccountsModuleOptions>(),
            notes,
            context.Services.GetRequiredService<IGroupPlaces>(),
            revocationBulkhead: bulkhead);

        var logout = sessions.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        await HeldRowLock.ReachedAsync(() => Task.FromResult(line.Sent.Count == 1));

        Assert.False(logout.IsCompleted);
        Assert.Equal(1, bulkhead.Available);
        Assert.True((await logout.WaitAsync(MustFinishWithin)).Succeeded);
    }

    // GameService from before the revisions unmutes the player and leaves the revision as it is. A
    // note of the mute that comes late takes the copy back, and the next join repairs it.
    [PostgresIntegrationFact]
    public async Task AJoinRepairsACopyThatDiffersAtTheSameRevision()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "repair");
        var (line, notes) = UnreliableGroupNotes.Create(context, Line.LosesTheRequest);
        await ChangeAsync(context, notes, player.Registration, "mute");
        await context.ExecuteAsync("update accounts set chat_muted_until = null, chat_mute_reason = null;");
        await context.Services.GetRequiredService<IGroupNotes>().StoreAsync(line.Sent, CancellationToken.None);
        Assert.Equal("spam", await context.ExecuteScalarStringAsync("select chat_mute_reason from simulation_accounts;"));

        var session = await JoinedPlayers.JoinAsync(context, player);

        Assert.Null(session.ChatMuteReason);
    }

    private static Task<int> CollectAsync(PostgresIntegrationTestContext context)
    {
        return context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
    }

    private static Task<int> WaitingAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from account_notes;");
    }

    private static void AssertNames(string change, SimulationSessionFacts facts)
    {
        Assert.Equal(
            change switch
            {
                "login" => SimulationAccountSessionEndCodes.Replaced,
                "logout" => SimulationAccountSessionEndCodes.Ended,
                _ => null
            },
            facts.AccountSessionEnded);
        Assert.Equal(change == "mute" ? "spam" : null, facts.ChatMuteReason);
        Assert.Equal(change == "filter" ? 1 : 0, facts.BlockRevision);
    }

    // Changes the account through the code that players and administrators use, over the given line.
    private static async Task ChangeAsync(
        PostgresIntegrationTestContext context,
        AccountNotes notes,
        AuthResponse account,
        string change)
    {
        if (change == "filter")
        {
            await SocialEndpoints.Project(
                new BlockFilter(account.AccountId, 1, [Guid.NewGuid()]),
                notes,
                context.DataSource,
                CancellationToken.None);
            return;
        }

        var sessions = new SessionService(
            context.DataSource,
            context.Services.GetRequiredService<AccountsModuleOptions>(),
            notes,
            context.Services.GetRequiredService<IGroupPlaces>());
        if (change == "logout")
        {
            var logout = await sessions.RevokeAsync(
                account.AccountId, account.SessionId, AccountSessionRevocationReason.Logout, CancellationToken.None);
            Assert.True(logout.Succeeded, logout.Error?.Message);
            return;
        }

        IReadOnlyList<PendingNotes> pending;
        await using (var connection = await context.DataSource.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            if (change == "mute")
            {
                await connection.ExecuteAsync(
                    $"""
                    update accounts set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam'
                    where id = @AccountId;
                    {AccountFactsSql.AdvanceSql}
                    """,
                    new { account.AccountId },
                    transaction);
                pending = await notes.AddAsync(
                    new PostgresTransactionScope(connection, transaction), account.AccountId, [], CancellationToken.None);
            }
            else
            {
                pending = (await sessions.ReplaceSessionAsync(
                    connection, transaction, account.AccountId, CancellationToken.None)).Notes;
            }

            await transaction.CommitAsync();
        }

        await notes.SendAsync(pending);
    }
}
