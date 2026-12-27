using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

public sealed class ShardGroupEmptyingIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task EveryoneMovesOutWithEverythingAndTheLastWhenTheyStopPlaying()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, resting) = await MovingHeroes.CreateHeroAsync(game, "resting");
        var (account, playing) = await MovingHeroes.CreateHeroAsync(game, "playing");
        var before = await MovingHeroes.InventoryAsync(game);
        await game.EnterAsync(account, game.First, playing);
        var emptying = EmptyingOf(game);

        Assert.Null(await emptying.RetireAsync(game.First.Id, [game.Second.Id], CancellationToken.None));
        var first = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);

        Assert.Equal(1, first.Moved);
        var left = Assert.Single(first.Left);
        Assert.Contains("1 characters are in play", left, StringComparison.Ordinal);
        Assert.Contains(playing.ToString(), left, StringComparison.Ordinal);
        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, resting));

        // Whoever plays there may come back after a lost connection, and then leaves for good.
        var again = await game.JoinAsync(account, game.First, playing);
        Assert.True(again.Succeeded, again.Error?.Message);
        var session = await game.First.ConsumeAsync(again.Value!);
        Assert.True(session.Succeeded, session.Error?.Message);
        await game.First.Context.ReportPlaysAsync();
        await MovingHeroes.LeaveAsync(game.First, session.Value!);
        var second = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);

        Assert.Equal(1, second.Moved);
        Assert.True(second.IsEmpty, string.Join(" ", second.Left));
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await MovingHeroes.AssertAtHomeAsync(game);

        // Once more changes nothing.
        var third = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);
        Assert.Equal((0, true), (third.Moved, third.IsEmpty));
    }

    // The character plays elsewhere meanwhile, and a join that is refused must not end that.
    [PostgresIntegrationFact]
    public async Task NobodyBeginsToPlayInAGroupThatIsRetiring()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "elsewhere");
        var session = await game.EnterAsync(account, game.First, hero);
        var emptying = EmptyingOf(game);
        Assert.Null(await emptying.RetireAsync(game.Second.Id, [game.First.Id], CancellationToken.None));

        var refused = await game.JoinAsync(account, game.Second, hero);

        Assert.Equal((StatusCodes.Status404NotFound, "shard_not_found"), (refused.StatusCode, refused.Error?.Code));
        Assert.Equal(1, await game.Directory.ExecuteScalarIntAsync(
            "select count(*) from account_plays where ended_at is null and group_id = 'group-1';"));
        var reports = game.Directory.Services.GetRequiredService<ShardGroupReports>();
        var listed = (await reports.ListAsync(CancellationToken.None)).Select(shard => shard.Id).ToArray();
        Assert.Contains(game.First.ShardId, listed);
        Assert.DoesNotContain(game.Second.ShardId, listed);

        // Who plays there still counts as online for their friends.
        Assert.Contains(game.Second.ShardId, await reports.ReadOnlineIdsAsync(CancellationToken.None));
        Assert.Equal(
            ["group-1 False", "group-2 True"],
            (await reports.ReadStatesAsync(CancellationToken.None)).Select(state => $"{state.GroupId} {state.IsRetiring}"));

        Assert.True(await emptying.KeepAsync(game.Second.Id, CancellationToken.None));
        Assert.False(await emptying.KeepAsync(game.Second.Id, CancellationToken.None));
        await MovingHeroes.LeaveAsync(game.First, session);
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    [PostgresIntegrationFact]
    public async Task ACharacterThatNoTargetTakesStaysAndTheReasonIsNamed()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, hero) = await MovingHeroes.CreateHeroAsync(game, "refused");
        var before = await MovingHeroes.InventoryAsync(game);
        await game.Second.Context.ExecuteAsync("update item_definitions set is_active = false where id = 'fixture.sword';");
        var emptying = EmptyingOf(game);
        Assert.Null(await emptying.RetireAsync(game.First.Id, [game.Second.Id], CancellationToken.None));

        var refused = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);

        Assert.Equal(0, refused.Moved);
        var left = Assert.Single(refused.Left);
        Assert.Contains("group-2 says shard_not_updated", left, StringComparison.Ordinal);
        Assert.Contains(hero.ToString(), left, StringComparison.Ordinal);
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));

        await game.Second.Context.ExecuteAsync("update item_definitions set is_active = true;");
        Assert.True((await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None)).IsEmpty);
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // More characters than may stay unanswered have a move that always fails, before the last one.
    [PostgresIntegrationFact]
    public async Task MovesThatAlwaysFailKeepNobodyElseThere()
    {
        await using var game = await SplitGameService.CreateAsync();
        List<Guid> heroes = [];
        for (var index = 0; index < 10; index++)
        {
            heroes.Add((await MovingHeroes.CreateHeroAsync(game, $"many{(char)('a' + index)}")).Item2);
        }

        var last = heroes.MaxBy(hero => hero.ToString(), StringComparer.Ordinal);
        game.First.FromDirectory.Choose = call => call.Method == nameof(IGroupMoves.SealAsync)
            && ((SealOrder)call.Arguments[0]!).CharacterId != last ? LineFault.Fails : null;
        var emptying = EmptyingOf(game);
        Assert.Null(await emptying.RetireAsync(game.First.Id, [game.Second.Id], CancellationToken.None));

        var report = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);

        Assert.Equal(1, report.Moved);
        Assert.Equal("group-2 2", await MovingHeroes.HomeAsync(game, last));
        Assert.Contains(report.Left, line => line.StartsWith("9 characters have a move that a Shard Group fails at", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Left, line => line.Contains("did not answer", StringComparison.Ordinal));

        game.First.FromDirectory.Choose = null;
        await MovingHeroes.AgeMovesAsync(game);
        report = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);
        Assert.True(report.IsEmpty, string.Join(" ", report.Left));
        await MovingHeroes.AssertAtHomeAsync(game);
    }

    // Each call of a move is lost once, and the next run goes on where the first stopped.
    [PostgresIntegrationFact]
    public async Task ARunThatIsCutOffGoesOnInTheNext()
    {
        await using var game = await SplitGameService.CreateAsync();
        var emptying = EmptyingOf(game);
        (string Name, string Method, LineFault Fault)[] losses =
        [
            ("cuta", nameof(IGroupMoves.SealAsync), LineFault.LosesTheRequest),
            ("cutb", nameof(IGroupMoves.SealAsync), LineFault.LosesTheAnswer),
            ("cutc", nameof(IGroupMoves.UnpackAsync), LineFault.LosesTheRequest),
            ("cutd", nameof(IGroupMoves.UnpackAsync), LineFault.LosesTheAnswer),
            ("cute", nameof(IGroupMoves.ConfirmAsync), LineFault.LosesTheAnswer)
        ];
        foreach (var (name, method, fault) in losses)
        {
            await MovingHeroes.CreateHeroAsync(game, name);
            var before = await MovingHeroes.InventoryAsync(game);
            Assert.Null(await emptying.RetireAsync(game.First.Id, [game.Second.Id], CancellationToken.None));
            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = call => call.Method == method ? fault : null;
            }

            var cutOff = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);

            Assert.False(cutOff.IsEmpty, name);
            foreach (var group in game.Groups)
            {
                group.FromDirectory.Choose = null;
            }

            await MovingHeroes.AgeMovesAsync(game);
            var next = await emptying.MoveAsync(game.First.Id, [game.Second.Id], CancellationToken.None);
            Assert.True(next.IsEmpty, $"{name}: {string.Join(" ", next.Left)}");
            Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
            Assert.True(await emptying.KeepAsync(game.First.Id, CancellationToken.None));
        }

        await MovingHeroes.AssertAtHomeAsync(game);
    }

    [PostgresIntegrationFact]
    public async Task OnlyATargetThatStaysIsAccepted()
    {
        await using var game = await SplitGameService.CreateAsync();
        var emptying = EmptyingOf(game);

        Assert.Contains("its own", await emptying.RetireAsync("group-1", ["group-2", "group-1"], CancellationToken.None), StringComparison.Ordinal);
        Assert.Null(await emptying.RetireAsync("group-2", ["group-1"], CancellationToken.None));
        Assert.Contains("group-2", await emptying.RetireAsync("group-1", ["group-2"], CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal("group-2", await game.Directory.ExecuteScalarStringAsync("select string_agg(group_id, ' ') from retiring_shard_groups;"));

        await game.Databases.CloseAsync(["group-1"], CancellationToken.None);
        var closed = await emptying.MoveAsync("group-2", ["group-1"], CancellationToken.None);
        Assert.Contains("closed", Assert.Single(closed.Left), StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task AGroupIsForgottenOnlyWhenNothingNeedsIt()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (account, hero) = await MovingHeroes.CreateHeroAsync(game, "forgotten");
        var emptying = EmptyingOf(game);
        var afterwards = CreateWithout<ShardGroupEmptying>(game, "group-1");

        Assert.Contains("was not emptied", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        Assert.Null(await emptying.RetireAsync("group-1", ["group-2"], CancellationToken.None));
        Assert.Contains("settings still name", Assert.Single(await emptying.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        Assert.Contains(await afterwards.RemoveAsync("group-1", CancellationToken.None), problem => problem.StartsWith("1 characters live", StringComparison.Ordinal));
        Assert.True((await emptying.MoveAsync("group-1", ["group-2"], CancellationToken.None)).IsEmpty);

        // Its processes still run, and a restore of the other group can still need the package that
        // the character came with.
        await game.First.Context.ReportShardsAsync();
        var early = await afterwards.RemoveAsync("group-1", CancellationToken.None);
        Assert.Equal(2, early.Count);
        Assert.Contains("within the last minute", early[0], StringComparison.Ordinal);
        Assert.Contains("run the command again after", early[1], StringComparison.Ordinal);
        await LetTheTimePassAsync(game);

        await game.Databases.CloseAsync(["group-2"], CancellationToken.None);
        Assert.Contains("closed", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        await game.Directory.ExecuteAsync("delete from closed_databases;");

        // An account was lost, and support has not decided about its character yet.
        await game.Directory.ExecuteAsync(
            """
            insert into character_holds (character_id, source_id, reason, details)
            values (gen_random_uuid(), gen_random_uuid(), 'character_unknown', '{"homeGroup": "group-1"}');
            """);
        Assert.Contains("1 characters live", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        Assert.Contains("without an account", Assert.Single((await emptying.MoveAsync("group-1", ["group-2"], CancellationToken.None)).Left), StringComparison.Ordinal);
        await game.Directory.ExecuteAsync("delete from character_holds;");
        await game.Directory.SaveDatabaseAsync();

        Assert.Empty(await afterwards.RemoveAsync("group-1", CancellationToken.None));

        foreach (var table in new[] { "retiring_shard_groups", "shard_group_contacts", "shard_group_reports", "account_notes" })
        {
            Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync($"select count(*) from {table} where group_id = 'group-1';"));
        }

        // A directory from before the removal still knows the group, and opens without it.
        await game.RestoreAsync(ClosedDatabases.Directory);
        var opened = await CreateWithout<OpeningCheck>(game, "group-1").RunAsync(CancellationToken.None);
        Assert.True(opened.IsOpen, string.Join(" ", opened.Problems));
        account = await game.LogInAsync("forgotten");
        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
    }

    // The directory went back to before the character left. The check finds its home again, but the
    // move is forgotten, and only the time since then says that the package may still be needed.
    [PostgresIntegrationFact]
    public async Task AGroupStaysAfterARestoreThatForgotTheMoves()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, hero) = await MovingHeroes.CreateHeroAsync(game, "wentback");
        var before = await MovingHeroes.InventoryAsync(game);
        var emptying = EmptyingOf(game);
        Assert.Null(await emptying.RetireAsync("group-1", ["group-2"], CancellationToken.None));
        await game.Directory.ExecuteAsync("update retiring_shard_groups set retiring_since = retiring_since - interval '30 days';");
        await game.Directory.SaveDatabaseAsync();
        Assert.True((await emptying.MoveAsync("group-1", ["group-2"], CancellationToken.None)).IsEmpty);

        await game.RestoreAsync(ClosedDatabases.Directory);
        var opened = await game.Opening.RunAsync(CancellationToken.None);

        Assert.True(opened.IsOpen, string.Join(" ", opened.Problems));
        Assert.StartsWith("group-2", await MovingHeroes.HomeAsync(game, hero), StringComparison.Ordinal);
        Assert.Equal(before, await MovingHeroes.InventoryAsync(game));
        await game.Directory.ExecuteAsync("delete from character_moves;");
        Assert.True((await emptying.MoveAsync("group-1", ["group-2"], CancellationToken.None)).IsEmpty);
        Assert.Contains(
            await CreateWithout<ShardGroupEmptying>(game, "group-1").RemoveAsync("group-1", CancellationToken.None),
            problem => problem.Contains("run the command again after", StringComparison.Ordinal));
    }

    // The character moved on by itself after the run had read where it lives.
    [PostgresIntegrationFact]
    public async Task OnlyWhoStillLivesInTheGroupIsMoved()
    {
        await using var game = await SplitGameService.CreateAsync();
        var (_, hero) = await MovingHeroes.CreateHeroAsync(game, "movedon");

        var stayed = await game.Moves.BringAsync(
            hero, game.Shards.Find("group-2")!, playId: null, CancellationToken.None, onlyFrom: "group-3");

        Assert.False(stayed.HasArrived);
        Assert.Equal("group-1 1", await MovingHeroes.HomeAsync(game, hero));
    }

    // Everything that remembers the group is as old as when it may go.
    private static Task LetTheTimePassAsync(SplitGameService game)
    {
        return game.Directory.ExecuteAsync(
            """
            delete from character_moves;
            update retiring_shard_groups set retiring_since = retiring_since - interval '30 days';
            update shard_group_reports set reported_at = reported_at - interval '30 days';
            update shard_group_contacts set heard_at = heard_at - interval '30 days';
            """);
    }

    // As in a process whose settings no longer name the group.
    private static T CreateWithout<T>(SplitGameService game, string groupId)
    {
        return ActivatorUtilities.CreateInstance<T>(
            game.Directory.Services, new ShardGroups([.. game.Shards.All.Where(group => group.Id != groupId)]));
    }

    private static ShardGroupEmptying EmptyingOf(SplitGameService game)
    {
        return game.Directory.Services.GetRequiredService<ShardGroupEmptying>();
    }
}
