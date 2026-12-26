namespace Mmorpg.Tools.Benchmark;

// How a number came about, from the surest to the least sure.
internal enum CapacityBasis
{
    // A run had this size.
    Measured,

    // A measured Shard or group, times how many there are.
    Multiplied,

    // Between two sizes that were run.
    Between,

    // Beyond the largest run, on the straight line through the runs.
    Extrapolated
}

internal sealed record CapacityEstimate(double Low, double High, CapacityBasis Basis)
{
    internal static CapacityEstimate Zero { get; } = new(0, 0, CapacityBasis.Measured);

    internal CapacityEstimate Times(double count) => count == 1
        ? this
        : new(Low * count, High * count, Worse(Basis, CapacityBasis.Multiplied));

    // A correction of the amount, which leaves the basis as it was.
    internal CapacityEstimate Scale(double factor) => new(Low * factor, High * factor, Basis);

    public static CapacityEstimate operator +(CapacityEstimate left, CapacityEstimate right) =>
        new(left.Low + right.Low, left.High + right.High, Worse(left.Basis, right.Basis));

    private static CapacityBasis Worse(CapacityBasis left, CapacityBasis right) => left > right ? left : right;
}

// What one value of a part is at a number of players, from the runs of that part.
internal static class CapacityLine
{
    // Bots that did not all join still count as the size that they were meant to be.
    private const double SameSize = 0.05;

    internal static CapacityEstimate? At(IEnumerable<CapacityRun> runs, string metric, double players)
    {
        var sizes = runs
            .Where(run => run.Values.ContainsKey(metric))
            .GroupBy(run => run.Players)
            .OrderBy(size => size.Key)
            .Select(size => (Players: (double)size.Key, Low: size.Min(run => run.Values[metric]), High: size.Max(run => run.Values[metric])))
            .ToArray();
        if (sizes.Length == 0 || players <= 0)
        {
            return null;
        }

        var nearest = sizes.MinBy(size => Math.Abs(size.Players - players));
        if (Math.Abs(nearest.Players - players) <= players * SameSize)
        {
            var scale = players / nearest.Players;
            return new(nearest.Low * scale, nearest.High * scale, CapacityBasis.Measured);
        }

        if (sizes.Length == 1)
        {
            // In proportion is all that one size can say.
            var scale = players / sizes[0].Players;
            return new(sizes[0].Low * scale, sizes[0].High * scale, CapacityBasis.Extrapolated);
        }

        if (players > sizes[0].Players && players < sizes[^1].Players)
        {
            var after = Array.FindIndex(sizes, size => size.Players > players);
            var (left, right) = (sizes[after - 1], sizes[after]);
            var part = (players - left.Players) / (right.Players - left.Players);
            return new(left.Low + ((right.Low - left.Low) * part), left.High + ((right.High - left.High) * part), CapacityBasis.Between);
        }

        if (players < sizes[0].Players)
        {
            // The fixed part of the smallest run stays, so a small number is too high and never too low.
            return new(sizes[0].Low * players / sizes[0].Players, sizes[0].High, CapacityBasis.Between);
        }

        // When the last step rose faster than the ones before, a line through all of them is too low.
        var low = Through(sizes.Select(size => (size.Players, size.Low)).ToArray(), players);
        var points = sizes.Select(size => (size.Players, size.High)).ToArray();
        var high = Math.Max(Math.Max(Through(points, players), Through(points[^2..], players)), sizes[^1].High);
        return new(Math.Min(Math.Max(low, sizes[^1].Low), high), high, CapacityBasis.Extrapolated);
    }

    // The straight line with the smallest error in proportion to the size, so that the largest run
    // does not decide the fixed part alone.
    private static double Through((double Players, double Value)[] points, double players)
    {
        double weights = 0, x = 0, y = 0, xx = 0, xy = 0;
        foreach (var (size, value) in points)
        {
            var weight = 1 / (size * size);
            weights += weight;
            x += weight * size;
            y += weight * value;
            xx += weight * size * size;
            xy += weight * size * value;
        }

        var slope = ((weights * xy) - (x * y)) / ((weights * xx) - (x * x));
        var start = (y - (slope * x)) / weights;
        return start + (slope * players);
    }
}
