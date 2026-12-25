using System.Collections.Concurrent;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// A character moves between two Shard Groups and back while the line between the directory and one of
// them is bad in both directions.
public sealed class TwoGroupsBadLineIntegrationTests
{
    [PostgresIntegrationFact]
    public Task ACharacterMovesOverALineThatLosesRequests()
    {
        return MoveThereAndBackAsync(WireFault.LosesTheRequest);
    }

    [PostgresIntegrationFact]
    public Task ACharacterMovesOverALineThatLosesAnswers()
    {
        return MoveThereAndBackAsync(WireFault.LosesTheAnswer);
    }

    [PostgresIntegrationFact]
    public Task ACharacterMovesOverALineThatRepeatsCalls()
    {
        return MoveThereAndBackAsync(WireFault.Repeats);
    }

    [PostgresIntegrationFact]
    public Task ACharacterMovesOverASlowLine()
    {
        return MoveThereAndBackAsync(WireFault.Slow);
    }

    private static async Task MoveThereAndBackAsync(WireFault fault)
    {
        await using var game = await TwoGroups.StartAsync();
        var (player, hero) = await game.CreateHeroAsync("wanderer");
        using var client = player;
        var before = await game.ReadBelongingsAsync();

        // The first and the third call to each address go wrong: the third order of a join is the one
        // that asks for the ticket. A slow line is always slow.
        Func<string, WireFault> Bad()
        {
            var counts = new ConcurrentDictionary<string, int>();
            return path => fault == WireFault.Slow || counts.AddOrUpdate(path, 1, (_, count) => count + 1) is 1 or 3
                ? fault
                : WireFault.None;
        }

        game.ToSecond.Fault = Bad();
        game.FromSecond.Fault = Bad();
        await game.LeaveAsync(game.Second, await game.EnterAsync(player, hero, game.Second));
        Assert.Equal("group-2", await game.ReadHomeAsync(hero));
        Assert.Equal(before, await game.ReadBelongingsAsync());

        game.ToSecond.Fault = Bad();
        await game.LeaveAsync(game.First, await game.EnterAsync(player, hero, game.First));
        Assert.Equal("group-1", await game.ReadHomeAsync(hero));
        Assert.Equal(before, await game.ReadBelongingsAsync());

        // What a move and a play need went wrong, in both directions.
        Assert.Superset(
            new HashSet<string>
            {
                GroupCalls.Join.Path, GroupCalls.Check.Path, GroupCalls.Unpack.Path, GroupCalls.Seal.Path
            },
            game.ToSecond.Faulted.ToHashSet());
        Assert.Contains(DirectoryCalls.ReportPlays.Path, game.FromSecond.Faulted);
        game.ToSecond.Fault = _ => WireFault.None;
        game.FromSecond.Fault = _ => WireFault.None;
        await game.AssertAllAgreeAsync();
    }
}
