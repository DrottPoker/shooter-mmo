using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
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
            await game.Moves.ResumeAsync(CancellationToken.None);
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
        var afterwards = ActivatorUtilities.CreateInstance<ShardGroupEmptying>(
            game.Directory.Services, new ShardGroups([game.Shards.Find(game.Second.Id)!]));

        Assert.Contains("was not emptied", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        Assert.Null(await emptying.RetireAsync("group-1", ["group-2"], CancellationToken.None));
        Assert.Contains("settings still name", Assert.Single(await emptying.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        Assert.Contains(await afterwards.RemoveAsync("group-1", CancellationToken.None), problem => problem.StartsWith("1 characters live", StringComparison.Ordinal));
        Assert.True((await emptying.MoveAsync("group-1", ["group-2"], CancellationToken.None)).IsEmpty);

        // A restore of the other group can still need the package that the character came with.
        Assert.Contains("still remembered", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        await game.Directory.ExecuteAsync("delete from character_moves;");
        await game.Databases.CloseAsync(["group-2"], CancellationToken.None);
        Assert.Contains("closed", Assert.Single(await afterwards.RemoveAsync("group-1", CancellationToken.None)), StringComparison.Ordinal);
        await game.Directory.ExecuteAsync("delete from closed_databases;");

        Assert.Empty(await afterwards.RemoveAsync("group-1", CancellationToken.None));

        foreach (var table in new[] { "retiring_shard_groups", "shard_group_contacts", "shard_group_reports", "account_notes" })
        {
            Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync($"select count(*) from {table} where group_id = 'group-1';"));
        }

        await MovingHeroes.LeaveAsync(game.Second, await game.EnterAsync(account, game.Second, hero));
    }

    private static ShardGroupEmptying EmptyingOf(SplitGameService game)
    {
        return game.Directory.Services.GetRequiredService<ShardGroupEmptying>();
    }
}
