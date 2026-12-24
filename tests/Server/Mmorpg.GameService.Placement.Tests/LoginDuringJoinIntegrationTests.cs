using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// A login elsewhere ends the old one wherever its join has got to: it uses up the ticket, or it
// marks the session that the ticket became. The two never miss each other, and an account has one
// character in the World at most.
public sealed class LoginDuringJoinIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(20);

    // The join holds the group's copy of the account and has not written its ticket yet, so what
    // the login tells the group waits for it.
    [PostgresIntegrationFact]
    public async Task ALoginDuringTheIssueOfATicketUsesTheTicketUp()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "issuing");
        Task<JoinShardResponse> issue;
        Task login;
        await using (var character = await HeldRowLock.CharacterAsync(context, player.Character.Id))
        {
            issue = JoinedPlayers.TicketAsync(context, player);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(context));
            login = LogInAsync(context, "issuing");
            await Task.WhenAny(login, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(login.IsCompleted, "The login did not wait for the join that holds its account.");
            await character.CommitAsync();
        }

        var ticket = await issue.WaitAsync(MustFinishWithin);
        await login.WaitAsync(MustFinishWithin);
        var consumed = await JoinedPlayers.ConsumeAsync(context, ticket);

        Assert.Equal(StatusCodes.Status401Unauthorized, consumed.StatusCode);
        Assert.Equal(0, await SessionsAsync(context, "true"));
    }

    // The consume holds the group's copy of the account and waits for the character. The login is done
    // in the directory, and what it tells the group waits for the consume and marks what it created.
    [PostgresIntegrationFact]
    public async Task ALoginBeforeAConsumeHoldsItsTicketMarksTheSessionThatItCreates()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "consuming");
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> consume;
        await using (var character = await HeldRowLock.CharacterAsync(context, player.Character.Id))
        {
            consume = JoinedPlayers.ConsumeAsync(context, ticket);
            await HeldRowLock.ReachedAsync(
                () => HeldRowLock.IsSimulationAccountHeldAsync(context, player.Registration.AccountId));
            await LogInAsync(context, "consuming").WaitAsync(MustFinishWithin);
            await character.CommitAsync();
        }

        var consumed = await consume.WaitAsync(MustFinishWithin);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);

        // A note that met the consume for longer than it waits comes again within seconds.
        await context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
        Assert.Equal(1, await SessionsAsync(
            context,
            $"account_session_ended_at is not null and account_session_end_reason = '{AccountSessionRevocationReason.SessionReplaced}'"));
        var change = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, change.Facts.AccountSessionEnded);
    }

    // The consume holds its ticket and has not committed its session, so the login waits for it and
    // then marks what it created.
    [PostgresIntegrationFact]
    public async Task ALoginWhileAConsumeHoldsItsTicketMarksTheSessionThatItCreates()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "entering");
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> consume;
        Task login;
        await using (var worker = await HeldRowLock.WorkerAsync(context, JoinedPlayers.WorkerId))
        {
            await worker.ExecuteAsync(
                $"select 1 from simulation_workers where id = '{JoinedPlayers.WorkerId}' for update;");
            consume = JoinedPlayers.ConsumeAsync(context, ticket);
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsTicketHeldAsync(context, player.Registration.AccountId));
            login = LogInAsync(context, "entering");
            await Task.WhenAny(login, Task.Delay(TimeSpan.FromMilliseconds(500)));
            Assert.False(login.IsCompleted, "The login did not wait for the consume that holds its ticket.");
            await worker.CommitAsync();
        }

        var consumed = await consume.WaitAsync(MustFinishWithin);
        await login.WaitAsync(MustFinishWithin);

        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        Assert.Equal(1, await SessionsAsync(
            context,
            $"id = '{consumed.Value!.SimulationSessionId}' and account_session_ended_at is not null and account_session_end_reason = '{AccountSessionRevocationReason.SessionReplaced}'"));
        var change = Assert.Single((await context.HeartbeatWorkerAsync()).SessionChanges);
        Assert.Equal(SimulationAccountSessionEndCodes.Replaced, change.Facts.AccountSessionEnded);
    }

    // The login began before the consume and comes to its session after it. Its time is then older
    // than the session, whose mark must not lie before the session's own beginning.
    [PostgresIntegrationFact]
    public async Task ALoginThatBeganBeforeAConsumeMarksTheSessionThatItCreated()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "overtaken");
        var ticket = await JoinedPlayers.TicketAsync(context, player);
        Task login;
        await using (var account = await HeldRowLock.AccountAsync(context, player.Registration.AccountId))
        {
            login = LogInAsync(context, "overtaken");
            await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(context));
            var consumed = await JoinedPlayers.ConsumeAsync(context, ticket);
            Assert.True(consumed.Succeeded, consumed.Error?.Message);
            await account.CommitAsync();
        }

        await login.WaitAsync(MustFinishWithin);

        Assert.Equal(1, await SessionsAsync(
            context,
            $"account_session_ended_at >= created_at and account_session_end_reason = '{AccountSessionRevocationReason.SessionReplaced}'"));
    }

    // Two characters of one account from two devices, whose tickets reach two processes at once.
    [PostgresIntegrationFact]
    public async Task TwoCharactersOfOneAccountNeverEnterTogether()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "double");
        var second = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new CreateCharacterRequest("Second Hero"),
            CancellationToken.None);
        Assert.True(second.Succeeded, second.Error?.Message);

        for (var round = 0; round < 10; round++)
        {
            var tickets = await Task.WhenAll(
                context.PlayService.JoinAsync(
                    player.Account,
                    JoinedPlayers.ShardId,
                    PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
                    CancellationToken.None),
                context.PlayService.JoinAsync(
                    player.Account,
                    JoinedPlayers.ShardId,
                    PostgresIntegrationTestContext.CreateJoinRequest(second.Value!.Id),
                    CancellationToken.None)).WaitAsync(MustFinishWithin);
            var consumed = await Task.WhenAll(tickets
                .Where(ticket => ticket.Succeeded)
                .Select(ticket => JoinedPlayers.ConsumeAsync(context, ticket.Value!))).WaitAsync(MustFinishWithin);

            Assert.All(
                tickets.Where(ticket => !ticket.Succeeded),
                ticket => Assert.Equal("account_character_already_active", ticket.Error!.Code));
            var entered = Assert.Single(consumed, result => result.Succeeded);
            Assert.Equal(1, await SessionsAsync(context, "released_at is null"));
            await JoinedPlayers.ReleaseAsync(context, entered.Value!);
        }
    }

    // Everything at once, as when two devices fight over an account. Whoever wins, the one login that
    // stands is the only one with an unmarked session.
    [PostgresIntegrationFact]
    public async Task LoginsAndJoinsAtOnceLeaveNoSessionOfAnEndedLogin()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await JoinedPlayers.RegisterAsync(context, "fought");

        for (var round = 0; round < 15; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                var account = await LogInAsync(context, "fought");
                if (account is null)
                {
                    return;
                }

                var ticket = await context.PlayService.JoinAsync(
                    account,
                    JoinedPlayers.ShardId,
                    PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
                    CancellationToken.None);
                if (ticket.Succeeded)
                {
                    await JoinedPlayers.ConsumeAsync(context, ticket.Value!);
                }
            })).WaitAsync(MustFinishWithin);

            // A note that met a join for longer than it waits comes again within seconds.
            await context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
            Assert.Equal(1, await context.ExecuteScalarIntAsync(
                $"select count(*) from account_sessions where account_id = '{player.Registration.AccountId}' and revoked_at is null;"));
            Assert.True(await SessionsAsync(context, "released_at is null") <= 1);
            Assert.Equal(0, await SessionsAsync(
                context,
                "released_at is null and account_session_ended_at is null and account_session_id in (select id from account_sessions where revoked_at is not null)"));
            Assert.Equal(0, await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_join_tickets where consumed_at is null and account_session_id in (select id from account_sessions where revoked_at is not null);"));
        }
    }

    // The account of a new login, or null when another login ended it before it was read.
    private static async Task<AuthenticatedAccount?> LogInAsync(PostgresIntegrationTestContext context, string name)
    {
        var login = await context.AccountService.LoginAsync(
            new LoginAccountRequest($"{name}_player", "TestPass123!"),
            CancellationToken.None);
        Assert.True(login.Succeeded, login.Error?.Message);
        return await context.SessionService.AuthenticateTokenAsync(login.Value!.SessionToken, CancellationToken.None);
    }

    private static Task<int> SessionsAsync(PostgresIntegrationTestContext context, string condition)
    {
        return context.ExecuteScalarIntAsync($"select count(*) from character_simulation_sessions where {condition};");
    }
}
