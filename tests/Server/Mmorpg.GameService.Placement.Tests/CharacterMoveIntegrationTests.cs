using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// How a character moves between two Shard Groups, with a database for the directory and one for each
// group, as docs/GAME_SERVICE_MODULES.md describes under Moves. A call that is lost stands for a
// process that stopped before it, and a lost answer for one that stopped after the other side had
// committed. Every test compares everything that the characters have before and after.
public sealed class CharacterMoveIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task AJoinInAnotherGroupBringsEverythingAlong()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "traveler");
        var before = await MovingHeroes.InventoryAsync(game);

        var session = await game.EnterAsync(account, game.Second, hero);
        await game.Second.ReleaseAsync(session);
        await game.Second.Context.ReportPlaysAsync();

        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);

        // The items know that they moved, and both histories say so.
        Assert.Equal("1 1", await game.Second.Context.ExecuteScalarStringAsync(
            "select min(move_count) || ' ' || max(move_count) from item_instances;"));
        Assert.Equal("transfer_out 12345", await LastEntryAsync(game.First, "-delta"));
        Assert.Equal("transfer_in 12345", await LastEntryAsync(game.Second, "delta"));
        const string changes = """
            select string_agg(concat_ws(' ', item_instance_id, coalesce(before_state, after_state)), ', ' order by item_instance_id)
            from item_operation_changes
            where change_kind in ('transfer_out', 'transfer_in');
            """;
        Assert.Equal(
            await game.First.Context.ExecuteScalarStringAsync(changes),
            await game.Second.Context.ExecuteScalarStringAsync(changes));

        // What lay in the corpse still lies there.
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync("select count(*) from corpses where closed_at is null;"));

        // And back, where the character has its old row again.
        await game.EnterAsync(account, game.First, hero);
        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The player reads which of the two does not answer: the Shard, or where the character lives.
    [PostgresIntegrationFact]
    public async Task ACharacterOfASilentGroupWaitsAndTheOthersPlay()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "silent");
        var other = await game.CreateCharacterAsync(account, game.Second, "Silentother");
        game.First.FromDirectory.Fault = LineFault.LosesTheRequest;

        var moving = await game.JoinAsync(account, game.Second, hero);
        Assert.Equal((503, "character_unavailable"), (moving.StatusCode, moving.Error?.Code));
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, other));
        var staying = await game.JoinAsync(account, game.First, hero);
        Assert.Equal((503, "shard_group_unavailable"), (staying.StatusCode, staying.Error?.Code));

        // The join that was not answered stays open there, and keeps both characters out of the other group.
        moving = await game.JoinAsync(account, game.Second, hero);
        var waiting = await game.JoinAsync(account, game.Second, other);
        Assert.Equal((503, "character_unavailable"), (moving.StatusCode, moving.Error?.Code));
        Assert.Equal((503, "account_character_unavailable"), (waiting.StatusCode, waiting.Error?.Code));

        game.First.FromDirectory.Fault = default;
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // No side holds a database connection while the other one works, also when a move goes on after
    // a call that was lost.
    [PostgresIntegrationFact]
    public async Task AMoveNeedsOneConnectionOnEachSide()
    {
        await using var game = await SplitGameService.CreateAsync(withOneConnection: true);
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "single");
        var before = await MovingHeroes.InventoryAsync(game);

        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        var line = MoveFaults.Lose(game, (nameof(IGroupMoves.UnpackAsync), 1, true), LineFault.LosesTheAnswer);
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.Second, hero)).StatusCode);
        line.Choose = null;
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);

        Assert.Equal("group-2 4", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The player tries again after every call that was lost, with a new character each time.
    [PostgresIntegrationFact]
    public async Task AMoveSurvivesTheLossOfEveryCall()
    {
        await using var game = await SplitGameService.CreateAsync();
        foreach (var (step, fault) in MoveFaults.Losses())
        {
            var name = MoveFaults.NameOf(step, fault);
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            var line = MoveFaults.Lose(game, step, fault);

            var lost = await game.JoinAsync(account, game.Second, hero);
            Assert.True(lost.StatusCode == StatusCodes.Status503ServiceUnavailable, $"{name}: {lost.StatusCode}");
            line.Choose = null;
            var session = await game.EnterAsync(account, game.Second, hero);
            await MovingHeroes.LeaveAsync(game.Second, session);

            Assert.Equal($"{name} group-2 2", $"{name} {await MovingHeroes.HomeAsync(game, hero)}");
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The player gives up instead, and the next round of the service finishes the move or puts it
    // back: a character that left arrives, and one that did not stays.
    [PostgresIntegrationFact]
    public async Task AMoveThatNobodyGoesOnWithIsFinishedOrPutBack()
    {
        await using var game = await SplitGameService.CreateAsync();
        foreach (var (step, fault) in MoveFaults.Losses())
        {
            var name = MoveFaults.NameOf(step, fault);
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            var line = MoveFaults.Lose(game, step, fault);
            await game.JoinAsync(account, game.Second, hero);

            await game.Moves.ResumeAsync(CancellationToken.None);
            await MovingHeroes.AgeMovesAsync(game);
            line.Choose = null;
            await game.Moves.ResumeAsync(CancellationToken.None);

            var hasLeft = step.Method == nameof(IGroupMoves.UnpackAsync)
                || (step.Method == nameof(IGroupMoves.SealAsync) && fault == LineFault.LosesTheAnswer)
                || step.Number == 2;
            Assert.Equal(
                $"{name} {(hasLeft ? "group-2 2" : "group-1 1")}", $"{name} {await MovingHeroes.HomeAsync(game, hero)}");
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            await MovingHeroes.AssertAtHomeAsync(game);

            // It can go wherever the player wants afterwards.
            await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Every call comes again after the move, also when the player has played on and gone home since,
    // and when the rows that remember the moves are long gone.
    [PostgresIntegrationFact]
    public async Task CallsThatComeAgainChangeNothing()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "again");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await SendMovesAgainAsync(game);
        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, hero));
        await MovingHeroes.AssertAtHomeAsync(game);

        await new ItemScenarioWorld(game.Second.Context).ExecuteSqlAsync(
            "update item_instances set quantity = 1 where definition_id = 'fixture.potion';");
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await game.Moves.ConfirmAsync(CancellationToken.None);
        var played = await MovingHeroes.InventoryAsync(game);
        await SendMovesAgainAsync(game);
        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(played, await MovingHeroes.InventoryAsync(game));

        await ForgetMovesAsync(game);
        await SendMovesAgainAsync(game);
        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(played, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The order to seal the character was on its way for so long that the move was cancelled.
    [PostgresIntegrationFact]
    public async Task ASealThatComesAfterItsMoveWasCancelledSealsNothing()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "late");
        var before = await MovingHeroes.InventoryAsync(game);
        var line = MoveFaults.Lose(game, MoveFaults.Steps[3], LineFault.LosesTheRequest);
        await game.JoinAsync(account, game.Second, hero);
        line.Choose = null;
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);
        var seal = Assert.Single(line.CallsOf(nameof(IGroupMoves.SealAsync)));

        await seal.SendAgainAsync();
        await ForgetMovesAsync(game);
        await seal.SendAgainAsync();

        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The seal and the cancel of one move arrive at the same moment.
    [PostgresIntegrationFact]
    public async Task ASealAndACancelAtOnceAgree()
    {
        await using var game = await SplitGameService.CreateAsync();
        var other = game.CreateMovesOfAnotherProcess();
        for (var round = 0; round < 10; round++)
        {
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, $"race{(char)('a' + round)}");
            var line = MoveFaults.Lose(game, MoveFaults.Steps[3], LineFault.LosesTheRequest);
            await game.JoinAsync(account, game.Second, hero);
            line.Choose = null;
            var before = await MovingHeroes.InventoryAsync(game);
            await MovingHeroes.AgeMovesAsync(game);

            await Task.WhenAll(
                line.CallsOf(nameof(IGroupMoves.SealAsync))[^1].SendAgainAsync(),
                game.Moves.ResumeAsync(CancellationToken.None),
                other.ResumeAsync(CancellationToken.None));

            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The two groups run different releases, and the target does not know an item of the character.
    [PostgresIntegrationFact]
    public async Task ACharacterThatTheTargetCannotTakeStays()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "newer");
        var before = await MovingHeroes.InventoryAsync(game);
        foreach (var change in new[]
        {
            "update item_definitions set structural_fingerprint = repeat('0', 64) where id = 'fixture.ring';",
            "update item_definitions set is_active = false where id = 'fixture.sword';",
            "update equipment_slots set maximum_quantity = 20 where id = 'ammunition';",
            "update quest_definitions set structural_fingerprint = repeat('0', 64) where id = 'quest.fixture.wolves';"
        })
        {
            await game.Second.Context.ExecuteAsync(change);

            var refused = await game.JoinAsync(account, game.Second, hero);

            Assert.Equal("shard_not_updated", refused.Error?.Code);
            Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where from_group is not null;"));
        Assert.Equal(0, await OpenPlaysAsync(game));
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The target was updated after it had said yes, so the character left and must come back. Every
    // call of the way back is lost in turn.
    [PostgresIntegrationFact]
    public async Task ACharacterThatTheTargetRefusesComesBack()
    {
        await using var game = await SplitGameService.CreateAsync();
        (string Name, string Method, LineFault Fault)[] losses =
        [
            ("back", string.Empty, LineFault.None),
            ("backa", nameof(IGroupMoves.UnpackAsync), LineFault.LosesTheRequest),
            ("backb", nameof(IGroupMoves.UnpackAsync), LineFault.LosesTheAnswer)
        ];
        foreach (var (name, method, fault) in losses)
        {
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            game.Second.FromDirectory.OnTheWay = call => call.Method == nameof(IGroupMoves.UnpackAsync)
                ? game.Second.Context.ExecuteAsync("update item_definitions set is_active = false where id = 'fixture.ring';")
                : Task.CompletedTask;
            var home = game.First.FromDirectory;
            home.Choose = call => call.Method == method ? fault : null;

            var refused = await game.JoinAsync(account, game.Second, hero);

            home.Choose = null;
            game.Second.FromDirectory.OnTheWay = null;
            if (fault == LineFault.None)
            {
                Assert.Equal("shard_not_updated", refused.Error?.Code);
            }
            else
            {
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, refused.StatusCode);
                await MovingHeroes.AgeMovesAsync(game);
                Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
            }

            Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));

            // The refused package never arrives, also when the group knows the item again.
            await game.Second.Context.ExecuteAsync("update item_definitions set is_active = true;");
            await ForgetMovesAsync(game);
            await game.Second.FromDirectory.CallsOf(nameof(IGroupMoves.UnpackAsync))[^1].SendAgainAsync();
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await game.Moves.ConfirmAsync(CancellationToken.None);
        await ForgetMovesAsync(game);
        Assert.Equal(0, await game.First.Context.ExecuteScalarIntAsync("select count(*) from character_departures where content is not null;"));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The home was updated too, so for now the character cannot be anywhere. Nothing is lost while
    // it waits.
    [PostgresIntegrationFact]
    public async Task ACharacterThatNobodyTakesWaitsForItsHome()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "stuck");
        var (other, waiting) = await MovingHeroes.CreateHeroAsync(game, "other");
        var before = await MovingHeroes.InventoryAsync(game);
        game.Second.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.UnpackAsync))
            {
                foreach (var group in game.Groups)
                {
                    await group.Context.ExecuteAsync("update item_definitions set is_active = false where id = 'fixture.ring';");
                }
            }
        };
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.Second, hero)).StatusCode);
        game.Second.FromDirectory.OnTheWay = null;
        await MovingHeroes.AgeMovesAsync(game);
        Assert.Equal(0, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, (await game.JoinAsync(account, game.First, hero)).StatusCode);
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync(
            "select count(*) from character_departures where content is not null and settled_at is null;"));

        // Nobody else is kept waiting.
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(other, game.First, waiting));

        await game.First.Context.ExecuteAsync("update item_definitions set is_active = true;");
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The home got a new release while its character was away. A release that the characters of the
    // group live on with is one that a returning character can live with, and a character that is back
    // already stays when its return is asked for again.
    [PostgresIntegrationFact]
    public async Task AReleaseMeanwhileKeepsNobodyFromComingHome()
    {
        await using var game = await SplitGameService.CreateAsync();
        (string Name, string Release, LineFault Fault)[] releases =
        [
            ("larger", "update equipment_slots set maximum_quantity = 5000 where id = 'ammunition';", LineFault.LosesTheRequest),
            ("fitting", "update equipment_slots set maximum_quantity = 40 where id = 'ammunition';", LineFault.LosesTheRequest),
            ("already", "update item_definitions set is_active = false where id = 'fixture.ring';", LineFault.LosesTheAnswer)
        ];
        foreach (var (name, release, fault) in releases)
        {
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            await SendOnTheWayHomeAsync(game, account, hero, fault);

            await game.First.Context.ExecuteAsync(release);
            await MovingHeroes.AgeMovesAsync(game);
            Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));

            Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await game.First.Context.ExecuteAsync("update item_definitions set is_active = true;");
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A process hangs in the middle of a move that another one finishes. When it goes on, the
    // character has played, moved again and been refused, so it is on its way home with a newer
    // package than the one that the late process still holds.
    [PostgresIntegrationFact]
    public async Task ALateProcessNeverBringsAnOlderPackage()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "older");
        var late = new TaskCompletionSource();
        var hangs = new TaskCompletionSource();
        game.Second.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.UnpackAsync) && hangs.TrySetResult())
            {
                await late.Task;
            }
        };
        var hanging = game.JoinAsync(account, game.Second, hero);
        await hangs.Task;
        await MovingHeroes.AgeMovesAsync(game);
        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));

        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await game.Second.Context.SetCurrencyAsync(hero, 777);
        var before = await MovingHeroes.InventoryAsync(game);
        await SendOnTheWayHomeAsync(game, account, hero, LineFault.LosesTheRequest, game.Second);

        late.SetResult();
        Assert.False((await hanging).Succeeded);
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);

        Assert.Equal("group-2 4", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The same when the target refused the first move, so the late process hears of a refusal.
    [PostgresIntegrationFact]
    public async Task ALateProcessNeverBringsAnOlderPackageAfterARefusal()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "refused");
        var late = new TaskCompletionSource();
        var hangs = new TaskCompletionSource();
        game.Second.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.UnpackAsync) && hangs.TrySetResult())
            {
                await late.Task;
            }
        };
        var hanging = game.JoinAsync(account, game.Second, hero);
        await hangs.Task;
        await game.Second.Context.ExecuteAsync("update item_definitions set is_active = false where id = 'fixture.ring';");
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);
        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
        await game.Second.Context.ExecuteAsync("update item_definitions set is_active = true;");

        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await game.First.Context.SetCurrencyAsync(hero, 777);
        var before = await MovingHeroes.InventoryAsync(game);
        await SendOnTheWayHomeAsync(game, account, hero, LineFault.LosesTheRequest);

        late.SetResult();
        Assert.False((await hanging).Succeeded);
        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);

        Assert.Equal("group-1 5", await MovingHeroes.HomeAsync(game, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The player picks another Shard while the first join is on its way.
    [PostgresIntegrationFact]
    public async Task AJoinThatAnotherOneReplacedSaysSo()
    {
        await using var game = await SplitGameService.CreateAsync();
        foreach (var method in new[] { nameof(IGroupMoves.CheckAsync), nameof(IGroupMoves.UnpackAsync), nameof(IGroupPlays.JoinAsync) })
        {
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, $"picky{method[0]}{method[1]}".ToLowerInvariant());
            var second = false;
            var line = game.Second.FromDirectory;
            var isLast = line.CallsOf(method).Count + (method == nameof(IGroupPlays.JoinAsync) ? 2 : 1);
            line.OnTheWay = async call =>
            {
                if (call.Method == method && !second && line.CallsOf(method).Count == isLast)
                {
                    second = true;
                    await game.JoinAsync(account, game.First, hero);
                }
            };

            var first = await game.JoinAsync(account, game.Second, hero);

            line.OnTheWay = null;
            Assert.True(second, method);
            Assert.Equal(
                $"{method}: Another join of the account came after this one.",
                $"{method}: {first.Error?.Message}");
            await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // More characters than one round reads cannot come home, and the others still do.
    [PostgresIntegrationFact]
    public async Task ManyStuckMovesKeepNobodyElseWaiting()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "behind");
        await SendOnTheWayHomeAsync(game, account, hero, LineFault.LosesTheRequest);
        await game.Directory.ExecuteAsync(
            $"""
            with stuck as (
                insert into account_characters (id, account_id, name, normalized_name, home_group, home_number)
                select gen_random_uuid(), '{account.AccountId}', 'Stuck' || number, 'STUCK' || number, 'group-1', 1
                from generate_series(1, 250) as number
                returning id, name
            )
            insert into character_moves (id, character_id, from_group, from_number, to_group, to_number, package_move_id)
            select ('00000000-0000-4000-8000-' || lpad(substring(name from 6), 12, '0'))::uuid, id, 'group-1', 1, 'group-1', 3,
                   gen_random_uuid()
            from stuck;
            """);
        await MovingHeroes.AgeMovesAsync(game);

        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));

        Assert.Equal("group-1 3", await MovingHeroes.HomeAsync(game, hero));
    }

    [PostgresIntegrationFact]
    public async Task ADamagedPackageWaitsForAWholeOne()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "damaged");
        var before = await MovingHeroes.InventoryAsync(game);
        var line = MoveFaults.Lose(game, MoveFaults.Steps[4], LineFault.LosesTheRequest);
        await game.JoinAsync(account, game.Second, hero);
        line.Choose = null;
        var sent = (CharacterArrival)line.CallsOf(nameof(IGroupMoves.UnpackAsync))[^1].Arguments[0]!;
        var damaged = sent with { Package = sent.Package with { Content = sent.Package.Content.Replace("12345", "99999", StringComparison.Ordinal) } };
        Assert.NotEqual(sent.Package.Content, damaged.Package.Content);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            game.Second.Context.Services.GetRequiredService<IGroupMoves>().UnpackAsync(damaged, CancellationToken.None));

        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The body stays in the World of the first group, so the character is not free to leave.
    [PostgresIntegrationFact]
    public async Task ACharacterInTheWorldDoesNotMove()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "present");
        var session = await game.EnterAsync(account, game.First, hero);

        var refused = await game.JoinAsync(account, game.Second, hero);
        Assert.Equal("character_already_active", refused.Error?.Code);
        var sealing = await game.First.Context.Services.GetRequiredService<IGroupMoves>().SealAsync(
            new SealOrder(Guid.NewGuid(), hero, 1, "group-2"), CancellationToken.None);
        Assert.Equal("character_already_active", sealing.Refusal?.Code);
        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, hero));

        await MovingHeroes.LeaveAsync(game.First, session);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The player starts clients for both groups at once, and logs in again in the middle of it. The
    // character ends up in one place, and the next join works.
    [PostgresIntegrationFact]
    public async Task JoinsAndLoginsAtOnceLeaveOneCharacter()
    {
        await using var game = await SplitGameService.CreateAsync();
        for (var round = 0; round < 8; round++)
        {
            var name = $"both{(char)('a' + round)}";
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);

            var login = game.LogInAsync(name);
            await Task.WhenAll(
                game.JoinAsync(account, game.Second, hero),
                game.JoinAsync(account, game.First, hero),
                game.JoinAsync(account, game.Second, hero),
                login);

            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            var again = await login;
            await MovingHeroes.LeaveAsync(game.Groups[round % 2], await game.EnterAsync(again, game.Groups[round % 2], hero));
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The login that asked for the move is ended before the ticket. The character has moved, and the
    // new login goes on from there.
    [PostgresIntegrationFact]
    public async Task ALoginDuringAMoveGetsTheCharacter()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "replaced");
        var before = await MovingHeroes.InventoryAsync(game);
        AuthenticatedAccount? replacement = null;
        game.First.FromDirectory.OnTheWay = async call =>
        {
            if (call.Method == nameof(IGroupMoves.SealAsync) && replacement is null)
            {
                replacement = await game.LogInAsync("replaced");
            }
        };

        var join = await game.JoinAsync(account, game.Second, hero);
        Assert.False(join.Succeeded);

        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(replacement!, game.First, hero));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    [PostgresIntegrationFact]
    public async Task ACharacterThatMovesAllTheTimeMustWait()
    {
        await using var game = await SplitGameService.CreateAsync();
        var account = await game.RegisterAsync("restless");
        var hero = await game.CreateCharacterAsync(account, game.First, "Restless");
        for (var move = 0; move < CharacterMoves.MaximumMoves; move++)
        {
            var group = game.Groups[(move + 1) % 2];
            await MovingHeroes.LeaveAsync(group, await game.EnterAsync(account, group, hero));
        }

        var refused = await game.JoinAsync(account, game.Second, hero);
        Assert.Equal(CharacterMoves.LimitCode, refused.Error?.Code);

        // It still plays where it lives, and moves again when the window has passed.
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await game.Directory.ExecuteAsync("update character_moves set started_at = started_at - interval '11 minutes';");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        Assert.Equal("group-2 12", await MovingHeroes.HomeAsync(game, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A package is kept until the directory says that it arrived, however long that takes.
    [PostgresIntegrationFact]
    public async Task APackageStaysUntilItsArrivalIsConfirmed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "kept");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        const string kept = "select count(*) from character_departures;";
        await ForgetMovesAsync(game);
        Assert.Equal(1, await game.First.Context.ExecuteScalarIntAsync(kept));
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where from_group is not null;"));

        // The answer of the confirmation is lost, so it is sent again.
        game.First.FromDirectory.Fault = LineFault.LosesTheAnswer;
        Assert.Equal(0, await game.Moves.ConfirmAsync(CancellationToken.None));
        game.First.FromDirectory.Fault = LineFault.None;
        Assert.Equal(1, await game.Moves.ConfirmAsync(CancellationToken.None));
        Assert.Equal(0, await game.Moves.ConfirmAsync(CancellationToken.None));

        await ForgetMovesAsync(game);
        Assert.Equal(0, await game.First.Context.ExecuteScalarIntAsync(kept));
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves;"));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A group that is down holds up only its own characters.
    [PostgresIntegrationFact]
    public async Task ASilentGroupKeepsNobodyElseWaiting()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "waits");
        var line = MoveFaults.Lose(game, MoveFaults.Steps[4], LineFault.LosesTheRequest);
        await game.JoinAsync(account, game.Second, hero);
        var other = await game.RegisterAsync("born");
        var born = await game.CreateCharacterAsync(other, "Born");
        var first = game.First.FromDirectory;
        first.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheRequest : null;
        await game.JoinAsync(other, game.First, born);
        first.Choose = null;
        await MovingHeroes.AgeMovesAsync(game);

        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, born));

        line.Choose = null;
        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // The group fails at the first of its moves every time, as at a damaged package.
    [PostgresIntegrationFact]
    public async Task AMoveThatAlwaysFailsKeepsNobodyElseWaiting()
    {
        await using var game = await SplitGameService.CreateAsync();
        var line = MoveFaults.Lose(game, MoveFaults.Steps[4], LineFault.LosesTheRequest);
        foreach (var name in (string[])["fails", "later"])
        {
            var (account, hero) = await MovingHeroes.CreateHeroAsync(game, name);
            await game.JoinAsync(account, game.Second, hero);
        }

        await MovingHeroes.AgeMovesAsync(game);
        var failing = await game.Directory.ExecuteScalarStringAsync(
            "select id::text from character_moves where ended_at is null order by id limit 1;");
        line.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync)
            && ((CharacterArrival)call.Arguments[0]!).MoveId.ToString() == failing ? LineFault.Fails : null;

        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
        Assert.Equal(failing, await game.Directory.ExecuteScalarStringAsync(
            "select string_agg(id::text, ' ') from character_moves where ended_at is null;"));

        line.Choose = null;
        Assert.Equal(1, await game.Moves.ResumeAsync(CancellationToken.None));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // A later join ends the play while the move of the earlier one is about to start. That move
    // would take the character to a Shard that nobody waits for.
    [PostgresIntegrationFact]
    public async Task APlayThatEndsInTheLastMomentStartsNoMove()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "ended");
        game.First.FromDirectory.Choose = call =>
            call.Method == nameof(IGroupMoves.DescribeAsync) ? LineFault.LosesTheRequest : null;
        await game.JoinAsync(account, game.Second, hero);
        game.First.FromDirectory.Choose = null;
        var play = Guid.Parse((await game.Directory.ExecuteScalarStringAsync(
            "select id::text from account_plays where ended_at is null;"))!);
        var target = game.Directory.Services.GetRequiredService<ShardGroups>().Find(game.Second.Id)!;

        await using var ending = await HeldRowLock.BeginAsync(game.Directory);
        await ending.ExecuteAsync($"select 1 from account_characters where id = '{hero}' for no key update;");
        await ending.ExecuteAsync($"update account_plays set ended_at = clock_timestamp() where id = '{play}';");
        var move = game.Moves.BringAsync(hero, target, play, CancellationToken.None);
        await HeldRowLock.ReachedAsync(() => HeldRowLock.IsWaitedForAsync(game.Directory));
        await ending.CommitAsync();

        Assert.Equal(MoveOutcome.Settled, (await move.WaitAsync(TimeSpan.FromSeconds(30))).Outcome);
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where from_group is not null;"));
        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, hero));
    }

    // A group that takes calls and never answers has a move, a package and a play that wait for it.
    // Those of the other group are finished meanwhile, in this round and in the next one.
    [PostgresIntegrationFact]
    public async Task AGroupThatHangsKeepsNoOtherGroupWaiting()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "hangs");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await MovingHeroes.LeaveAsync(game.First, await game.EnterAsync(account, game.First, hero));
        await LoseFirstMoveAsync(game, "stuck", game.First);
        await LoseFirstMoveAsync(game, "born", game.Second);
        await AgeAsync(game);

        game.First.FromDirectory.Fault = LineFault.Hangs;
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var rounds = StartRounds(game, patience.Token);
        await WaitForAsync(game, "group-2");
        Assert.All(rounds, round => Assert.False(round.IsCompleted, "The group that hangs has something waiting in every round."));

        await LoseFirstMoveAsync(game, "later", game.Second);
        await AgeAsync(game);
        await Task.WhenAll(StartRounds(game, patience.Token)).WaitAsync(TimeSpan.FromSeconds(30), patience.Token);
        Assert.Equal(0, await CountWaitingAsync(game, "group-2"));
        Assert.Equal(3, await CountWaitingAsync(game, "group-1"));

        await patience.CancelAsync();
        await Task.WhenAll(rounds.Select(round => round.ContinueWith(_ => { }, TaskScheduler.Default)));
        game.First.FromDirectory.Fault = LineFault.None;
        await Task.WhenAll(StartRounds(game, TestContext.Current.CancellationToken));
        Assert.Equal(0, await CountWaitingAsync(game, "group-1"));
    }

    private static Task[] StartRounds(SplitGameService game, CancellationToken cancellationToken)
    {
        return
        [
            game.Moves.ResumeAsync(cancellationToken),
            game.Moves.ConfirmAsync(cancellationToken),
            game.Plays.SweepAsync(cancellationToken)
        ];
    }

    // A new character whose first join stopped before the group unpacked it.
    private static async Task LoseFirstMoveAsync(SplitGameService game, string name, SplitShardGroup group)
    {
        var account = await game.RegisterAsync(name);
        var character = await game.CreateCharacterAsync(account, name);
        group.FromDirectory.Choose = call =>
            call.Method == nameof(IGroupMoves.UnpackAsync) ? LineFault.LosesTheRequest : null;
        await game.JoinAsync(account, group, character);
        group.FromDirectory.Choose = null;
    }

    private static async Task AgeAsync(SplitGameService game)
    {
        await MovingHeroes.AgeMovesAsync(game);
        await game.Directory.ExecuteAsync("update account_plays set attempted_at = attempted_at - interval '1 hour';");
    }

    // The moves, the packages and the plays that a round has to finish with the group.
    private static Task<int> CountWaitingAsync(SplitGameService game, string groupId)
    {
        return game.Directory.ExecuteScalarIntAsync(
            $"select ((select count(*) from character_moves where to_group = '{groupId}' and ended_at is null)"
            + $" + (select count(*) from character_moves where from_group = '{groupId}' and has_arrived and confirmed_at is null)"
            + $" + (select count(*) from account_plays where group_id = '{groupId}' and ended_at is null))::integer;");
    }

    private static async Task WaitForAsync(SplitGameService game, string groupId)
    {
        for (var attempt = 0; attempt < 300 && await CountWaitingAsync(game, groupId) > 0; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, await CountWaitingAsync(game, groupId));
    }

    // Players who go back and forth on lines that lose every fourth call, between groups that stop
    // knowing an item and learn it again, while the service resumes in two processes at once. At the
    // end everybody has what they had.
    [PostgresIntegrationFact]
    public async Task AnyOrderOfLossesLosesNothing()
    {
        await using var game = await SplitGameService.CreateAsync();
        var players = new List<(AuthenticatedAccount Account, Guid CharacterId)>();
        for (var index = 0; index < 6; index++)
        {
            players.Add(await MovingHeroes.CreateHeroAsync(game, $"wander{(char)('a' + index)}"));
        }

        var before = await MovingHeroes.InventoryAsync(game);
        foreach (var group in game.Groups)
        {
            group.FromDirectory.Choose = _ => Random.Shared.Next(8) switch
            {
                0 => LineFault.LosesTheRequest,
                1 => LineFault.LosesTheAnswer,
                _ => LineFault.None
            };
            group.FromDirectory.OnTheWay = call => call.Method == nameof(IGroupMoves.UnpackAsync)
                ? KnowRingAsync(group, Random.Shared.Next(4) != 0)
                : Task.CompletedTask;
        }

        var done = false;
        var service = new[] { game.Moves, game.CreateMovesOfAnotherProcess() }.Select(async moves =>
        {
            while (!Volatile.Read(ref done))
            {
                await MovingHeroes.AgeMovesAsync(game);
                await moves.ResumeAsync(CancellationToken.None);
                await moves.ConfirmAsync(CancellationToken.None);
            }
        }).ToArray();
        await Task.WhenAll(players.Select(async player =>
        {
            for (var step = 0; step < 12; step++)
            {
                await game.JoinAsync(player.Account, game.Groups[Random.Shared.Next(2)], player.CharacterId);
            }
        }));
        Volatile.Write(ref done, true);
        await Task.WhenAll(service);

        foreach (var group in game.Groups)
        {
            group.FromDirectory.Choose = null;
            group.FromDirectory.OnTheWay = null;
            await KnowRingAsync(group, isKnown: true);
        }

        await MovingHeroes.AgeMovesAsync(game);
        await game.Moves.ResumeAsync(CancellationToken.None);
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Whether the release of the group knows an item that every hero has.
    private static Task KnowRingAsync(SplitShardGroup group, bool isKnown)
    {
        return group.Context.ExecuteAsync(
            $"update item_definitions set is_active = {(isKnown ? "true" : "false")} where id = 'fixture.ring';");
    }

    // Lets the character leave its home for the other group, which refuses it, and loses its way back
    // there, so it is on its way home when this returns.
    private static async Task SendOnTheWayHomeAsync(
        SplitGameService game,
        AuthenticatedAccount account,
        Guid characterId,
        LineFault fault,
        SplitShardGroup? from = null)
    {
        var home = from ?? game.First;
        var target = home == game.First ? game.Second : game.First;
        target.FromDirectory.OnTheWay = call => call.Method == nameof(IGroupMoves.UnpackAsync)
            ? target.Context.ExecuteAsync("update item_definitions set is_active = false where id = 'fixture.ring';")
            : Task.CompletedTask;
        home.FromDirectory.Choose = call => call.Method == nameof(IGroupMoves.UnpackAsync) ? fault : null;

        var join = await game.JoinAsync(account, target, characterId);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, join.StatusCode);
        target.FromDirectory.OnTheWay = null;
        home.FromDirectory.Choose = null;
        await target.Context.ExecuteAsync("update item_definitions set is_active = true;");
    }

    // Sends every call of the moves again, the newest first.
    private static async Task SendMovesAgainAsync(SplitGameService game)
    {
        foreach (var call in game.Groups
            .SelectMany(group => group.FromDirectory.Calls)
            .Where(call => typeof(IGroupMoves).GetMethod(call.Method) is not null)
            .Reverse()
            .ToArray())
        {
            await call.SendAgainAsync();
        }
    }

    // Everything that retention may forget about the moves is forgotten.
    private static async Task ForgetMovesAsync(SplitGameService game)
    {
        await game.Directory.ExecuteAsync("update character_moves set ended_at = ended_at - interval '1 year';");
        await RetentionPasses.RunAsync(game.Directory, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
        foreach (var group in game.Groups)
        {
            await group.Context.ExecuteAsync(
                """
                update character_arrivals set arrived_at = arrived_at - interval '1 year';
                update character_departures
                set decided_at = decided_at - interval '1 year', settled_at = settled_at - interval '1 year';
                """);
            await RetentionPasses.RunAsync(group.Context, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
        }
    }

    private static async Task<int> OpenPlaysAsync(SplitGameService game)
    {
        return await game.Directory.ExecuteScalarIntAsync("select count(*) from account_plays where ended_at is null;")
            + await game.First.Context.ExecuteScalarIntAsync("select count(*) from simulation_plays where ended_at is null;")
            + await game.Second.Context.ExecuteScalarIntAsync("select count(*) from simulation_plays where ended_at is null;");
    }

    private static Task<string?> LastEntryAsync(SplitShardGroup group, string amount)
    {
        return group.Context.ExecuteScalarStringAsync(
            $"select source_kind || ' ' || ({amount}) from character_currency_ledger order by id desc limit 1;");
    }
}
