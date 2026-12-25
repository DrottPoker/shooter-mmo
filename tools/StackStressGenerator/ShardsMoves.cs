namespace Mmorpg.Tools.StackStressGenerator;

// How often the players of a scenario with moves may leave their group.
public static class ShardsMoves
{
    // DirectoryService's own limit, CharacterMoves.MaximumMoves within CharacterMoves.MovesWindow, is
    // internal. A test compares them.
    public const int ServiceLimit = 10;
    public static readonly TimeSpan ServiceWindow = TimeSpan.FromMinutes(10);

    // The time between two moves of a player. It is the same every time, so no player reaches the
    // service's limit by chance; each player begins at a random part of it.
    public static TimeSpan Interval(double perMinute) => TimeSpan.FromMinutes(1d / perMinute);

    // Refuses a scenario whose players would meet the limit, because the refusals would fail the run.
    internal static void RequireWithinLimit(ShardsScenario scenario, int steadySeconds)
    {
        if (scenario.PerPlayer.GroupMovesPerMinute is not { } perMinute)
        {
            return;
        }

        var playing = TimeSpan.FromSeconds(scenario.RampSeconds + steadySeconds);
        var longest = playing < ServiceWindow ? playing : ServiceWindow;
        var most = Math.Floor(longest / Interval(perMinute)) + 1;
        if (most > ServiceLimit)
        {
            throw new StressGeneratorOptionException(
                $"'groupMovesPerMinute' lets a player move {most} times within {ServiceWindow.TotalMinutes:0} minutes, but DirectoryService takes at most {ServiceLimit}.");
        }
    }
}

// Which Shard every player belongs to, by the Shards' numbers from 1. A player who moves counts for its
// new Shard from the moment it chooses, so two movers never take the same last place.
public sealed class ShardsPlacement(ShardsScenario scenario)
{
    private readonly object gate = new();
    private readonly int[] players = new int[scenario.Shards];

    // The players fill the Shards in turn, so every Shard and every group gets equally many.
    public int Place(int playerIndex)
    {
        lock (gate)
        {
            var shard = ((playerIndex - 1) % players.Length) + 1;
            players[shard - 1]++;
            return shard;
        }
    }

    // The Shard of the other group with the fewest players, which takes the player over.
    public int Move(int from)
    {
        lock (gate)
        {
            var to = Enumerable.Range(1, players.Length)
                .Where(shard => scenario.GroupOf(shard) != scenario.GroupOf(from))
                .MinBy(shard => players[shard - 1]);
            players[from - 1]--;
            players[to - 1]++;
            return to;
        }
    }
}
