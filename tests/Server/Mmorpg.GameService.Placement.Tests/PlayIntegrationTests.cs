using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Plays;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The plays of an account across the directory and two Shard Groups with a database each, as
// docs/GAME_SERVICE_MODULES.md describes under Plays. A call that is lost stands for a process that
// stopped before it, and a lost answer for one that stopped after the other side had committed.
public sealed class PlayIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task APlayIsTheSameOnBothSidesFromTheJoinToItsEnd()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("whole");
        var character = await game.CreateCharacterAsync(account, game.First, "Whole");

        var ticket = await game.JoinAsync(account, game.First, character);
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));

        var session = await game.First.ConsumeAsync(ticket.Value!);
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(account.SessionId.ToString(), await game.Directory.ExecuteScalarStringAsync(
            "select account_session_id::text from account_plays where shard_name = 'second-shard-1' or shard_name is not null;"));

        // A reconnect goes on with the play.
        var again = await game.EnterAsync(account, game.First, character);
        Assert.True(again.IsReconnect);
        Assert.Equal(session.Value!.SimulationSessionId, again.SimulationSessionId);
        Assert.Equal("in world attempt 2", await DirectoryPlaysAsync(game));

        await game.First.ReleaseAsync(again);
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("ended attempt 2", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);

        // The next join is a new play.
        await game.EnterAsync(account, game.First, character);
        Assert.Equal("ended attempt 2, in world attempt 1", await DirectoryPlaysAsync(game));
    }

    [PostgresIntegrationFact]
    public Task AJoinWhoseRequestWasLostGoesOnWithTheNextOne() => CheckLostJoinAsync(LineFault.LosesTheRequest);

    [PostgresIntegrationFact]
    public Task AJoinWhoseAnswerWasLostGoesOnWithTheNextOne() => CheckLostJoinAsync(LineFault.LosesTheAnswer);

    private static async Task CheckLostJoinAsync(LineFault fault)
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("lost");
        var character = await game.CreateCharacterAsync(account, game.First, "Lost");
        game.First.FromDirectory.Fault = fault;

        var lost = await game.JoinAsync(account, game.First, character);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, lost.StatusCode);
        Assert.Equal(PlayService.ShardGroupUnavailableCode, lost.Error!.Code);
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(
            fault == LineFault.LosesTheAnswer ? 1 : 0,
            await PendingTicketsAsync(game.First));

        game.First.FromDirectory.Fault = LineFault.None;
        await game.EnterAsync(account, game.First, character);

        Assert.Equal("in world attempt 2", await DirectoryPlaysAsync(game));
        Assert.Equal(0, await PendingTicketsAsync(game.First));
        await AssertBothSidesAgreeAsync(game);
    }

    // The ticket whose answer was lost could still arrive at the worker, so the join of the other
    // character ends its play first.
    [PostgresIntegrationFact]
    public async Task AJoinWithAnotherCharacterEndsTheOneThatNeverFinished()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("other");
        var first = await game.CreateCharacterAsync(account, game.First, "Otherone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Othertwo");
        var ticket = await game.JoinAsync(account, game.First, first);

        await game.EnterAsync(account, game.Second, second);

        var late = await game.First.ConsumeAsync(ticket.Value!);
        Assert.Equal("invalid_ticket", late.Error!.Code);
        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The network held the first order back. The join that came after it counts.
    [PostgresIntegrationFact]
    public async Task ALateOrderChangesNothing()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("late");
        var character = await game.CreateCharacterAsync(account, game.First, "Late");
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        await game.JoinAsync(account, game.First, character);
        game.First.FromDirectory.Fault = LineFault.None;
        var order = Assert.Single(game.First.FromDirectory.CallsOf(nameof(IGroupPlays.JoinAsync)));
        var ticket = await game.JoinAsync(account, game.First, character);

        await order.SendAgainAsync();
        Assert.Equal(1, await PendingTicketsAsync(game.First));
        var session = await game.First.ConsumeAsync(ticket.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await order.SendAgainAsync();
        await game.First.ReleaseAsync(session.Value!);
        await order.SendAgainAsync();
        await game.First.Context.ReportPlaysAsync();

        Assert.Equal(0, await PendingTicketsAsync(game.First));
        Assert.Equal("ended attempt 2", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The directory ended the play before the group had heard of it.
    [PostgresIntegrationFact]
    public async Task AnOrderForAPlayThatWasSettledFirstIsRefused()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("settled");
        var first = await game.CreateCharacterAsync(account, game.First, "Settledone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Settledtwo");
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        await game.JoinAsync(account, game.First, first);
        game.First.FromDirectory.Fault = LineFault.None;
        await game.EnterAsync(account, game.Second, second);

        await game.First.FromDirectory.CallsOf(nameof(IGroupPlays.JoinAsync))[0].SendAgainAsync();

        Assert.Equal(0, await PendingTicketsAsync(game.First));
        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // A refusal leaves nothing behind, so an account that tries a Shard again and again collects no plays.
    [PostgresIntegrationFact]
    public async Task ARefusedJoinLeavesNoPlay()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("refused");
        var character = await game.CreateCharacterAsync(account, game.First, "Refused");
        await game.First.Context.ExecuteAsync("update simulation_workers set item_catalog_revision = 'another';");

        var refused = await game.JoinAsync(account, game.First, character);

        Assert.Equal("simulation_worker_item_catalog_mismatch", refused.Error!.Code);
        Assert.Equal("", await DirectoryPlaysAsync(game));
        Assert.Equal(0, await game.First.Context.ExecuteScalarIntAsync("select count(*) from simulation_plays;"));
    }

    // The group repeats what the directory did not confirm, in rounds that never end a play twice.
    [PostgresIntegrationFact]
    public async Task AReportIsRepeatedUntilTheDirectoryTookIt()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("report");
        var character = await game.CreateCharacterAsync(account, game.First, "Report");
        var ticket = await game.JoinAsync(account, game.First, character);
        var line = game.First.ToDirectory;
        line.Fault = LineFault.LosesTheRequest;
        var session = await game.First.ConsumeAsync(ticket.Value!);
        await Assert.ThrowsAsync<ServiceUnavailableException>(game.First.Context.ReportPlaysAsync);
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));

        line.Fault = LineFault.LosesTheAnswer;
        await Assert.ThrowsAsync<ServiceUnavailableException>(game.First.Context.ReportPlaysAsync);
        Assert.Equal("in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(1, await UnreportedAsync(game.First));
        var began = line.Calls[^1];

        line.Fault = LineFault.None;
        await game.First.ReleaseAsync(session.Value!);
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("ended attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(0, await UnreportedAsync(game.First));

        // The report that it began comes after the one that it ended.
        await began.SendAgainAsync();
        Assert.Equal("ended attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The play ends while the directory hears that it began. The confirmation is about the older
    // state, so the end is still reported.
    [PostgresIntegrationFact]
    public async Task AChangeDuringAReportIsReportedToo()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("during");
        var character = await game.CreateCharacterAsync(account, game.First, "During");
        var ticket = await game.JoinAsync(account, game.First, character);
        var session = await game.First.ConsumeAsync(ticket.Value!);
        game.First.ToDirectory.OnTheWay = _ => game.First.ReleaseAsync(session.Value!);

        await game.First.Context.ReportPlaysAsync();

        Assert.Equal("in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(1, await UnreportedAsync(game.First));
        game.First.ToDirectory.OnTheWay = null;
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("ended attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The player closed the client with the ticket in hand.
    [PostgresIntegrationFact]
    public async Task AJoinThatNeverFinishedIsSettledAfterAMinute()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("closed");
        var character = await game.CreateCharacterAsync(account, game.First, "Closed");
        var ticket = await game.JoinAsync(account, game.First, character);
        Assert.Equal(0, await game.Plays.SweepAsync(CancellationToken.None));
        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '61 seconds';");

        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
        game.First.FromDirectory.Fault = LineFault.LosesTheAnswer;
        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
        game.First.FromDirectory.Fault = LineFault.None;
        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));

        Assert.Equal("ended attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal("invalid_ticket", (await game.First.ConsumeAsync(ticket.Value!)).Error!.Code);
        Assert.Equal(0, await game.Plays.SweepAsync(CancellationToken.None));
        await AssertBothSidesAgreeAsync(game);
    }

    // Something in the group holds the account of the play that is first in line. The others are
    // settled in the same round, and that one in the next.
    [PostgresIntegrationFact]
    public async Task APlayThatCannotBeSettledDoesNotKeepTheOthers()
    {
        await using var game = await SplitGameService.CreateAsync();
        var stuck = await game.RegisterAsync("stuck");
        await game.JoinAsync(stuck, game.First, await game.CreateCharacterAsync(stuck, game.First, "Stuck"));
        var other = await game.RegisterAsync("other");
        await game.JoinAsync(other, game.First, await game.CreateCharacterAsync(other, game.First, "Other"));
        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '61 seconds';");

        await using (var held = await HeldRowLock.BeginAsync(game.First.Context))
        {
            await held.ExecuteAsync(
                $"select 1 from simulation_accounts where account_id = '{stuck.AccountId}' for update;");
            Assert.Equal(2, await game.Plays.SweepAsync(CancellationToken.None));
            Assert.Equal("open attempt 1, ended attempt 1", await DirectoryPlaysAsync(game));
        }

        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));
        Assert.Equal("ended attempt 1, ended attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // Otherwise the directory hears nothing about the plays that the group did settle.
    [Fact]
    public void ABatchOfPlaysIsAnsweredWithinItsCall()
    {
        Assert.True(
            GroupCalls.Settle.TimeLimit > SimulationPlays.SettleBatchTime + SimulationPlays.SettleTimeInBatch);
        Assert.True(GroupCalls.Settle.TimeLimit > SimulationPlays.SettleTime);
    }

    // The directory has not heard that the character is in the World, and the sweep asks before the
    // report comes.
    [PostgresIntegrationFact]
    public async Task ASweepNeverEndsAPlayThatBegan()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("began");
        var character = await game.CreateCharacterAsync(account, game.First, "Began");
        var ticket = await game.JoinAsync(account, game.First, character);
        var session = await game.First.ConsumeAsync(ticket.Value!);
        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '1 hour';");

        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));

        Assert.Equal("in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal("live", await JoinedPlayers.StateAsync(game.First.Context, session.Value!.SimulationSessionId));
    }

    // Two clients of one account join at once, each with a character. The later join ends the play
    // that the earlier one just opened, so the earlier one gives up instead of ending the later's.
    [PostgresIntegrationFact]
    public async Task AJoinThatAnotherOneOvertookGivesUp()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("overtaken");
        var first = await game.CreateCharacterAsync(account, game.First, "Overtaken");
        var second = await game.CreateCharacterAsync(account, game.Second, "Overtaking");
        ServiceResult<JoinShardResponse>? later = null;
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupPlays.JoinAsync))
            {
                later = await game.JoinAsync(account, game.Second, second);
            }
        };

        var earlier = await game.JoinAsync(account, game.First, first);

        Assert.Equal("account_character_already_active", earlier.Error!.Code);
        Assert.Single(game.First.FromDirectory.Calls, call => call.Method == nameof(IGroupPlays.JoinAsync));
        var session = await game.Second.ConsumeAsync(later!.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await game.Second.Context.ReportPlaysAsync();
        await AssertBothSidesAgreeAsync(game);
    }

    // The same on one Shard: the order of the earlier join arrives after the later one got its ticket.
    [PostgresIntegrationFact]
    public async Task AnOvertakenOrderLeavesTheTicketOfTheLaterJoinAlone()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("sameshard");
        var first = await game.CreateCharacterAsync(account, game.First, "Heldback");
        var second = await game.CreateCharacterAsync(account, game.First, "Comesafter");
        ServiceResult<JoinShardResponse>? later = null;
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupPlays.JoinAsync))
            {
                game.First.FromDirectory.OnTheWay = null;
                later = await game.JoinAsync(account, game.First, second);
            }
        };

        var earlier = await game.JoinAsync(account, game.First, first);

        Assert.Equal("account_character_already_active", earlier.Error!.Code);
        var session = await game.First.ConsumeAsync(later!.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await game.First.Context.ReportPlaysAsync();
        await AssertBothSidesAgreeAsync(game);
    }

    // The sweep read the play, and before the group hears of it the player joins again.
    [PostgresIntegrationFact]
    public async Task ASweepLeavesAJoinThatCameMeanwhileAlone()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("meanwhile");
        var character = await game.CreateCharacterAsync(account, game.First, "Meanwhile");
        await game.JoinAsync(account, game.First, character);
        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '61 seconds';");
        ServiceResult<JoinShardResponse>? ticket = null;
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupPlays.SettleAsync))
            {
                ticket = await game.JoinAsync(account, game.First, character);
            }
        };

        Assert.Equal(1, await game.Plays.SweepAsync(CancellationToken.None));

        Assert.Equal("open attempt 2", await DirectoryPlaysAsync(game));
        var session = await game.First.ConsumeAsync(ticket!.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("in world attempt 2", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The directory's database went back to before the last join, so it asks about an older one. It
    // learns the number of the last and settles the play in its next round.
    [PostgresIntegrationFact]
    public async Task ADirectoryThatMissesAJoinStillSettlesThePlay()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("missed");
        var character = await game.CreateCharacterAsync(account, game.First, "Missed");
        await game.JoinAsync(account, game.First, character);
        await game.JoinAsync(account, game.First, character);
        await game.Directory.ExecuteAsync(
            "update account_plays set attempt = 1, attempted_at = attempted_at - interval '61 seconds';");

        await game.Plays.SweepAsync(CancellationToken.None);
        Assert.Equal("open attempt 2", await DirectoryPlaysAsync(game));
        await game.Plays.SweepAsync(CancellationToken.None);

        Assert.Equal("ended attempt 2", await DirectoryPlaysAsync(game));
        Assert.Equal(0, await PendingTicketsAsync(game.First));
    }

    // Whoever has the token of a login could otherwise hold it for ever without a character in the
    // World.
    [PostgresIntegrationFact]
    public async Task JoinsWithALoginWhoseTimeRanOutDoNotKeepItAlive()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("ranout");
        var character = await game.CreateCharacterAsync(account, game.First, "Ranout");
        await game.JoinAsync(account, game.First, character);
        await game.Directory.ExecuteAsync(
            """
            update account_sessions set expires_at = now() - interval '1 second';
            update account_plays set attempted_at = attempted_at - interval '61 seconds';
            """);

        var again = await game.JoinAsync(account, game.First, character);
        Assert.Equal(AccountSessionErrorCode.InvalidToken, again.Error!.Code);
        await game.Plays.SweepAsync(CancellationToken.None);

        Assert.Equal("ended attempt 2", await DirectoryPlaysAsync(game));
        again = await game.JoinAsync(account, game.First, character);
        Assert.Equal(AccountSessionErrorCode.InvalidToken, again.Error!.Code);
        Assert.Equal("ended attempt 2", await DirectoryPlaysAsync(game));
    }

    // The refusal of another join of the player forgets the play while this one goes on with it.
    [PostgresIntegrationFact]
    public async Task AJoinWhosePlayIsForgottenMeanwhileOpensAnother()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("forgotten");
        var character = await game.CreateCharacterAsync(account, game.First, "Forgotten");
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        await game.JoinAsync(account, game.First, character);
        game.First.FromDirectory.Fault = LineFault.None;
        await using var refusal = await HeldRowLock.BeginAsync(game.Directory);
        await refusal.ExecuteAsync("delete from account_plays;");

        var joining = game.JoinAsync(account, game.First, character);
        await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(game.Directory));
        await refusal.CommitAsync();

        Assert.True((await joining).Succeeded, (await joining).Error?.Message);
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
    }

    // One character of the account is in the World of the first group. The group alone says when it
    // left, and the join asks it when its report is late.
    [PostgresIntegrationFact]
    public async Task ACharacterInAnotherGroupIsInTheWayUntilItLeft()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("away");
        var first = await game.CreateCharacterAsync(account, game.First, "Awayone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Awaytwo");
        var session = await game.EnterAsync(account, game.First, first);

        var early = await game.JoinAsync(account, game.Second, second);
        Assert.Equal("account_character_already_active", early.Error!.Code);
        Assert.Equal("live", await JoinedPlayers.StateAsync(game.First.Context, session.SimulationSessionId));

        await game.First.ReleaseAsync(session);
        await game.EnterAsync(account, game.Second, second);

        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await game.First.Context.ReportPlaysAsync();
        await AssertBothSidesAgreeAsync(game);
    }

    // The line to the first group breaks while a character of the account is there. Its other
    // character plays once the first group cannot have the player any more, and when the line is
    // back the character that was left behind goes home. It cannot join before that.
    [PostgresIntegrationFact]
    public async Task TheAccountGoesOnWithoutAGroupThatIsSilentForLongerThanItsLease()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("silent");
        var first = await game.CreateCharacterAsync(account, game.First, "Silentone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Silenttwo");
        var left = await game.EnterAsync(account, game.First, first);
        await CollectNotesAsync(game.First);
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        game.First.ToDirectory.Fault = LineFault.LosesTheRequest;

        Assert.Equal(PlayService.OtherCharacterUnavailableCode, (await game.JoinAsync(account, game.Second, second)).Error!.Code);
        await game.Directory.ExecuteAsync("update shard_group_contacts set heard_at = heard_at - interval '79 seconds';");
        Assert.Equal(PlayService.OtherCharacterUnavailableCode, (await game.JoinAsync(account, game.Second, second)).Error!.Code);
        await game.Directory.ExecuteAsync("update shard_group_contacts set heard_at = heard_at - interval '2 seconds';");
        var played = await game.EnterAsync(account, game.Second, second);

        Assert.Equal("left behind in world attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal("account_character_already_active", (await game.JoinAsync(account, game.First, first)).Error!.Code);
        await game.Second.ReleaseAsync(played);
        Assert.Equal(PlayService.ShardGroupUnavailableCode, (await game.JoinAsync(account, game.First, first)).Error!.Code);
        await game.EnterAsync(account, game.Second, second);
        await game.Plays.SweepAsync(CancellationToken.None);
        Assert.Equal("left behind in world attempt 2, ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));

        game.First.FromDirectory.Fault = LineFault.None;
        game.First.ToDirectory.Fault = LineFault.None;
        await game.Plays.SweepAsync(CancellationToken.None);
        Assert.Equal(AccountSessionRevocationReason.SessionReplaced, await game.First.Context.ExecuteScalarStringAsync(
            "select account_session_end_reason from character_simulation_sessions where released_at is null;"));
        await game.First.ReleaseAsync(left);
        await game.First.Context.ReportPlaysAsync();

        Assert.Equal("left behind ended attempt 2, ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(0, await game.Plays.SweepAsync(CancellationToken.None));
        await AssertBothSidesAgreeAsync(game);
    }

    // The group kept a place for the character and fell silent. The character still lives at home, so it
    // plays there at once. The old place never keeps it in the group when it has come there after all.
    [PostgresIntegrationFact]
    public async Task ACharacterPlaysAtHomeWhenTheGroupThatItChoseIsSilent()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("turns");
        var character = await game.CreateCharacterAsync(account, game.First, "Turns");
        game.Second.FromDirectory.Fault = LineFault.LosesTheAnswer;
        Assert.Equal(PlayService.ShardGroupUnavailableCode, (await game.JoinAsync(account, game.Second, character)).Error!.Code);
        game.Second.FromDirectory.Fault = LineFault.LosesTheRequest;

        var session = await game.EnterAsync(account, game.First, character);

        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await game.First.ReleaseAsync(session);
        await game.First.Context.ReportPlaysAsync();
        game.Second.FromDirectory.Fault = LineFault.None;
        await game.Second.Context.ExecuteAsync(
            "update simulation_plays set reserved_until = reserved_until - interval '71 seconds' where reserved_until is not null;");
        await game.Second.ReleaseAsync(await game.EnterAsync(account, game.Second, character));
        await game.Second.Context.ReportPlaysAsync();
        await game.EnterAsync(account, game.First, character);
    }

    // The first join is about to move the character when its group does not answer another join of the
    // player, which ends the play of the first one. That one must not go on with it: the group never
    // heard of the end, and would give it a ticket.
    [PostgresIntegrationFact]
    public Task AJoinThatOneToTheSameSilentGroupReplacedGetsNoTicket() => ReplaceInASilentGroupAsync(toTheSameGroup: true);

    [PostgresIntegrationFact]
    public Task AJoinThatOneHomeFromASilentGroupReplacedGetsNoTicket() => ReplaceInASilentGroupAsync(toTheSameGroup: false);

    private static async Task ReplaceInASilentGroupAsync(bool toTheSameGroup)
    {
        const string otherShard = "second-shard-2";
        await using var game = await SplitGameService.CreateAsync();
        await game.Second.Context.AddShardAsync(otherShard);
        await game.Second.Context.ReportShardsAsync();
        var account = await game.RegisterAsync("hasty");
        var character = await game.CreateCharacterAsync(account, game.First, "Hasty");
        var group = toTheSameGroup ? game.Second : game.First;
        ServiceResult<JoinShardResponse>? later = null;
        game.Second.FromDirectory.Choose = call =>
            call.Method == nameof(IGroupPlays.SettleAsync) ? LineFault.LosesTheRequest : null;
        game.Second.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.CheckAsync))
            {
                game.Second.FromDirectory.OnTheWay = null;
                later = await game.JoinAsync(account, group, character, toTheSameGroup ? otherShard : null);
            }
        };

        var earlier = await game.JoinAsync(account, game.Second, character);

        game.Second.FromDirectory.Choose = null;
        Assert.Equal("account_character_already_active", earlier.Error!.Code);
        Assert.True(later!.Succeeded, later.Error?.Message);
        Assert.Equal("ended attempt 1, open attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(1, await group.Context.ExecuteScalarIntAsync(
            "select count(*) from simulation_join_tickets where consumed_at is null;"));
    }

    // The package is on its way to the silent group, which may have the character already.
    [PostgresIntegrationFact]
    public async Task ACharacterOnItsWayToASilentGroupWaitsForIt()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("between");
        var character = await game.CreateCharacterAsync(account, game.First, "Between");
        game.Second.FromDirectory.Choose = call =>
            call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheAnswer : null;
        Assert.Equal(PlayService.CharacterUnavailableCode, (await game.JoinAsync(account, game.Second, character)).Error!.Code);
        game.Second.FromDirectory.Choose = null;
        game.Second.FromDirectory.Fault = LineFault.LosesTheRequest;

        Assert.Equal(PlayService.CharacterUnavailableCode, (await game.JoinAsync(account, game.First, character)).Error!.Code);

        game.Second.FromDirectory.Fault = LineFault.None;
        await game.EnterAsync(account, game.First, character);
    }

    // The group has a play that the directory does not know, and the directory takes it over.
    [PostgresIntegrationFact]
    public async Task APlayThatBeganWithoutTheDirectoryIsTakenOver()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("older");
        var character = await game.CreateCharacterAsync(account, game.First, "Older");
        var session = await EnterWithoutTheDirectoryAsync(game, account, game.First, character);

        // The player reconnects before the group reported the play. The one that the directory
        // opened for that is over.
        var again = await game.EnterAsync(account, game.First, character);

        Assert.True(again.IsReconnect);
        Assert.Equal(session.SimulationSessionId, again.SimulationSessionId);
        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The account plays in the second group, so the character that only the first group knew of goes
    // home.
    [PostgresIntegrationFact]
    public async Task APlayThatBeganWithoutTheDirectoryYieldsToTheOneThatTheAccountHas()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("yields");
        var first = await game.CreateCharacterAsync(account, game.First, "Yieldsone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Yieldstwo");
        var unknown = await EnterWithoutTheDirectoryAsync(game, account, game.First, first);
        var played = await game.EnterAsync(account, game.Second, second);

        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("in world attempt 1, left behind in world attempt 0", await DirectoryPlaysAsync(game));
        await game.Plays.SweepAsync(CancellationToken.None);

        Assert.Equal(AccountSessionRevocationReason.SessionReplaced, await game.First.Context.ExecuteScalarStringAsync(
            "select account_session_end_reason from character_simulation_sessions where released_at is null;"));
        Assert.Null(await game.Second.Context.ExecuteScalarStringAsync(
            "select account_session_end_reason from character_simulation_sessions where released_at is null;"));
        await game.First.ReleaseAsync(unknown);
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("live", await JoinedPlayers.StateAsync(game.Second.Context, played.SimulationSessionId));
        await AssertBothSidesAgreeAsync(game);
    }

    // The player comes back to the character that was left behind while the directory sends it home.
    [PostgresIntegrationFact]
    public async Task ALateDisconnectLeavesAPlayerWhoCameBackAlone()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("cameback");
        var first = await game.CreateCharacterAsync(account, game.First, "Camebackone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Camebacktwo");
        await EnterWithoutTheDirectoryAsync(game, account, game.First, first);
        var played = await game.EnterAsync(account, game.Second, second);
        await game.First.Context.ReportPlaysAsync();
        await game.Second.ReleaseAsync(played);
        await game.Second.Context.ReportPlaysAsync();
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupPlays.DisconnectAsync))
            {
                await game.EnterAsync(account, game.First, first);
            }
        };

        await game.Plays.SweepAsync(CancellationToken.None);

        Assert.Null(await game.First.Context.ExecuteScalarStringAsync(
            "select account_session_end_reason from character_simulation_sessions where released_at is null;"));
        Assert.Equal("ended attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The account's other play is a join that never finished, in a group that does not answer right
    // now. The character that really is in the World must not go home for it.
    [PostgresIntegrationFact]
    public async Task APlayThatBeganWithoutTheDirectoryWaitsWhileAnotherIsUncertain()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("uncertain");
        var first = await game.CreateCharacterAsync(account, game.First, "Uncertainone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Uncertaintwo");
        await EnterWithoutTheDirectoryAsync(game, account, game.First, first);
        await CollectNotesAsync(game.Second);
        game.Second.FromDirectory.Fault = LineFault.LosesTheRequest;
        await game.JoinAsync(account, game.Second, second);

        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));
        Assert.Equal(1, await UnreportedAsync(game.First));
        game.Second.FromDirectory.Fault = LineFault.None;
        await game.First.Context.ReportPlaysAsync();

        Assert.Equal("ended attempt 1, in world attempt 0", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // The same while the other group takes the request and says nothing. The report comes back in
    // time with what the directory could take, and once the group was silent for longer than its
    // lease the account goes on without it.
    [PostgresIntegrationFact]
    public async Task AGroupThatHangsKeepsNoReportOfAnotherOne()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("hangs");
        var first = await game.CreateCharacterAsync(account, game.First, "Hangsone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Hangstwo");
        await EnterWithoutTheDirectoryAsync(game, account, game.First, first);
        await CollectNotesAsync(game.Second);
        await game.JoinAsync(account, game.Second, second);
        var other = await game.RegisterAsync("beside");
        var beside = await game.CreateCharacterAsync(other, game.First, "Beside");
        game.Second.FromDirectory.OnTheWay = call => call.Method == nameof(IGroupPlays.SettleAsync)
            ? Task.Delay(Timeout.Infinite, call.Arguments.OfType<CancellationToken>().Single())
            : Task.CompletedTask;

        // Both plays of the first group go in the report that this ends with.
        await game.EnterAsync(other, game.First, beside);
        Assert.Equal(1, await UnreportedAsync(game.First));
        Assert.Equal("open attempt 1, in world attempt 1", await DirectoryPlaysAsync(game));

        await game.Directory.ExecuteAsync("update shard_group_contacts set heard_at = heard_at - interval '81 seconds';");
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal(0, await UnreportedAsync(game.First));
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync(
            $"select count(*) from account_plays where group_id = '{game.Second.Id}' and left_behind_at is not null;"));
    }

    // How long a silent group may still have its player is what the group itself said of its lease. A
    // group that never said it keeps its player.
    [PostgresIntegrationFact]
    public async Task ASilentGroupKeepsItsPlayerForTheLeaseThatItReported()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("leased");
        var first = await game.CreateCharacterAsync(account, game.First, "Leasedone");
        var second = await game.CreateCharacterAsync(account, game.Second, "Leasedtwo");
        await game.EnterAsync(account, game.First, first);
        await CollectNotesAsync(game.First);
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;
        await game.Directory.ExecuteAsync("update shard_group_contacts set heard_at = heard_at - interval '81 seconds';");

        await SetLeaseAsync("delete from shard_group_reports where group_id = 'group-1';");
        await game.First.Context.ReportShardsAsync();
        await SetLeaseAsync("update shard_group_reports set session_lease_seconds = 300 where group_id = 'group-1';");
        await game.First.Context.ReportShardsAsync();
        await game.EnterAsync(account, game.Second, second);

        async Task SetLeaseAsync(string sql)
        {
            await game.Directory.ExecuteAsync(sql);
            var waits = await game.JoinAsync(account, game.Second, second);
            Assert.Equal(PlayService.OtherCharacterUnavailableCode, waits.Error!.Code);
        }
    }

    // A group that says it has somebody else's character neither blocks its player nor hears of the
    // account, whether the play is new or the directory gave it to the other group.
    [PostgresIntegrationFact]
    public async Task AGroupCannotReportAPlayOfACharacterThatLivesElsewhere()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("elsewhere");
        var character = await game.CreateCharacterAsync(account, game.First, "Elsewhere");
        var directory = game.Second.Context.Services.GetRequiredService<IDirectoryPlays>();

        await ReportAsync(Guid.NewGuid(), PlayState.InWorld);
        await ReportAsync(Guid.NewGuid(), PlayState.Ended);
        Assert.Equal("", await DirectoryPlaysAsync(game));
        Assert.Empty(await game.Second.Context.Services.GetRequiredService<IAccountDirectory>()
            .ReadFactsAsync(game.Second.Id, [account.AccountId], CancellationToken.None));

        await game.EnterAsync(account, game.First, character);
        var played = await DirectoryPlaysAsync(game);
        var playId = Guid.Parse((await game.Directory.ExecuteScalarStringAsync("select id::text from account_plays;"))!);
        await ReportAsync(playId, PlayState.InWorld);
        await ReportAsync(playId, PlayState.Ended);
        Assert.Equal(played, await DirectoryPlaysAsync(game));

        Task ReportAsync(Guid id, PlayState state) => directory.ReportAsync(
            game.Second.Id,
            [new PlayReport(new PlayKey(id, account.AccountId, character, game.Second.ShardId), state, Attempt: 9)],
            CancellationToken.None);
    }

    // The directory does not know yet where such a character will live. So it takes nothing, and does
    // not ask about the account's other plays either, but the group is not told that it is settled.
    [PostgresIntegrationFact]
    public async Task AReportOfACharacterWithoutAHomeComesAgain()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("homeless");
        var character = await game.CreateCharacterAsync(account, game.First, "Homeless");
        var other = await game.CreateCharacterAsync(account, game.First, "Athome");
        await game.Directory.ExecuteAsync(
            $"update account_characters set home_group = null, home_number = 0 where id = '{character}';");
        Assert.True((await game.JoinAsync(account, game.First, other)).Succeeded);
        var directory = game.First.Context.Services.GetRequiredService<IDirectoryPlays>();
        var report = new PlayReport(
            new PlayKey(Guid.NewGuid(), account.AccountId, character, game.First.ShardId), PlayState.InWorld, Attempt: 1);

        Assert.Empty(await directory.ReportAsync(
            game.First.Id, [report, report with { Play = report.Play with { PlayId = Guid.NewGuid() }, State = PlayState.Ended }],
            CancellationToken.None));
        Assert.Equal("open attempt 1", await DirectoryPlaysAsync(game));

        await game.Directory.ExecuteAsync(
            $"update account_characters set home_group = '{game.First.Id}', home_number = 1 where id = '{character}';");
        Assert.Equal([report.Play.PlayId], await directory.ReportAsync(game.First.Id, [report], CancellationToken.None));
    }

    // Otherwise a group that hangs costs another one the whole answer.
    [Fact]
    public void AReportIsAnsweredWithinItsCallWhenAnotherGroupHangs()
    {
        Assert.True(AccountPlays.AdoptionTime > AccountPlays.AdoptionAnswerTime);
        Assert.True(DirectoryCalls.ReportPlays.TimeLimit >= AccountPlays.AdoptionTime + TimeSpan.FromSeconds(5));
    }

    // The directory is storing that the play began when it hears that the play ended.
    [PostgresIntegrationFact]
    public async Task AnEndThatMeetsTheBeginningIsReportedAgain()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("meets");
        var character = await game.CreateCharacterAsync(account, game.First, "Meets");
        var session = await EnterWithoutTheDirectoryAsync(game, account, game.First, character);
        var playId = await game.First.Context.ExecuteScalarStringAsync("select id::text from simulation_plays;");
        await using var beginning = await HeldRowLock.BeginAsync(game.Directory);
        await beginning.ExecuteAsync(
            $"""
            insert into account_plays (id, account_id, character_id, group_id, shard_id, attempt, started_at)
            values ('{playId}', '{account.AccountId}', '{character}', '{game.First.Id}', '{game.First.ShardId}', 0, now());
            """);
        await game.First.ReleaseAsync(session);

        var ending = game.First.Context.ReportPlaysAsync();
        await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(game.Directory));
        await beginning.CommitAsync();
        await ending;

        Assert.Equal("in world attempt 0", await DirectoryPlaysAsync(game));
        Assert.Equal(1, await UnreportedAsync(game.First));
        await game.First.Context.ReportPlaysAsync();
        Assert.Equal("ended attempt 0", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // Nobody releases the session of a worker that is gone, so the group does when its lease ends.
    [PostgresIntegrationFact]
    public async Task ThePlayOfAWorkerThatIsGoneEndsWithItsLease()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("gone");
        var character = await game.CreateCharacterAsync(account, game.First, "Gone");
        await game.EnterAsync(account, game.First, character);
        var sessions = game.First.Context.SimulationSessionService;
        Assert.Equal(0, await sessions.ReleaseExpiredAsync(CancellationToken.None));

        await game.First.Context.ExpireSessionLeasesAsync();
        Assert.Equal(1, await sessions.ReleaseExpiredAsync(CancellationToken.None));
        await game.First.Context.ReportPlaysAsync();

        Assert.Equal("ended attempt 1", await DirectoryPlaysAsync(game));
        await AssertBothSidesAgreeAsync(game);
    }

    // Two GameService processes of the group report the same plays at the same time.
    [PostgresIntegrationFact]
    public async Task TwoProcessesThatReportTheSamePlaysTellTheDirectoryOnce()
    {
        await using var game = await SplitGameService.CreateAsync();
        for (var player = 0; player < 5; player++)
        {
            var account = await game.RegisterAsync($"twice{player}");
            var character = await game.CreateCharacterAsync(account, game.First, $"Twice{(char)('a' + player)}");
            var ticket = await game.JoinAsync(account, game.First, character);
            Assert.True((await game.First.ConsumeAsync(ticket.Value!)).Succeeded);
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => game.First.Context.ReportPlaysAsync()));

        Assert.Equal(5, await game.Directory.ExecuteScalarIntAsync("select count(*) from account_plays where started_at is not null;"));
        await game.First.Context.ReportPlaysAsync();
        await AssertBothSidesAgreeAsync(game);
    }

    // Everything of several accounts at once, on lines that lose every fourth call or answer. An
    // account never has two characters in the World, and once the lines work both sides agree.
    [PostgresIntegrationFact]
    public async Task AnyOrderOfLossesLeavesOnePlayPerAccount()
    {
        const int accounts = 6;
        const int steps = 60;
        await using var game = await SplitGameService.CreateAsync();
        var players = new List<RandomPlayer>();
        for (var index = 0; index < accounts; index++)
        {
            players.Add(await CreateRandomPlayerAsync(game, $"random{(char)('a' + index)}"));
        }

        foreach (var line in game.Groups.SelectMany(group => new[] { group.FromDirectory, group.ToDirectory }))
        {
            line.Choose = _ => Random.Shared.Next(8) switch
            {
                0 => LineFault.LosesTheRequest,
                1 => LineFault.LosesTheAnswer,
                _ => LineFault.None
            };
        }

        using var stop = new CancellationTokenSource();
        var rounds = Task.WhenAll(game.Groups.Select(group => RoundsAsync(game, group, stop.Token)));
        await Task.WhenAll(players.Select(player => PlayAtRandomAsync(game, player, steps)));
        await stop.CancelAsync();
        await rounds;

        foreach (var line in game.Groups.SelectMany(group => new[] { group.FromDirectory, group.ToDirectory }))
        {
            line.Choose = null;
        }

        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '1 hour';");
        await game.Plays.SweepAsync(CancellationToken.None);
        foreach (var group in game.Groups)
        {
            await CollectNotesAsync(group);
            await group.Context.ReportPlaysAsync();
        }

        await AssertBothSidesAgreeAsync(game);
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync(
            "select count(*) from account_plays where ended_at is null and started_at is null;"));
        Assert.True(await game.Directory.ExecuteScalarIntAsync(
            "select count(*) from account_plays where started_at is not null;") > accounts);
    }

    // An account with a character in each group.
    private sealed record RandomPlayer(
        string Name,
        AuthenticatedAccount Account,
        (SplitShardGroup Group, Guid Id)[] Characters);

    private static async Task<RandomPlayer> CreateRandomPlayerAsync(SplitGameService game, string name)
    {
        var account = await game.RegisterAsync(name);
        return new RandomPlayer(
            name,
            account,
            [
                (game.First, await game.CreateCharacterAsync(account, game.First, $"{name}one")),
                (game.Second, await game.CreateCharacterAsync(account, game.Second, $"{name}two"))
            ]);
    }

    private static async Task PlayAtRandomAsync(SplitGameService game, RandomPlayer player, int steps)
    {
        var (name, account, characters) = player;
        var tickets = new List<(SplitShardGroup Group, JoinShardResponse Ticket)>();
        var sessions = new List<(SplitShardGroup Group, ConsumedSimulationJoinTicketResponse Session)>();
        for (var step = 0; step < steps; step++)
        {
            switch (Random.Shared.Next(8))
            {
                case 0:
                    account = await game.LogInAsync(name);
                    break;
                case < 4:
                    var character = characters[Random.Shared.Next(2)];
                    if ((await game.JoinAsync(account, character.Group, character.Id)).Value is { } ticket)
                    {
                        tickets.Add((character.Group, ticket));
                    }

                    break;
                case < 6 when tickets.Count > 0:
                    // Mostly the last ticket, and sometimes any other that the player ever got.
                    var used = tickets[Random.Shared.Next(4) == 0 ? Random.Shared.Next(tickets.Count) : ^1];
                    if ((await used.Group.ConsumeAsync(used.Ticket)).Value is { } session)
                    {
                        sessions.RemoveAll(known => known.Session.SimulationSessionId == session.SimulationSessionId);
                        sessions.Add((used.Group, session));
                    }

                    break;
                case >= 6 when sessions.Count > 0:
                    var (group, left) = sessions[^1];
                    sessions.RemoveAt(sessions.Count - 1);
                    await group.ReleaseAsync(left);
                    break;
            }

            Assert.True(sessions.Count <= 1, "The account has two characters in the World.");
        }
    }

    // What the background services of the group and the directory do, without their pauses.
    private static async Task RoundsAsync(SplitGameService game, SplitShardGroup group, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var round in new[]
            {
                () => group.Context.ReportPlaysAsync(),
                () => CollectNotesAsync(group),
                () => game.Plays.SweepAsync(CancellationToken.None)
            })
            {
                try
                {
                    await round();
                }
                catch (Exception exception) when (exception is ShardGroupUnavailableException or ServiceUnavailableException)
                {
                }
            }

            await Task.Delay(20, CancellationToken.None);
        }
    }

    private static Task CollectNotesAsync(SplitShardGroup group)
    {
        return group.Context.Services.GetRequiredService<DirectoryNoteInbox>().CollectAsync(CancellationToken.None);
    }

    // Enters while the directory forgets the play, as when its database goes back in time. The play has
    // the attempt of one that began before the directory led them.
    private static async Task<ConsumedSimulationJoinTicketResponse> EnterWithoutTheDirectoryAsync(
        SplitGameService game,
        AuthenticatedAccount account,
        SplitShardGroup group,
        Guid characterId)
    {
        var ticket = await game.JoinAsync(account, group, characterId);
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        await group.Context.ExecuteAsync(
            $"""
            update simulation_plays set attempt = 0
            where id = (select play_id from simulation_join_tickets where id = '{ticket.Value!.JoinTicketId}');
            """);
        await game.Directory.ExecuteAsync($"delete from account_plays where account_id = '{account.AccountId}';");
        var session = await group.ConsumeAsync(ticket.Value);
        Assert.True(session.Succeeded, session.Error?.Message);
        return session.Value!;
    }

    // Every play of the directory in the order in which they were opened.
    private static async Task<string> DirectoryPlaysAsync(SplitGameService game)
    {
        return await game.Directory.ExecuteScalarStringAsync(
            """
            select coalesce(string_agg(
                case when left_behind_at is null then '' else 'left behind ' end
                    || case when ended_at is not null then 'ended' when started_at is not null then 'in world' else 'open' end
                    || ' attempt ' || attempt,
                ', ' order by opened_at), '')
            from account_plays;
            """) ?? string.Empty;
    }

    private static Task<int> PendingTicketsAsync(SplitShardGroup group)
    {
        return group.Context.ExecuteScalarIntAsync("select count(*) from simulation_join_tickets where consumed_at is null;");
    }

    private static Task<int> UnreportedAsync(SplitShardGroup group)
    {
        return group.Context.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;");
    }

    // Each open play in the World is known to both sides as the same, no group has one that the
    // directory does not know, and nothing waits.
    // A session whose login is over waits for a newer login. The directory already has that one from
    // the moment it asked for a ticket, so the two sides may name different logins until it is used.
    private static async Task AssertBothSidesAgreeAsync(SplitGameService game)
    {
        foreach (var group in game.Groups)
        {
            const string columns = "string_agg(concat_ws(' ', id, account_id, character_id, shard_id, login), ', ' order by id)";
            const string playing = "play.started_at is not null and play.ended_at is null";
            const string sessions = "simulation_plays play join character_simulation_sessions session on session.play_id = play.id and session.released_at is null";
            var waiting = await group.Context.ExecuteScalarStringAsync(
                $"select '{{' || coalesce(string_agg(play.id::text, ','), '') || '}}' from {sessions} where {playing} and session.account_session_ended_at is not null;");
            var inWorld = await group.Context.ExecuteScalarStringAsync(
                $"""
                select {columns}
                from (
                    select play.id, play.account_id, play.character_id, play.shard_id,
                           case when session.account_session_ended_at is null then session.account_session_id end as login
                    from {sessions}
                    where {playing}
                ) stands;
                """);
            Assert.Equal(inWorld, await game.Directory.ExecuteScalarStringAsync(
                $"""
                select {columns}
                from (
                    select play.id, play.account_id, play.character_id, play.shard_id,
                           case when play.id <> all('{waiting}'::uuid[]) then play.account_session_id end as login
                    from account_plays play
                    where play.group_id = '{group.Id}' and {playing}
                ) stands;
                """));
            Assert.Equal(0, await group.Context.ExecuteScalarIntAsync(
                """
                select count(*)
                from character_simulation_sessions session
                left join simulation_plays play on play.id = session.play_id
                where session.released_at is null and (play.id is null or play.ended_at is not null or play.started_at is null);
                """));
            Assert.Equal(0, await UnreportedAsync(group));
        }
    }
}
