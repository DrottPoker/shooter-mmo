using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class CapacityCalculationTests
{
    private static readonly DateTime Day = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    // Nothing is slower or fuller than measured, so a plan is the measured amount.
    private static readonly CapacityAssumptions Plain = new(
        VisitMinutes: 60, JoinsPerVisit: 1, AverageShareOfPeak: 0.5, RushStartShare: 1, RushMinutes: 30, SlowerServerFactor: 1,
        HighestUtilization: 1, HistoryDays: 10, ItemResultDays: 1, ComputerProcessors: 16, ComputerMemoryGigabytes: 64, ComputerGigabits: 10,
        DatabaseMemoryGigabytes: 32, ProcessorsPerServiceProcess: 4, FriendsPerPlayer: 20, WorstKnownMiss: 0);

    [Fact]
    public void ASizeThatWasRunIsMeasuredWithItsLowestAndHighestCost()
    {
        CapacityRun[] runs = [Group(10_000, 2), Group(9_900, 1.98), Group(5_000, 0.5)];

        var estimate = CapacityLine.At(runs, CapacityMetric.ServiceProcessors, 10_000)!;

        Assert.Equal(CapacityBasis.Measured, estimate.Basis);
        Assert.Equal(2, estimate.High, 6);
    }

    [Fact]
    public void BeyondTheRunsALineKeepsTheFixedPart()
    {
        // 1 processor and 1 more for every 1,000 players.
        CapacityRun[] runs = [Group(1_000, 2), Group(2_000, 3), Group(5_000, 6)];

        var beyond = CapacityLine.At(runs, CapacityMetric.ServiceProcessors, 20_000)!;
        var between = CapacityLine.At(runs, CapacityMetric.ServiceProcessors, 3_000)!;

        Assert.Equal(CapacityBasis.Extrapolated, beyond.Basis);
        Assert.Equal(21, beyond.High, 6);
        Assert.Equal(CapacityBasis.Between, between.Basis);
        Assert.Equal(4, between.High, 6);
        Assert.Null(CapacityLine.At([], CapacityMetric.ServiceProcessors, 1_000));
    }

    [Fact]
    public void ACostThatRisesFasterThanThePlayersIsNeverSmoothedAway()
    {
        CapacityRun[] runs = [Group(1_000, 1), Group(2_000, 2.1), Group(5_000, 6), Group(10_000, 20)];

        // The last two sizes rise by 2.8 for every 1,000.
        Assert.Equal(48, CapacityLine.At(runs, CapacityMetric.ServiceProcessors, 20_000)!.High, 6);
    }

    [Fact]
    public void ALimitHasTheMarginForASlowerProcessorToo()
    {
        CapacityRun[] runs =
        [
            .. Everything(), Worker(1_250, 3),
            Worker(1_500, 4) with { Verdict = CapacityVerdict.Failed, Reasons = ["Slow."], BusyPercent = 60 }
        ];

        var answer = new CapacityCalculation(runs, Plain with { SlowerServerFactor = 1.5 }, 1).Answer(new(100_000));

        Assert.Equal(1_250 / 1.5 / 1_000, Room(answer, "Players in one Shard").Times, 6);
    }

    [Fact]
    public void AServiceThatUsedUpItsProcessorsCanGetMore()
    {
        CapacityRun[] runs =
        [
            .. Everything(),
            Service(CapacityPart.Social, 200_000, 7.8, 1) with { Instances = 2, GivenProcessors = 8, Verdict = CapacityVerdict.Failed, BusyPercent = 60 }
        ];

        Assert.False(Room(Answer(runs, 100_000), "Players in SocialService").LimitFound);
    }

    [Fact]
    public void ABrokenLargerRunIsNamedWhereNoLimitWasFound()
    {
        var broken = Worker(1_250, 3) with { Verdict = CapacityVerdict.Invalid, Reasons = ["It crashed."] };

        Assert.Contains("It crashed.", Room(Answer([.. Everything(), broken], 100_000), "Players in one Shard").Why, StringComparison.Ordinal);
    }

    [Fact]
    public void ShardsAndGroupsAreMultipliedAndPackedOnComputers()
    {
        var answer = Answer(Everything(), 100_000);

        Assert.Equal((100, 10), (answer.Size.Shards, answer.Size.Groups));
        var worker = Need(answer, "SimulationWorker");
        Assert.Equal(CapacityBasis.Multiplied, worker.Processors.Basis);
        Assert.Equal(200, worker.Processors.High, 6);
        // 2 processors each, so 8 on a computer.
        Assert.Equal(13, worker.Computers);
        // 6 processors each: two on a computer, and a copy of each on another.
        var database = Need(answer, "Game database");
        Assert.Equal((10, 10), (database.Units, database.Computers));
        Assert.Empty(answer.Missing);
    }

    [Fact]
    public void AGroupMayHoldTwiceAsManyPlayers()
    {
        var runs = Everything().Append(Group(20_000, 8, 12)).ToArray();

        var answer = new CapacityCalculation(runs, Plain).Answer(new(100_000, 1000, 20_000));

        Assert.Equal(5, answer.Size.Groups);
        Assert.Equal(60, Need(answer, "Game database").Processors.High, 6);
        Assert.Throws<InvalidDataException>(() => new CapacityCalculation(runs, Plain).Answer(new(100_000, 3000, 10_000)));
    }

    [Fact]
    public void APlanIsForASlowerServerThatIsNotFull()
    {
        var answer = new CapacityCalculation(Everything(), Plain with { SlowerServerFactor = 1.5, HighestUtilization = 0.6 })
            .Answer(new(1_000));

        var worker = Need(answer, "SimulationWorker");
        Assert.Equal(2, worker.Processors.High, 6);
        Assert.Equal(5, worker.PlanProcessors, 6);
    }

    // A new measurement has no predictions yet, and the calculated numbers are no better for it.
    [Theory]
    [InlineData(null, 1.4)]
    [InlineData(1.1, 1.4)]
    [InlineData(1.6, 1.6)]
    public void ACalculatedCostHasTheWorstMissEverFound(double? widening, double factor)
    {
        var runs = Everything().Append(Worker(2_000, 6)).ToArray();
        var answer = new CapacityCalculation(runs, Plain with { WorstKnownMiss = 0.4 }, widening);

        Assert.Equal(4 * factor, Need(answer.Answer(new(1_500, 1_500, 10_500)), "SimulationWorker").PlanProcessors, 6);
        // A size that was run needs no such margin.
        Assert.Equal(2, Need(answer.Answer(new(1_000)), "SimulationWorker").PlanProcessors, 6);
    }

    [Fact]
    public void EachGameServiceProcessOfAGroupCanCarryItAlone()
    {
        var answer = Answer(Everything(), 100_000);

        var service = Need(answer, "GameService");
        Assert.Equal(service.Processors.High * 2, service.PlanProcessors, 6);
        Assert.Equal(2, Need(Answer(Everything(), 1_000), "GameService").Computers);
    }

    [Fact]
    public void ADatabaseThatNeedsMoreThanOneComputerDoesNotFit()
    {
        var runs = Everything().Where(run => run.Part != CapacityPart.Group).Append(Group(10_000, 4, 17)).ToArray();

        var answer = Answer(runs, 100_000);

        Assert.Null(Need(answer, "Game database").Computers);
        var room = answer.Rooms[0];
        Assert.Equal("Game database of a group", room.Name);
        Assert.Equal(16d / 17, room.Times, 6);
    }

    [Fact]
    public void ALimitThatNoRunFoundIsNeverFirst()
    {
        // The largest Shard that ran is just as large as needed, but it held.
        var answer = Answer(Everything(), 100_000);

        Assert.False(Room(answer, "Players in one Shard").LimitFound);
        Assert.True(answer.Rooms[0].LimitFound);

        var limited = Answer([.. Everything(), Worker(1_250, 3) with { Verdict = CapacityVerdict.Failed, Reasons = ["Slow."], BusyPercent = 60 }], 100_000);
        Assert.True(Room(limited, "Players in one Shard").LimitFound);
        Assert.Equal(1, Room(limited, "Players in one Shard").Times, 6);

        // The computer was full, so this says nothing about the worker.
        var full = Answer([.. Everything(), Worker(1_250, 3) with { Verdict = CapacityVerdict.Failed, BusyPercent = 95 }], 100_000);
        Assert.False(Room(full, "Players in one Shard").LimitFound);
    }

    [Fact]
    public void OnlyAQuietRunSetsACost()
    {
        var runs = Everything()
            .Append(Worker(1_000, 9) with { Verdict = CapacityVerdict.Invalid })
            .Append(Worker(1_000, 9) with { Verdict = CapacityVerdict.Holds })
            .ToArray();

        Assert.Equal(200, Need(Answer(runs, 100_000), "SimulationWorker").Processors.High, 6);

        var none = Answer([.. runs.Where(run => run.Part != CapacityPart.Worker || run.Verdict != CapacityVerdict.Cost)], 100_000);
        Assert.Contains(none.Missing, line => line.Contains(CapacityPart.Worker, StringComparison.Ordinal));
        Assert.DoesNotContain(none.Needs, need => need.Name.StartsWith("SimulationWorker", StringComparison.Ordinal));
    }

    [Fact]
    public void TheRealGameAndOldHistoryRaiseTheCostOfAGroup()
    {
        // The real World writes 1.5 times the log of a synthetic Shard, and deletes add half to the processor
        // time. The Shard of 500 is not the size that is planned.
        var runs = Everything()
            .Where(run => run.Part is not (CapacityPart.Worker or CapacityPart.GroupWithDeletes))
            .Append(With(Worker(1_000, 2), (CapacityMetric.WalBytes, 1_500), (CapacityMetric.Transactions, 80), (CapacityMetric.DatabaseProcessors, 0.9)))
            .Append(With(Worker(500, 2), (CapacityMetric.WalBytes, 5_000)))
            .Append(Group(500, 0.2, 0.3))
            .Append(Group(10_000, 4, 9) with { Part = CapacityPart.GroupWithDeletes })
            .ToArray();

        var answer = Answer(runs, 10_000);

        // 0.3 processors more for each of the ten Shards, and then half as much again.
        CapacityCorrection For(string metric) => Assert.Single(answer.Corrections, correction => correction.Metric == metric);
        var database = For(CapacityMetric.DatabaseProcessors);
        Assert.Equal((0.3, 1.5), (Math.Round(database.RealGame, 6), database.Deletes));
        Assert.Equal((6 + (10 * 0.3)) * 1.5, Need(answer, "Game database").Processors.High, 6);
        Assert.Equal((500, 1), (For(CapacityMetric.WalBytes).RealGame, For(CapacityMetric.WalBytes).Deletes));
        Assert.Equal((0, 1), (For(CapacityMetric.Transactions).RealGame, For(CapacityMetric.Transactions).Deletes));
    }

    [Fact]
    public void OldLoginsRaiseTheDirectorysCostForEveryNumberOfGroups()
    {
        // With 100 groups nobody measured the history, which doubles the database's work with 10.
        CapacityRun[] runs =
        [
            .. Everything().Where(run => run.Part != CapacityPart.DirectoryWithHistory),
            Service(CapacityPart.DirectoryVisits, 1_000_000, 10, 20) with { Groups = 100 },
            Service(CapacityPart.DirectoryWithHistory, 100_000, 1, 4)
        ];

        Assert.Equal(4, Need(Answer(runs, 100_000), "Directory database").Processors.High, 6);
        Assert.Equal(40, Need(Answer(runs, 1_000_000), "Directory database").Processors.High, 6);
        Assert.Contains(Answer(Everything().Where(run => run.Part != CapacityPart.DirectoryWithHistory).ToArray(), 100_000).Missing,
            line => line.Contains("old logins", StringComparison.Ordinal));
    }

    // 10,000 players with half of them online on average play 120,000 hours a day.
    [Fact]
    public void TheResultsOfItemOperationsCountForTheirOwnShorterTime()
    {
        double Kept(params (string Name, double Value)[] values) =>
            Assert.Single(
                Answer([.. Everything().Select(run => run.Part == CapacityPart.Group ? With(run, values) : run)], 10_000).Amounts,
                amount => amount.Name == "History kept, one group").Value.High;

        Assert.Equal(
            1_200,
            Kept((CapacityMetric.HistoryBytesPerPlayerHour, 1_000_000), (CapacityMetric.JoinHistoryBytes, 0)),
            6);
        Assert.Equal(
            720 + 48,
            Kept(
                (CapacityMetric.HistoryBytesPerPlayerHour, 600_000),
                (CapacityMetric.ItemResultBytesPerPlayerHour, 400_000),
                (CapacityMetric.JoinHistoryBytes, 0)),
            6);
    }

    [Fact]
    public void TheShardListThroughTheProxyGrowsWithTheShards()
    {
        CapacityEstimate Lists(int players) =>
            Assert.Single(Answer(Everything(), players).Amounts, amount => amount.Name.StartsWith("Shard and character lists", StringComparison.Ordinal)).Value;

        // The run had ten groups and sent 5,000 bytes for a request.
        Assert.Equal(Lists(100_000).Low * 10, Lists(1_000_000).Low, 6);
        Assert.Equal(Lists(100_000).High * 100, Lists(1_000_000).High, 6);
    }

    [Fact]
    public void AFailedRunWithOneSocialProcessIsNoLimitOfSeveral()
    {
        CapacityRun[] runs =
        [
            .. Everything(),
            Service(CapacityPart.Social, 30_000, 3, 1) with { Instances = 1, Verdict = CapacityVerdict.Failed, Reasons = ["Slow."], BusyPercent = 40 }
        ];

        var room = Room(Answer(runs, 100_000), "Players in SocialService");
        Assert.False(room.LimitFound);
        Assert.Equal(100_000, room.Reaches, 6);
    }

    [Fact]
    public void ARushAddsNewPlayersToTheOnesWhoReplaceOthers()
    {
        var rush = Plain with { RushStartShare = 0.5 };

        // 50,000 in 30 minutes, and at the end 100,000 online of whom one in 3,600 leaves every second.
        Assert.Equal((50_000 / 1800d) + (100_000 / 3600d), rush.RushLoginsPerSecond(100_000), 6);
        Assert.Equal(2, rush.RushFactor, 6);
    }

    [Fact]
    public void PasswordsCostTheSameForEveryLogin()
    {
        // The logins run used 5 processors for 20 logins a second; 100,000 players make 27.8.
        var directory = Need(Answer(Everything(), 100_000), "DirectoryService");

        Assert.Equal(1 + (100_000 / 3600d * 0.25), directory.Processors.High, 6);
        // 7.9 processors in processes of 4, and one more so that one can stop.
        Assert.Equal(3, directory.Units);
    }

    [Fact]
    public void MoreSocialProcessesPutMoreFriendsApart()
    {
        // One process needs three quarters of what two need at the same size.
        CapacityRun[] runs =
        [
            .. Everything().Where(run => run.Part != CapacityPart.Social),
            Service(CapacityPart.Social, 100_000, 12, 2) with { Instances = 2 },
            Service(CapacityPart.Social, 100_000, 9, 2) with { Instances = 1 }
        ];

        var social = Need(Answer(runs, 100_000), "SocialService");

        // Each change goes to most of the eight others, so nine processes need 31 processors: eight and one spare.
        Assert.Equal(9, social.Units);
        var others = 8 * (1 - Math.Pow(8 / 9d, 20)) / (1 - Math.Pow(0.5, 20));
        Assert.Equal(12 * (0.75 + (0.25 * others)), social.Processors.High, 6);
    }

    [Fact]
    public void APredictionUsesSmallerRunsAndIsComparedWithLaterOnes()
    {
        CapacityRun[] before = [Group(2_000, 3), Group(5_000, 6), Group(10_000, 99)];
        var prediction = CapacityPredictions.Create(before, CapacityPart.Group, 10_000, 1, Day.AddHours(1));
        Assert.Equal(11, prediction.Values[CapacityMetric.ServiceProcessors].High, 6);

        var after = Group(10_000, 13.2) with { Date = Day.AddHours(2) };
        var rows = CapacityPredictions.Compare([prediction], [.. before, after]);

        var service = Assert.Single(rows, row => row.Metric == CapacityMetric.ServiceProcessors);
        Assert.Equal(0.2, service.Miss, 6);
        Assert.False(service.IsGood);
        Assert.Equal(1.2, CapacityPredictions.Widening(rows)!.Value, 6);

        var full = CapacityPredictions.Compare([prediction], [after with { Verdict = CapacityVerdict.Holds }]);
        Assert.False(Assert.Single(full, row => row.Metric == CapacityMetric.ServiceProcessors).Counts);
        Assert.True(Assert.Single(full, row => row.Metric == CapacityMetric.WalBytes).Counts);
        Assert.Null(CapacityPredictions.Widening(full));
        var failed = CapacityPredictions.Compare([prediction], [after with { Verdict = CapacityVerdict.Failed }]);
        Assert.NotEmpty(failed);
        Assert.DoesNotContain(failed, row => row.Counts);
        Assert.Empty(CapacityPredictions.Compare([prediction], [after with { Servers = "newer" }]));
        Assert.Throws<InvalidDataException>(() => CapacityPredictions.Create(before, CapacityPart.Group, 5_000, 1, Day));
    }

    [Fact]
    public void PartsWhoseServersChangedSinceTheirRunsAreNamed()
    {
        CapacityRun[] runs = [Worker(1_000, 2) with { Servers = "a" }, Worker(500, 1) with { Servers = "a" }, Group(1_000, 1) with { Servers = "b" }];

        Assert.Equal([CapacityPart.Worker], CapacityCollector.OlderParts(runs, _ => "b"));
        Assert.Empty(CapacityCollector.OlderParts(runs, part => part == CapacityPart.Worker ? "a" : "b"));
    }

    [Fact]
    public void RunsOfOtherServersOrComputersAreNeverMixed()
    {
        var old = Group(1_000, 1) with { Servers = "a" };
        var repeated = Group(1_000, 2) with { Servers = "a" };
        var larger = Group(2_000, 2) with { Servers = "a" };

        Assert.Equal([repeated, larger], CapacityCollector.Merge([old, larger], [repeated], _ => "a"));
        var broken = Group(5_000, 0) with { Servers = "a", Id = "directory" };
        var good = Group(5_000, 3) with { Servers = "a", Id = "directory/visits x1" };
        Assert.Equal([good], CapacityCollector.Merge([broken], [good], _ => "a"));
        Assert.Equal([larger with { Servers = "b" }], CapacityCollector.Merge([old], [larger with { Servers = "b" }], _ => "b"));
        Assert.Throws<InvalidDataException>(() => CapacityCollector.Merge([], [old, larger with { Computer = "other" }], _ => "a"));
        Assert.Throws<InvalidDataException>(() => CapacityCollector.Merge([], [old, larger with { Servers = "b" }], _ => "a"));
    }

    [Fact]
    public void AChangeInSocialServiceReplacesOnlyTheRunsWithIt()
    {
        static string New(string part) => CapacityPart.RunsSocialService(part) ? "new" : "same";
        var group = Group(1_000, 1) with { Servers = "same" };
        var social = Group(1_000, 1) with { Part = CapacityPart.Social, Id = "social-1000/normal", Servers = "old" };
        var proxy = social with { Part = CapacityPart.ProxySocial, Id = "proxy-social-1000/normal" };
        var measured = social with { Players = 2_000, Id = "social-2000/normal", Servers = "new" };

        Assert.Equal([group, measured], CapacityCollector.Merge([group, social, proxy], [measured], New));
    }

    [Theory]
    [InlineData("SocialService", CapacityPart.Social, CapacityPart.Worker)]
    [InlineData("SimulationWorker", CapacityPart.Worker, CapacityPart.Group)]
    [InlineData("GameProtocol", CapacityPart.Worker, CapacityPart.ProxySocial)]
    public void CodeCountsOnlyForThePartsThatRunIt(string name, string with, string without)
    {
        Assert.True(CapacityPart.Runs(with, name));
        Assert.False(CapacityPart.Runs(without, name));
        Assert.True(CapacityPart.Runs(without, "Common"));
    }

    [Fact]
    public void ThePageAnswersForEverySizeAndEscapesItsText()
    {
        var runs = Everything().Append(Worker(1_250, 3) with { Verdict = CapacityVerdict.Failed, Reasons = ["<slow>"] }).ToArray();
        var calculation = new CapacityCalculation(runs, Plain);

        var page = CapacityPage.Create([calculation.Answer(new(20_000)), calculation.Answer(new(1_000_000))], Plain, runs, [], [CapacityPart.Worker]);

        Assert.Contains("20,000 players", page, StringComparison.Ordinal);
        Assert.Contains("1,000,000 players", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<slow>", page, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCheckedInFilesCanBeRead()
    {
        var folder = Path.Combine(RepositoryPaths.Root, "tools", "capacity");

        Assert.True(Files.Read<CapacityAssumptions>(Path.Combine(folder, "assumptions.json")).RushFactor >= 1);
        var runs = Files.Read<CapacityRun[]>(Path.Combine(folder, "measurements.json"));
        Assert.Equal(runs.Length, runs.Select(run => run.Id).Distinct().Count());
        Assert.NotNull(Files.Read<CapacityPrediction[]>(Path.Combine(folder, "predictions.json")));
    }

    private static CapacityAnswer Answer(CapacityRun[] runs, int players) => new CapacityCalculation(runs, Plain, 1).Answer(new(players));

    private static CapacityNeed Need(CapacityAnswer answer, string name) =>
        Assert.Single(answer.Needs, need => need.Name.StartsWith(name, StringComparison.Ordinal));

    private static CapacityRoom Room(CapacityAnswer answer, string name) => Assert.Single(answer.Rooms, room => room.Name == name);

    private static CapacityRun[] Everything() =>
    [
        Worker(1_000, 2),
        Group(1_000, 0.4, 0.6),
        Group(10_000, 4, 6),
        Group(10_000, 4, 6) with { Part = CapacityPart.GroupWithDeletes },
        Service(CapacityPart.DirectoryVisits, 100_000, 1, 2),
        Service(CapacityPart.DirectoryWithHistory, 100_000, 1, 2),
        With(Service(CapacityPart.DirectoryLogins, 100_000, 5, 0), (CapacityMetric.PerSecond, 20)),
        Service(CapacityPart.Social, 100_000, 3, 1) with { Instances = 2 },
        Service(CapacityPart.Social, 100_000, 3, 1) with { Instances = 1 },
        With(Service(CapacityPart.ProxySocial, 10_000, 0.5, 0), (CapacityMetric.BytesSent, 1_000)),
        With(Service(CapacityPart.ProxyRequests, 1_000, 0.1, 0), (CapacityMetric.BytesSent, 500_000)) with { Groups = 10 }
    ];

    private static CapacityRun Worker(int players, double processors) => Run(CapacityPart.Worker, players,
        (CapacityMetric.WorkerProcessors, processors), (CapacityMetric.WorkerMegabytes, 500), (CapacityMetric.BitsOut, 1e8), (CapacityMetric.BitsIn, 1e7),
        (CapacityMetric.DatagramsOut, 20_000), (CapacityMetric.WalBytes, players), (CapacityMetric.Transactions, players * 0.1));

    private static CapacityRun Group(int players, double service, double database = 1) => Run(CapacityPart.Group, players,
        (CapacityMetric.ServiceProcessors, service), (CapacityMetric.DatabaseProcessors, database), (CapacityMetric.ServiceMegabytes, 300),
        (CapacityMetric.WalBytes, players), (CapacityMetric.Transactions, players * 0.1),
        (CapacityMetric.JoinServiceSeconds, 0), (CapacityMetric.JoinDatabaseSeconds, 0), (CapacityMetric.JoinWalBytes, 0));

    private static CapacityRun Service(string part, int players, double service, double database) => Run(part, players,
        (CapacityMetric.ServiceProcessors, service), (CapacityMetric.DatabaseProcessors, database), (CapacityMetric.ServiceMegabytes, 300),
        (CapacityMetric.RedisProcessors, 0.1), (CapacityMetric.RedisMegabytes, 50), (CapacityMetric.WalBytes, 1_000), (CapacityMetric.Requests, 100));

    private static CapacityRun With(CapacityRun run, params (string Name, double Value)[] values)
    {
        var changed = new SortedDictionary<string, double>(run.Values, StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            changed[name] = value;
        }

        return run with { Values = changed };
    }

    private static CapacityRun Run(string part, int players, params (string Name, double Value)[] values) => new(
        $"{part}-{players}", part, players, CapacityVerdict.Cost, [], Day, "commit", "computer", 40, 1, 0.5,
        new(values.ToDictionary(value => value.Name, value => value.Value), StringComparer.Ordinal));
}
