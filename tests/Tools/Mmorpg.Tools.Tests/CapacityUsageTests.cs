using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class CapacityUsageTests
{
    private static readonly DateTime Start = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AnIntervalBetweenSamplesGetsItsPartOfTheTotals()
    {
        // 2 processors in the first ten seconds and 4 in the next ten.
        var usage = new CapacityUsage([Sample(-10, 0), Sample(0, 0), Sample(10, 20), Sample(20, 60)], [(At(5), 1), (At(15), 3)]);

        Assert.Equal(3, usage.Process(CapacityMetric.GameService, At(5), At(15)), 6);
        Assert.Equal(1.5, usage.Container(CapacityMetric.Postgres, At(5), At(15)), 6);
        Assert.Equal(4.5, usage.Counted(At(5), At(15)), 6);
        Assert.Equal(300, usage.WalBytesPerSecond(At(5), At(15)), 6);
        Assert.Equal(3, usage.TransactionsPerSecond(At(5), At(15), name => name == "game"), 6);
        Assert.Equal(1, usage.Others(At(0), At(10)));
        Assert.Null(usage.Others(At(16), At(20)));
        Assert.Throws<InvalidDataException>(() => usage.Computer(At(15), At(25)));
    }

    [Fact]
    public void APhaseShorterThanTheTimeBetweenReadingsIsReadFromTheReadingsAroundIt()
    {
        var usage = new CapacityUsage([Sample(-10, 0), Sample(0, 0), Sample(10, 20), Sample(20, 60)], [(At(5), 1), (At(15), 3)]);

        Assert.Throws<InvalidDataException>(() => usage.Process(CapacityMetric.GameService, At(12), At(13)));
        var (from, to) = usage.Around(At(12), At(13));

        Assert.Equal((At(10), At(20)), (from, to));
        Assert.Equal(4, usage.Process(CapacityMetric.GameService, from, to), 6);
        Assert.Equal(3, usage.OthersPeak(At(0), At(20)));
        Assert.Equal(0, usage.OthersPeak(At(16), At(20)));
    }

    [Fact]
    public void WhatIsLostOrNeverRanIsAnErrorAndNotACostOfNothing()
    {
        var usage = new CapacityUsage([Sample(-10, 0), Sample(0, 0), Sample(10, 20), Sample(20, 60, false), Sample(30, 80)], []);

        Assert.Throws<InvalidDataException>(() => usage.Process(CapacityMetric.SocialService, At(5), At(15)));
        // The reading at 20 seconds is missing, so an interval around it has no true number.
        Assert.Throws<InvalidDataException>(() => usage.Process(CapacityMetric.GameService, At(5), At(25)));
        Assert.Equal(2, usage.Process(CapacityMetric.GameService, At(0), At(10)), 6);
    }

    [Fact]
    public void AServerThatRanBeforeTheMeasurementIsNotCounted()
    {
        UsageSample WithLocalStack(double at, double seconds)
        {
            var sample = Sample(at, seconds);
            return sample with
            {
                Processes = new Dictionary<string, UsageOf>(sample.Processes) { [$"{CapacityMetric.GameService}:7"] = new(500 + (at * 3), 100) }
            };
        }

        var usage = new CapacityUsage([WithLocalStack(-10, 0), WithLocalStack(0, 0), WithLocalStack(10, 20), WithLocalStack(20, 40)], []);

        Assert.Equal(2, usage.Process(CapacityMetric.GameService, At(5), At(15)), 6);
    }

    [Theory]
    [InlineData(true, 60, 1.0, 2.0, 9000, "Cost")]
    [InlineData(true, 60, 1.0, 9.0, 9000, "Cost")]
    [InlineData(true, 75, 1.0, 2.0, 9000, "Holds")]
    [InlineData(true, 60, 2.6, 2.7, 9000, "Invalid")]
    [InlineData(true, 60, null, 0.0, 9000, "Invalid")]
    [InlineData(true, 60, 1.0, 2.0, 500, "Invalid")]
    [InlineData(false, 60, 1.0, 2.0, 9000, "Failed")]
    [InlineData(false, 60, 1.0, 9.0, 9000, "Invalid")]
    [InlineData(false, 60, 3.0, 4.0, 9000, "Invalid")]
    public void ADisturbedRunSaysNothing(bool held, double busy, double? others, double peak, double free, string expected)
    {
        var (verdict, reasons) = CapacityRules.Judge(held, null, busy, others, peak, free);

        Assert.Equal(expected, verdict.ToString());
        Assert.Equal(expected != "Cost", reasons.Length > 0);
    }

    [Theory]
    [InlineData(false, 150, 8900, "Failed")]
    [InlineData(false, 250, 1300, "Failed")]
    [InlineData(false, 251, 8900, "Invalid")]
    [InlineData(false, 100, 1100, "Invalid")]
    [InlineData(false, 100, 400, "Failed")]
    [InlineData(true, 251, 900, "Cost")]
    public void ALateGeneratorIsNoLimitOfAService(bool held, double lateness, double slowest, string expected)
    {
        var (verdict, reasons) = CapacityRules.Judge(held, null, 60, 1, 2, 9000, lateness, slowest);

        Assert.Equal(expected, verdict.ToString());
        Assert.Equal(expected == "Invalid", reasons.Any(reason => reason.Contains("late at p99", StringComparison.Ordinal)));
    }

    private static DateTime At(double seconds) => Start.AddSeconds(seconds);

    private static UsageSample Sample(double at, double seconds, bool withService = true) => new(
        At(at), seconds * 2, 9000,
        // The first reading is from before the services start.
        at >= 0 && withService ? new Dictionary<string, UsageOf> { [$"{CapacityMetric.GameService}:12"] = new(seconds, 100) } : new Dictionary<string, UsageOf>(),
        new Dictionary<string, UsageOf> { ["shooter-mmo-tests-postgres-1"] = new(seconds / 2, 200) },
        new Dictionary<string, DatabaseTotals>
        {
            ["shooter-mmo-tests-postgres-1"] = new((long)seconds * 100, new Dictionary<string, long> { ["game"] = (long)seconds, ["postgres"] = 5 })
        });
}
