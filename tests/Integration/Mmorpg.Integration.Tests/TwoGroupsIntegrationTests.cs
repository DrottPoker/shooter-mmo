using System.Net;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// Two Shard Groups and the directory as three processes would be, while a
// group restarts in the middle of a move, or runs another version. CharacterMoveIntegrationTests has
// every step of a move without the background services.
public sealed class TwoGroupsIntegrationTests
{
    // It stops when the package is on its way to it.
    [PostgresIntegrationFact]
    public Task TheGroupThatTakesTheCharacterRestartsDuringTheMove()
    {
        return RestartDuringAMoveAsync(isTarget: true);
    }

    // It stops when the package has left it.
    [PostgresIntegrationFact]
    public Task TheGroupThatGaveTheCharacterAwayRestartsDuringTheMove()
    {
        return RestartDuringAMoveAsync(isTarget: false);
    }

    // While one group is updated, the directory and it may speak different versions. Its Shards are
    // offline then, its characters wait, and the other group plays on, also with a character that just
    // tried to leave for the group.
    [PostgresIntegrationFact]
    public async Task AGroupOfAnotherVersionWaitsAndTheOtherOnePlaysOn()
    {
        await using var game = await TwoGroups.StartAsync();
        var (player, hero) = await game.CreateHeroAsync("updated");
        using var client = player;
        var (neighbour, other) = await game.CreateHeroAsync("neighbour");
        using var second = neighbour;
        await game.LeaveAsync(game.Second, await game.EnterAsync(player, hero, game.Second));
        var before = await game.ReadBelongingsAsync();

        game.ToSecond.Fault = _ => WireFault.OtherVersion;
        game.FromSecond.Fault = _ => WireFault.OtherVersion;
        await game.UntilShardAsync(game.Second, isOnline: false);

        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "shard_group_unavailable"),
            await player.TryJoinAsync(hero, game.Second.ShardId));
        Assert.Equal(
            (HttpStatusCode.ServiceUnavailable, "shard_group_unavailable"),
            await neighbour.TryJoinAsync(other, game.Second.ShardId));
        Assert.Equal("Updated", Assert.Single(await player.ReadCharactersAsync()).Name);
        await game.LeaveAsync(game.First, await game.EnterAsync(neighbour, other, game.First));

        game.ToSecond.Fault = _ => WireFault.None;
        game.FromSecond.Fault = _ => WireFault.None;
        await game.OpenShardAsync(game.Second);
        await game.LeaveAsync(game.Second, await game.EnterAsync(player, hero, game.Second));
        await game.LeaveAsync(game.Second, await game.EnterAsync(neighbour, other, game.Second));

        Assert.Equal(before.Length, (await game.ReadBelongingsAsync()).Length);
        await game.AssertAllAgreeAsync();
    }

    private static async Task RestartDuringAMoveAsync(bool isTarget)
    {
        await using var game = await TwoGroups.StartAsync();
        var (player, hero) = await game.CreateHeroAsync("restless");
        using var client = player;
        var before = await game.ReadBelongingsAsync();
        var restarting = isTarget ? game.Second : game.First;
        var stopped = 0;
        game.ToSecond.OnTheWay = async path =>
        {
            if (path == GroupCalls.Unpack.Path && Interlocked.Exchange(ref stopped, 1) == 0)
            {
                await restarting.Game.StopAsync();
            }
        };

        var (status, code) = await player.TryJoinAsync(hero, game.Second.ShardId);

        Assert.Equal(1, stopped);
        Assert.Equal(
            isTarget ? (HttpStatusCode.ServiceUnavailable, "character_unavailable") : (HttpStatusCode.OK, null), (status, code));
        await restarting.Game.StartAsync();
        await game.OpenShardAsync(restarting);
        await game.LeaveAsync(game.Second, await game.EnterAsync(player, hero, game.Second));

        Assert.Equal("group-2", await game.ReadHomeAsync(hero));
        Assert.Equal(before, await game.ReadBelongingsAsync());
        await game.AssertAllAgreeAsync();
    }
}
