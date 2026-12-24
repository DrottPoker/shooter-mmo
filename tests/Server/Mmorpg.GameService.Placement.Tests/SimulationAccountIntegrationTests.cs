using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Plays;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The group's copies of accounts and the marks of ended logins, when the message that brings them
// from the directory is lost, late or repeated. What a player may do is then late by one
// comparison at most, and never goes back to something older.
public sealed class SimulationAccountIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    // GameService from before the directory issues tickets without a copy, and one of this version
    // may consume them.
    [PostgresIntegrationFact]
    public async Task AConsumeFetchesTheCopyThatItsTicketNeverBrought()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "uncopied");
        var account = player.Registration.AccountId;
        var blocked = Guid.NewGuid();
        await BlockAsync(context, account, blocked);
        await MuteAsync(context, account);
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        await context.ExecuteAsync("delete from simulation_accounts;");

        var consumed = await JoinedPlayers.ConsumeAsync(context, ticket);

        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        Assert.NotNull(consumed.Value!.ChatMutedUntil);
        Assert.Equal(1, consumed.Value.BlockRevision);
        Assert.Equal([blocked], consumed.Value.BlockedAccounts!);
        Assert.Equal(await DirectoryFactsAsync(context, account), await CopyAsync(context, account));
    }

    [PostgresIntegrationFact]
    public async Task AHeartbeatFetchesTheCopyOfASessionThatHasNone()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "bare");
        await MuteAsync(context, session.AccountId);
        await context.ExecuteAsync("delete from simulation_accounts;");

        var change = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);

        Assert.Equal("spam", change.Facts.ChatMuteReason);
        Assert.Equal(
            await DirectoryFactsAsync(context, session.AccountId),
            await CopyAsync(context, session.AccountId));
    }

    // Neither side holds a connection while the other opens one, or a busy pool would wait for
    // itself: the way of a player through every call that crosses the seam, on one connection.
    [PostgresIntegrationFact]
    public async Task APlayerPlaysOnAPoolOfOneConnection()
    {
        await using var database = await PostgresIntegrationTestContext.CreateAsync();
        await using var context = database.WithOneConnection();
        var player = await JoinedPlayers.RegisterAsync(context, "single");
        var account = player.Registration.AccountId;
        Assert.Single((await context.CharacterService.ListAsync(account, CancellationToken.None)).Value!);
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        await context.ExecuteAsync("delete from simulation_accounts;");
        var consumed = await JoinedPlayers.ConsumeAsync(context, ticket);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        await context.ReportPlaysAsync();
        await MuteAsync(context, account);
        await BlockAsync(context, account, Guid.NewGuid());
        await context.ExecuteAsync("delete from simulation_accounts;");

        Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal("spam", (await context.CompareSessionAsync(consumed.Value!))!.Facts!.ChatMuteReason);
        await context.ExecuteAsync("update account_sessions set expires_at = now() - interval '1 minute';");
        Assert.Single(await ValidateAsync(context, player.Registration.SessionId));
        Assert.NotNull(await context.SessionService.AuthenticateTokenAsync(
            player.Registration.SessionToken,
            CancellationToken.None));
        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest("single_player", "TestPass123!"),
            CancellationToken.None);

        Assert.True(login.Succeeded, login.Error?.Message);
        Assert.Equal(
            SimulationAccountSessionEndCodes.Replaced,
            (await context.CompareSessionAsync(consumed.Value!))!.Facts!.AccountSessionEnded);
        var logout = await context.SessionService.RevokeAsync(
            account,
            login.Value!.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.True(logout.Succeeded, logout.Error?.Message);
        await JoinedPlayers.ReleaseAsync(context, consumed.Value!);
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from account_plays where ended_at is not null;"));
        Assert.Equal(0, await context.Services.GetRequiredService<AccountPlays>().SweepAsync(CancellationToken.None));
    }

    // What SocialService asks about the login, which has the place of its character.
    private static async Task<IReadOnlyList<SocialAccount>> ValidateAsync(
        PostgresIntegrationTestContext context,
        Guid sessionId)
    {
        var result = await SocialEndpoints.Validate(
            new SocialSessions([sessionId]),
            context.DataSource,
            CancellationToken.None);
        return Assert.IsType<Ok<IReadOnlyList<SocialAccount>>>(result).Value!;
    }

    // GameService from before the directory changes a mute and a filter without a word to the group,
    // and leaves a session without a copy.
    [PostgresIntegrationFact]
    public async Task AComparisonBringsMissingAndOldCopiesInLineWithTheDirectory()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var old = await JoinedPlayers.JoinAsync(context, "old");
        var bare = await JoinedPlayers.JoinAsync(context, "bare");
        var agrees = await JoinedPlayers.JoinAsync(context, "agrees");
        var blocked = Guid.NewGuid();
        await context.ExecuteAsync(
            $"""
            update accounts set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam'
            where id in ('{old.AccountId}', '{bare.AccountId}');
            insert into social_block_filters (account_id, revision, blocked)
            values ('{old.AccountId}', 3, array['{blocked}']::uuid[]);
            delete from simulation_accounts where account_id = '{bare.AccountId}';
            """);
        var agreeing = await RevisionAsync(context, agrees.AccountId);

        var differences = await context.CompareSessionsAsync(
            new[] { old, bare, agrees }.Select(PostgresIntegrationTestContext.CreateComparisonEntry));

        Assert.Equal(
            new[] { old.SimulationSessionId, bare.SimulationSessionId }.Order(),
            differences.Select(difference => difference.SimulationSessionId).Order());
        Assert.All(differences, difference => Assert.Equal("spam", difference.Facts!.ChatMuteReason));
        foreach (var session in new[] { old, bare, agrees })
        {
            Assert.Equal(
                await DirectoryFactsAsync(context, session.AccountId),
                await CopyAsync(context, session.AccountId));
        }

        Assert.Equal(agreeing, await RevisionAsync(context, agrees.AccountId));
    }

    // The directory answered, and before the answer is stored an administrator mutes the account.
    [PostgresIntegrationFact]
    public async Task AnAnswerFromBeforeAChangeNeverUndoesIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var session = await JoinedPlayers.JoinAsync(context, "newer");
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var known = await RevisionAsync(context, session.AccountId);
        var answer = Assert.Single(await directory.ReadFactsAsync(ShardGroups.First, [session.AccountId], CancellationToken.None));
        var blocked = Guid.NewGuid();
        await MuteAsync(context, session.AccountId);
        await BlockAsync(context, session.AccountId, blocked);

        await using (var connection = await context.DataSource.OpenConnectionAsync())
        {
            await SimulationAccounts.ReplaceAsync(connection, [(answer, known)], CancellationToken.None);
            await SimulationAccounts.InsertMissingAsync(connection, [answer], CancellationToken.None);
        }

        var copy = await CopyAsync(context, session.AccountId);
        Assert.Contains("spam", copy, StringComparison.Ordinal);
        Assert.Contains(blocked.ToString(), copy, StringComparison.Ordinal);
        Assert.Equal(await DirectoryFactsAsync(context, session.AccountId), copy);
    }

    // The process stops when the directory has answered and nothing is stored in the group yet. The
    // next comparison, in whichever process, finds the same difference.
    [PostgresIntegrationFact]
    public async Task AComparisonThatStoppedAfterTheAnswerIsFinishedByTheNextOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "stopped");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExecuteAsync(
            $"""
            update account_sessions set revoked_at = now(), revocation_reason = 'session_replaced'
            where id = '{player.Registration.SessionId}';
            update accounts set chat_muted_until = now() + interval '1 hour', chat_mute_reason = 'spam'
            where id = '{session.AccountId}';
            """);
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var login = new PlayingLogin(session.AccountId, player.Registration.SessionId, 0);

        var lost = Assert.Single(await directory.ReportPlayingLoginsAsync(ShardGroups.First, [login], CancellationToken.None));
        Assert.Equal(AccountSessionRevocationReason.SessionReplaced, lost.EndReason);
        Assert.Equal("unmarked", await EndReasonAsync(context, session.SimulationSessionId));

        var difference = await context.CompareSessionAsync(session);

        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, difference!.Facts!.AccountSessionEnded);
        Assert.Equal("spam", difference.Facts.ChatMuteReason);
        Assert.Equal(
            AccountSessionRevocationReason.SessionReplaced,
            await EndReasonAsync(context, session.SimulationSessionId));
        Assert.Equal(
            await DirectoryFactsAsync(context, session.AccountId),
            await CopyAsync(context, session.AccountId));
    }

    // Two GameService processes compare the same worker's list at once, as after a retry.
    [PostgresIntegrationFact]
    public async Task TwoComparisonsAtOnceStoreTheSameOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var sessions = new List<ConsumedSimulationJoinTicketResponse>();
        for (var index = 0; index < 12; index++)
        {
            sessions.Add(await JoinedPlayers.JoinAsync(context, $"twice{index}"));
        }

        for (var round = 0; round < 5; round++)
        {
            await context.ExecuteAsync(
                $"""
                delete from simulation_accounts where account_id in (
                    select account_id from simulation_accounts order by account_id limit 6);
                update accounts set chat_muted_until = now() + interval '{round + 1} hours', chat_mute_reason = 'spam';
                """);

            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => context.CompareSessionsAsync(
                sessions.Select(PostgresIntegrationTestContext.CreateComparisonEntry)))).WaitAsync(MustFinishWithin);

            foreach (var session in sessions)
            {
                Assert.Equal(
                    await DirectoryFactsAsync(context, session.AccountId),
                    await CopyAsync(context, session.AccountId));
            }
        }
    }

    // A login that ended past its clock while the player was in the World stays alive through the
    // report alone, and one that ended by its clock before a report is not named as ended either:
    // the report itself says that it plays.
    [PostgresIntegrationFact]
    public async Task TheReportOfAPlayingLoginKeepsItPastItsClockAndARepeatWritesNothing()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "clock");
        var session = await JoinedPlayers.JoinAsync(context, player);
        await context.ExecuteAsync(
            $"""
            update account_sessions
            set created_at = now() - interval '20 days', expires_at = now() - interval '1 minute'
            where id = '{player.Registration.SessionId}';
            """);

        Assert.Null(await context.CompareSessionAsync(session));
        var extended = await LoginRowAsync();
        Assert.Null(await context.CompareSessionAsync(session));

        Assert.Equal(extended, await LoginRowAsync());
        Assert.NotNull(await context.SessionService.AuthenticateTokenAsync(
            player.Registration.SessionToken,
            CancellationToken.None));

        // The transaction id of the row changes with every write.
        Task<string?> LoginRowAsync() => context.ExecuteScalarStringAsync(
            $"select xmin::text || ' ' || (expires_at > now() + interval '13 days') from account_sessions where id = '{player.Registration.SessionId}';");
    }

    private static async Task MuteAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        Assert.Equal(
            0,
            await ChatCommandLine.TryRunAsync(context.Services, ["chat-mute", accountId.ToString(), "60", "spam"]));
    }

    private static Task BlockAsync(PostgresIntegrationTestContext context, Guid account, Guid blocked)
    {
        return SocialEndpoints.Project(
            new BlockFilter(account, 1, [blocked]),
            context.Services.GetRequiredService<AccountNotes>(),
            context.DataSource,
            CancellationToken.None);
    }

    private static Task<string?> DirectoryFactsAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return context.ExecuteScalarStringAsync(
            $"""
            select concat_ws('|', account.created_at, account.chat_muted_until, account.chat_mute_reason,
                coalesce(filter.revision, 0), filter.blocked)
            from accounts account
            left join social_block_filters filter on filter.account_id = account.id
            where account.id = '{accountId}';
            """);
    }

    private static Task<string?> CopyAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return context.ExecuteScalarStringAsync(
            $"""
            select concat_ws('|', account_created_at, chat_muted_until, chat_mute_reason, block_revision, blocked_accounts)
            from simulation_accounts where account_id = '{accountId}';
            """);
    }

    private static async Task<long> RevisionAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return long.Parse(
            (await context.ExecuteScalarStringAsync(
                $"select revision::text from simulation_accounts where account_id = '{accountId}';"))!,
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Task<string?> EndReasonAsync(PostgresIntegrationTestContext context, Guid simulationSessionId)
    {
        return context.ExecuteScalarStringAsync(
            $"select coalesce(account_session_end_reason, 'unmarked') from character_simulation_sessions where id = '{simulationSessionId}';");
    }
}
