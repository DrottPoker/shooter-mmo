namespace Mmorpg.Tools.Benchmark;

// The least work a delivered workload does. The rates per player and minute lie well below every
// healthy run, so idle bots fail while small populations and lossy links pass.
internal static class ActivityFloor
{
    // The Mobs of a World limit the fights. More fighters than this share the same work.
    private const int WorkingFighters = 250;

    private static readonly Dictionary<string, (string? Role, double PerMinute)> Rates = new()
    {
        ["kills"] = ("fighter", 0.3),
        ["strike"] = ("fighter", 0.2),
        ["mend"] = ("fighter", 0.2),
        ["yields"] = ("gatherer", 1.5),
        ["sales"] = ("trader", 0.5),
        ["steps"] = ("walker", 0.3),
        ["leaves"] = (null, 0.03),
        ["rejoinsBody"] = (null, 0.01),
        ["rejoinsSaved"] = (null, 0.01),
        ["operations"] = (null, 10),
        ["inventory"] = (null, 8),
        ["deposits"] = (null, 0.3),
        ["loot"] = (null, 0.3),
        ["chat"] = (null, 0.5),
        ["deliveries"] = (null, 100),
        ["itemMoves"] = (null, 1.5),
        // One Shard renews the lease of all its players six times a minute.
        ["leaseRenewals"] = (null, 0.002)
    };

    internal static int For(string name, int bots, IReadOnlyDictionary<string, int> activity, int seconds)
    {
        if (!Rates.TryGetValue(name, out var rate))
        {
            return 1;
        }
        int players = rate.Role == null ? bots : activity.GetValueOrDefault("roles." + rate.Role);
        if (rate.Role == "fighter")
        {
            players = Math.Min(players, WorkingFighters);
        }
        return Math.Max(1, (int)(rate.PerMinute * players * seconds / 60));
    }
}
