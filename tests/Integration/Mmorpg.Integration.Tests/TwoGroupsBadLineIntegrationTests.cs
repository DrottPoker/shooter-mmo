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

        // Each call is lost, or comes twice, the first time that it is made. A slow line is always slow.
        Func<string, WireFault> Bad()
        {
            var seen = new HashSet<string>();
            return path =>
            {
                lock (seen)
                {
                    return fault == WireFault.Slow || seen.Add(path) ? fault : WireFault.None;
                }
            };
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
        game.ToSecond.Fault = _ => WireFault.None;
        game.FromSecond.Fault = _ => WireFault.None;
        await game.AssertAllAgreeAsync();
    }
}
