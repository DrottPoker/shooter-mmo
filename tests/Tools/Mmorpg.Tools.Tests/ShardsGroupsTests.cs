using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The game-service mode with two Shard Groups: its scenarios and plan, the moves, and the rules that
// prove that nothing was lost or doubled between the two databases.
public sealed class ShardsGroupsTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly StressLatencySummary Latency = new(100, 1, 2, 5, 9, 12, 3);
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private static readonly Guid Sword = Guid.NewGuid();
    private static readonly Guid Pelts = Guid.NewGuid();

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("shards-groups-");

    private static string LoadDirectory => Path.Combine(RepositoryPaths.Root, "tools", "load");

    private static string SmokePath => ScenarioPath("groups-smoke");

    [Fact]
    public void ASecondGroupGetsAServiceADatabaseAndShardsOfItsOwn()
    {
        var plan = Plan(ScenarioPath("groups-2"));
        var second = plan.SecondGroup!;

        Assert.Equal("8000", Argument(plan, "--bots"));
        Assert.Equal(["stress-shard-1", "stress-shard-2", "stress-shard-3", "stress-shard-4"], ShardIds(plan.GameServiceEnvironment));
        Assert.Equal(["stress-shard-5", "stress-shard-6", "stress-shard-7", "stress-shard-8"], ShardIds(second.GameServiceEnvironment));
        Assert.Equal("group-2", second.GameServiceEnvironment["Directory__ShardGroupId"]);
        Assert.DoesNotContain("Directory__ShardGroupId", plan.GameServiceEnvironment.Keys);
        Assert.NotEqual(
            plan.GameServiceEnvironment["ConnectionStrings__Postgres"],
            second.GameServiceEnvironment["ConnectionStrings__Postgres"]);
        Assert.Equal(second.GameServiceUrl, second.GameServiceEnvironment["ASPNETCORE_URLS"]);
        Assert.Contains(56433, plan.ContainerTcpPorts);
        Assert.True(File.Exists(Path.Combine(RepositoryPaths.Root, second.ComposeFile)));

        // The directory knows both, each by a secret of its own.
        var directory = plan.DirectoryServiceEnvironment;
        Assert.Equal(second.GameServiceUrl, directory["ShardGroups__group-2__PublicAddress"]);
        Assert.Equal(second.GameServiceEnvironment["Directory__Secret"], directory["ServiceAuthentication__ShardGroups__group-2"]);
        Assert.NotEqual(directory["ServiceAuthentication__ShardGroups__group-1"], directory["ServiceAuthentication__ShardGroups__group-2"]);
    }

    // What a second group costs only shows when both services have the same settings and limits.
    [Fact]
    public void BothGroupsHaveTheSameSettings()
    {
        var plan = Plan(SmokePath);
        string[] own = ["ASPNETCORE_URLS", "ConnectionStrings__Postgres", "Directory__ShardGroupId", "Directory__Secret"];

        Assert.Equal(Shared(plan.GameServiceEnvironment), Shared(plan.SecondGroup!.GameServiceEnvironment));

        IEnumerable<KeyValuePair<string, string>> Shared(IReadOnlyDictionary<string, string> environment)
        {
            return environment
                .Where(entry => !own.Contains(entry.Key) && !entry.Key.StartsWith("Simulation__Topology__", StringComparison.Ordinal))
                .OrderBy(entry => entry.Key, StringComparer.Ordinal);
        }
    }

    // DirectoryService refuses a Shard that two groups name.
    [Theory]
    [InlineData("groups-smoke")]
    [InlineData("groups-2")]
    public void NoShardBelongsToBothGroups(string scenario)
    {
        var plan = Plan(ScenarioPath(scenario));

        Assert.Empty(ShardIds(plan.GameServiceEnvironment).Intersect(ShardIds(plan.SecondGroup!.GameServiceEnvironment)));
        // The Shards of the settings file, which a test cannot take out, are renamed too.
        Assert.DoesNotContain(
            ShardIds(plan.GameServiceEnvironment).Concat(ShardIds(plan.SecondGroup!.GameServiceEnvironment)),
            id => id.StartsWith("local-", StringComparison.Ordinal));
        Assert.True(ShardIds(plan.GameServiceEnvironment).Length >= 2);
    }

    [Fact]
    public void ThePlanMasksTheSecretsOfTheSecondGroup()
    {
        var plan = Plan(SmokePath);

        Assert.Subset(plan.Sensitive.ToHashSet(), plan.GeneratorEnvironment.Keys.ToHashSet());
        Assert.Contains("ServiceAuthentication__ShardGroups__group-2", plan.Sensitive);
        Assert.DoesNotContain(plan.GeneratorArguments, plan.GeneratorEnvironment.Values.Contains);
    }

    // A benchmark names its scenario and its plan by their text.
    [Fact]
    public void AScenarioWithOneGroupSaysNothingAboutGroups()
    {
        var plan = Plan(ScenarioPath("shards-smoke"));
        var text = JsonSerializer.Serialize(StressLoadScenario.Load(ScenarioPath("shards-smoke")), JsonSerializerOptions.Web) + plan.ToJson();

        Assert.Null(plan.SecondGroup);
        Assert.DoesNotContain("secondGroup", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("shardGroups\"", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("groupMoves", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("group-2", text, StringComparison.Ordinal);
    }

    // groups-1 shows what a group costs alone, so it has to be one group of groups-2.
    [Fact]
    public void TheScenarioWithOneGroupHasTheLoadOfOneOfTheTwo()
    {
        var one = StressLoadScenario.Load(ScenarioPath("groups-1")).Shards!;
        var two = StressLoadScenario.Load(ScenarioPath("groups-2")).Shards!;

        Assert.Equal((one.Shards, one.PlayersPerShard), (two.ShardsPerGroup, two.PlayersPerShard));
        Assert.Equal(one.PerPlayer, two.PerPlayer with { GroupMovesPerMinute = null });
        Assert.Equal(one.Players / one.RampSeconds, two.Players / two.RampSeconds);
        Assert.Equal(StressLoadScenario.Load(ScenarioPath("shards-5x2000")).Shards!.PerPlayer, one.PerPlayer);
    }

    [Theory]
    [InlineData("shardGroups", "3", "'shardGroups' must be an integer between 1 and 2")]
    [InlineData("shardGroups", "1", "needs 'shardGroups' 2")]
    [InlineData("shards", "3", "do not divide evenly")]
    [InlineData("perPlayer", """{"itemOperationsPerMinute":3,"mobLootGrantsPerMinute":1,"itemStateReadsPerMinute":1,"groupMovesPerMinute":0}""", "groupMovesPerMinute")]
    public void AScenarioWhoseGroupsDoNotFitIsRefused(string property, string json, string message)
    {
        var path = Write(scenario => scenario[property] = JsonNode.Parse(json));

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Load(path));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AShardWithMovesKeepsRoomForThoseWhoCome()
    {
        var maximum = ShardsWorkerSettings.ReadMaximumPlayers(ShardsWorkerSettings.RepositoryPath(RepositoryPaths.Root));
        var most = (int)(maximum * ShardsScenario.MaximumFillWithMoves);

        Plan(Write(scenario => scenario["playersPerShard"] = most));
        var exception = Assert.Throws<StressGeneratorOptionException>(
            () => Plan(Write(scenario => scenario["playersPerShard"] = most + 1)));

        Assert.Contains("keeps room", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--game-services", "2")]
    [InlineData("--stop-game-service", "kill")]
    public void TwoGroupsTakeNoOtherGameServiceProcesses(string option, string value)
    {
        string[] overrides = option == "--game-services"
            ? [option, value]
            : ["--game-services", "2", option, value, "--duration-seconds", "90"];

        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(SmokePath, overrides));

        Assert.Contains("two Shard Groups", exception.Message, StringComparison.Ordinal);
    }

    // The generator repeats the service's limit, which is internal, so its source is read.
    [Fact]
    public void TheMoveLimitIsTheServicesOwn()
    {
        var source = File.ReadAllText(Path.Combine(
            RepositoryPaths.Root, "src", "Server", "GameService.Accounts", "Moves", "CharacterMoves.cs"));

        Assert.Contains($"MaximumMoves = {ShardsMoves.ServiceLimit};", source, StringComparison.Ordinal);
        Assert.Contains($"MovesWindow = TimeSpan.FromMinutes({ShardsMoves.ServiceWindow.TotalMinutes:0});", source, StringComparison.Ordinal);
    }

    // At two moves a minute the smoke may last until a player could move an eleventh time.
    [Fact]
    public void ARunWhosePlayersWouldMeetTheMoveLimitIsRefused()
    {
        Plan(SmokePath, "--duration-seconds", "261");

        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(SmokePath, "--duration-seconds", "300"));

        Assert.Contains("at most 10", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlayersFillTheGroupsEvenlyAndAMoverTakesTheEmptiestShardOfTheOther()
    {
        var scenario = StressLoadScenario.Load(ScenarioPath("groups-2")).Shards!;
        var placement = new ShardsPlacement(scenario);

        var placed = Enumerable.Range(1, scenario.Players).Select(placement.Place).ToArray();

        Assert.All(placed.GroupBy(shard => shard), shard => Assert.Equal(scenario.PlayersPerShard, shard.Count()));
        Assert.Equal(placed.Length / 2, placed.Count(shard => scenario.GroupOf(shard) == 1));
        // Shard 5 has one more after the first move, so the next goes elsewhere.
        Assert.Equal(5, placement.Move(1));
        Assert.Equal(6, placement.Move(1));
        // And Shard 1 is now the emptiest of its group.
        Assert.Equal(1, placement.Move(7));
        Assert.Equal(1, placement.Move(7));
    }

    [Fact]
    public void TheGeneratorNeedsTheSecondGroupExactlyWhenTheScenarioHasOne()
    {
        var plan = Plan(SmokePath);
        var options = Parse(plan, plan.GeneratorArguments);

        Assert.Equal(StressSecondGroupPlan.Url, options.SecondGroup!.GameServiceUrl.OriginalString);
        Assert.Equal([options.SecondGroup.GameServiceUrl], options.GameServiceAddressesOf(2));
        var worker = ShardsWorkerSettings.Create(ShardsWorkerSettings.RepositoryPath(RepositoryPaths.Root), 2, options);
        Assert.Equal([options.SecondGroup.GameServiceUrl], worker.GameServiceAddresses);

        Assert.Throws<StressGeneratorOptionException>(() => Parse(plan, Without(plan, "--second-group-url")));
        Assert.Throws<StressGeneratorOptionException>(() => Parse(plan, Without(plan, "--confirm-disposable-second-group-database")));
        Assert.Throws<StressGeneratorOptionException>(() => Parse(plan, [.. plan.GeneratorArguments, "--game-service-process-id", "12"]));
        var one = Plan(ScenarioPath("shards-smoke"));
        Assert.Throws<StressGeneratorOptionException>(
            () => Parse(one, [.. one.GeneratorArguments, "--second-group-url", StressSecondGroupPlan.Url]));
    }

    [Theory]
    [InlineData("127.0.0.1", "shooter_mmo", "shooter_mmo", StressLoadPlan.Database)]
    [InlineData("127.0.0.1", "another_stress_database", "another_stress_database", StressLoadPlan.Database)]
    [InlineData("127.0.0.1", StressSecondGroupPlan.Database, "", StressLoadPlan.Database)]
    [InlineData("database.example.com", StressSecondGroupPlan.Database, StressSecondGroupPlan.Database, StressLoadPlan.Database)]
    // The first group's database gets gold too, so it is as strict there.
    [InlineData("127.0.0.1", StressSecondGroupPlan.Database, StressSecondGroupPlan.Database, "another_stress_database")]
    public void GoldIsRefusedInEveryOtherDatabase(string host, string database, string confirmed, string firstDatabase)
    {
        Assert.Throws<StressGeneratorOptionException>(() => ShardsDatabase.Create(
            Connection("127.0.0.1", firstDatabase),
            firstDatabase,
            Connection("127.0.0.1", StressLoadPlan.DirectoryDatabase),
            StressLoadPlan.DirectoryDatabase,
            new StressSecondGroupOptions(new Uri(StressSecondGroupPlan.Url), Connection(host, database), confirmed)));
    }

    [Fact]
    public async Task CallsCountForTheirGroupAndMovesOnlyWhereThereAreAny()
    {
        var calls = new ShardsCalls(1, shardGroups: 2, hasMoves: true);
        calls.BeginSteady(0);
        foreach (var (kind, group) in new[] { (ShardsCallKind.ItemMove, 1), (ShardsCallKind.ItemMove, 2), (ShardsCallKind.GroupMove, 2) })
        {
            await calls.Start(kind, Stopwatch.GetTimestamp(), _ => Task.FromResult<string?>(null), CancellationToken.None, group);
        }

        Assert.Equal(2, calls.Capture()[ShardsCallKind.ItemMove].Calls);
        Assert.Equal([ShardsCallKind.ItemMove], calls.CaptureGroup(1).Keys);
        Assert.Equal(1, calls.CaptureGroup(2)[ShardsCallKind.GroupMove].Calls);
        // The wait of a move is no call of its own.
        Assert.Equal(1, ShardsRunSummary.CountSteadyCalls(calls.CaptureGroup(2)));
        Assert.DoesNotContain(ShardsCallKind.GroupMove, new ShardsCalls(1).Capture().Keys);
    }

    [Fact]
    public void ACleanEndHasEveryCharacterItemAndCoinOnce()
    {
        var check = Check();

        Assert.True(check.Holds);
        Assert.Equal((0, 0, 0L, 0L), (check.UnfinishedMoves, check.MisplacedCharacters, check.ItemDifference, check.GoldDifference));
    }

    [Fact]
    public void ACharacterInNoGroupInBothOrInAnotherThanItsHomeIsMisplaced()
    {
        Assert.Equal(1, Check(first: Holdings([], [Held(Sword, "weapon.iron_sword", 1)], 10)).MisplacedCharacters);
        Assert.Equal(1, Check(second: Holdings([First, Second], [Held(Pelts, "material.wolf_pelt", 3)], 20)).MisplacedCharacters);
        Assert.Equal(1, Check(homes: new() { [First] = "group-2", [Second] = "group-2" }).MisplacedCharacters);
        Assert.Equal(1, Check(homes: new() { [First] = "group-1" }).MisplacedCharacters);
        Assert.Equal(1, Check(homes: new() { [First] = "group-1", [Second] = "group-2", [Guid.NewGuid()] = null }).MisplacedCharacters);
    }

    [Fact]
    public void ALostADoubledAndAChangedItemAllShow()
    {
        Assert.Equal(1, Check(first: Holdings([First], [], 10)).ItemDifference);
        // The copy counts once as a piece too many and once as an id in both databases.
        Assert.Equal(2, Check(second: Holdings([Second], [Held(Pelts, "material.wolf_pelt", 3), Held(Sword, "weapon.iron_sword", 1)], 20)).ItemDifference);
        Assert.Equal(1, Check(second: Holdings([Second], [Held(Pelts, "material.wolf_pelt", 2)], 20)).ItemDifference);
        Assert.Equal(1, Check(second: Holdings([Second], [Held(Pelts, "material.wolf_pelt", 3), Held(Guid.NewGuid(), "unknown", 1)], 20)).ItemDifference);
    }

    [Fact]
    public void GoldThatWasLostOrDoubledShows()
    {
        Assert.Equal(10, Check(first: Holdings([First], [Held(Sword, "weapon.iron_sword", 1)], 0)).GoldDifference);
        Assert.Equal(5, Check(first: Holdings([First], [Held(Sword, "weapon.iron_sword", 1)], 15)).GoldDifference);
    }

    [Fact]
    public void ACleanRunWithTwoGroupsPassesTheSharedRulesAndItsOwn()
    {
        var report = Report(Shards(Check()));

        var verdict = Boundary().Evaluate(report);

        Assert.True(verdict.Passed);
        Assert.True(report.PassedOwnChecks());
        Assert.Equal(
            ShardsQualityRules.KnownRules.Keys.Concat(ShardsGroupsQualityRules.KnownRules.Keys).Order(),
            verdict.Rules.Select(rule => rule.Rule).Order());
        // Both wait for the services to stop.
        Assert.Equal(
            [ShardsGroupsQualityRules.OpeningCheckFindings, "service_log_errors"],
            verdict.Rules.Where(rule => rule.Measured is null).Select(rule => rule.Rule).Order());
    }

    [Theory]
    [InlineData(ShardsGroupsQualityRules.UnfinishedMoves)]
    [InlineData(ShardsGroupsQualityRules.MisplacedCharacters)]
    [InlineData(ShardsGroupsQualityRules.ItemDifference)]
    [InlineData(ShardsGroupsQualityRules.GoldDifference)]
    public void ADifferenceOrACheckThatCouldNotRunFailsTheRun(string rule)
    {
        var differs = Report(Shards(Check() with
        {
            UnfinishedMoves = rule == ShardsGroupsQualityRules.UnfinishedMoves ? 1 : 0,
            MisplacedCharacters = rule == ShardsGroupsQualityRules.MisplacedCharacters ? 1 : 0,
            ItemDifference = rule == ShardsGroupsQualityRules.ItemDifference ? 1 : 0,
            GoldDifference = rule == ShardsGroupsQualityRules.GoldDifference ? 1 : 0
        }));
        var notChecked = Report(Shards(ShardsGroupsCheck.NotEvaluated("the database was gone")));

        Assert.Equal([rule], Failed(Boundary().Evaluate(differs)));
        Assert.False(differs.PassedOwnChecks());
        Assert.Contains(rule, Failed(Boundary().Evaluate(notChecked)));
        Assert.False(notChecked.PassedOwnChecks());
    }

    [Fact]
    public void AnUnknownGrantLeavesTheItemsUnjudged()
    {
        var check = ShardsGroupsCheck.Create((0, 1), Homes(), Groups(), null, 30);

        Assert.Null(check.ItemDifference);
        Assert.Equal([ShardsGroupsQualityRules.ItemDifference], Failed(Boundary().Evaluate(Report(Shards(check)))));
    }

    [Theory]
    [InlineData("info: 1\nThe audit found nothing.\n", 0)]
    [InlineData("moved_twice abc\nFindings: 3\n", 3)]
    [InlineData("Unhandled exception.\n", null)]
    [InlineData(null, null)]
    public void TheJudgeReadsTheOpeningCheck(string? log, int? findings)
    {
        if (log is not null)
        {
            File.WriteAllText(Path.Combine(folder.FullName, ShardsGroupsCheck.OpeningCheckLogFile), log);
        }

        var judged = StressRunJudge.AddLogs(Report(Shards(Check())), folder.FullName, []);

        Assert.Equal(findings, judged.Shards!.GroupsCheck!.OpeningCheckFindings);
        Assert.Equal(
            findings == 0 ? [] : [ShardsGroupsQualityRules.OpeningCheckFindings],
            Failed(Boundary().Evaluate(judged)));
    }

    [Fact]
    public void TheJudgeReadsTheLogsOfBothGroups()
    {
        File.WriteAllText(Path.Combine(folder.FullName, "game-service-group-2.log"), "2026-12-01T12:00:00.000Z fail: Some.Category[0]\n      It broke\n");
        File.WriteAllText(Path.Combine(folder.FullName, "postgres.log"), "ERROR:  deadlock detected\n");
        File.WriteAllText(Path.Combine(folder.FullName, "postgres-group-2.log"), "ERROR:  deadlock detected\n");

        var judged = StressRunJudge.AddLogs(Report(Shards(Check())), folder.FullName, []);

        Assert.Equal(1, judged.ServiceLogs!.UnallowedErrors);
        Assert.Equal(2, judged.PostgresLog!.DeadlockReports);
    }

    [Fact]
    public void TheMoveRuleSaysWhenThereWereTooFewMovesAndWhenThereWereNone()
    {
        var few = Shards(Check(), moves: 99);
        var none = Shards(Check()) with { PerPlayer = new ShardsPlayRates(3.45, 0.67, 0.007) };

        Assert.Contains("fewer than 100", Move(few).Note, StringComparison.Ordinal);
        Assert.DoesNotContain("fewer than", Move(Shards(Check())).Note, StringComparison.Ordinal);
        Assert.Contains("Not applicable", Move(none).Note, StringComparison.Ordinal);
        Assert.False(Move(Shards(Check(), moves: 100, p99: 2001)).Passed);

        // The smoke has too few moves for a p99, so a slow one does not fail it, and the note keeps the numbers.
        var smoke = Move(Shards(Check(), moves: 80, p99: 2001) with { IsSmoke = true });
        Assert.True(smoke.Passed);
        Assert.Contains("Not applicable", smoke.Note, StringComparison.Ordinal);
        Assert.Contains("80 moves", smoke.Note, StringComparison.Ordinal);

        static StressVerdictEntry Move(ShardsRunSummary shards) =>
            Boundary().Evaluate(Report(shards)).Rules.Single(rule => rule.Rule == ShardsGroupsQualityRules.GroupMove);
    }

    // What fails in the second database fails the run as in the first.
    [Fact]
    public void TheSharedRulesCoverTheDatabaseOfTheSecondGroup()
    {
        var shards = Shards(Check());
        var deadlocked = Second(Postgres() with { Deadlocks = 1 });
        var notAudited = Second(Postgres() with { ItemInvariants = null });

        Assert.Equal(["deadlocks"], Failed(Boundary().Evaluate(Report(deadlocked))));
        Assert.Equal(["item_invariant_violations"], Failed(Boundary().Evaluate(Report(notAudited))));
        Assert.False(Report(notAudited).PassedOwnChecks());

        ShardsRunSummary Second(StressPostgresSummary postgres) =>
            shards with { Groups = [shards.Groups![0], shards.Groups[1] with { Postgres = postgres }] };
    }

    [Fact]
    public void ABoundaryJudgesOnlyRunsWithItsNumberOfGroups()
    {
        var one = StressQualityBoundary.Load(Path.Combine(LoadDirectory, "shards-quality-boundary.json"));

        Assert.Throws<StressGeneratorOptionException>(() => one.Evaluate(Report(Shards(Check()))));
        Assert.Throws<StressGeneratorOptionException>(() => one.RequireMode(StressRunMode.GameService, 2));
        Assert.Throws<StressGeneratorOptionException>(() => Boundary().RequireMode(StressRunMode.GameService));
        // The shared limits come from the other file and stay there.
        Assert.Equal(one.Rules, Boundary().Rules.Take(one.Rules.Count));
    }

    [Fact]
    public void AReportWithTwoGroupsSurvivesTheJudge()
    {
        var shards = Shards(Check());
        var summary = StressRunSummary.Create(Report(shards), "groups-smoke", "commit", false, 0, StressMachine.Current());
        var parsed = StressRunSummary.Parse(JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        Assert.Equal(shards.GroupsCheck, parsed.Shards!.GroupsCheck);
        Assert.Equal(["group-1", "group-2"], parsed.Shards.Groups!.Select(group => group.GroupId));
        // 2 s over 100 calls, without the moves around them.
        Assert.Equal(20, parsed.KeyNumbers["gameServiceCpuSecondsPerThousandCalls.group-2"]!.Value, 6);
        Assert.Equal(10, parsed.Shards.Groups![1].PostgresCpuSecondsPerThousandCalls!.Value, 6);
        Assert.Equal(40, parsed.Shards.Groups[1].WalBytesPerCall!.Value, 6);
    }

    [Theory]
    [InlineData("usage_usec 2500000\nuser_usec 1\n", 2.5)]
    [InlineData("user_usec 1\n", null)]
    [InlineData(null, null)]
    public void TheProcessorTimeOfADatabaseIsItsContainers(string? statistics, double? seconds)
    {
        Assert.Equal(seconds, ShardsDatabase.ParseCpuSeconds(statistics));
    }

    public void Dispose() => folder.Delete(true);

    private static string ScenarioPath(string name) => Path.Combine(LoadDirectory, "scenarios", name + ".json");

    private static StressQualityBoundary Boundary() => StressQualityBoundary.Load(Path.Combine(LoadDirectory, "groups-quality-boundary.json"));

    private static string[] Failed(StressVerdict verdict) => [.. verdict.Rules.Where(rule => !rule.Passed).Select(rule => rule.Rule)];

    private static Dictionary<Guid, string?> Homes() => new() { [First] = "group-1", [Second] = "group-2" };

    private static ShardsHeldItem Held(Guid id, string definition, long quantity) => new(id, definition, quantity);

    private static ShardsGroupHoldings Holdings(Guid[] characters, ShardsHeldItem[] items, long gold) => new(characters, items, gold);

    private static Dictionary<string, ShardsGroupHoldings> Groups(ShardsGroupHoldings? first = null, ShardsGroupHoldings? second = null) => new()
    {
        ["group-1"] = first ?? Holdings([First], [Held(Sword, "weapon.iron_sword", 1)], 10),
        ["group-2"] = second ?? Holdings([Second], [Held(Pelts, "material.wolf_pelt", 3)], 20)
    };

    private static ShardsGroupsCheck Check(
        ShardsGroupHoldings? first = null,
        ShardsGroupHoldings? second = null,
        Dictionary<Guid, string?>? homes = null)
    {
        return ShardsGroupsCheck.Create(
            (0, 5),
            homes ?? Homes(),
            Groups(first, second),
            new Dictionary<string, long> { ["weapon.iron_sword"] = 1, ["material.wolf_pelt"] = 3 },
            30);
    }

    private static ShardsRunSummary Shards(ShardsGroupsCheck check, long moves = 100, double p99 = 9)
    {
        var calls = ShardsCallKind.All.Concat(ShardsCallKind.Moves).ToDictionary(
            kind => kind,
            kind => new ShardsCallSummary(100, kind == ShardsCallKind.GroupMove ? moves : 100, 0, 0, new Dictionary<string, long>(), Latency with { P99Ms = p99 }));
        var ofGroup = calls
            .Where(call => call.Key is ShardsCallKind.ItemMove or ShardsCallKind.GroupMove)
            .ToDictionary(call => call.Key, call => call.Value);
        return new ShardsRunSummary(2, 40, 8, new ShardsPlayRates(3.45, 0.67, 0.2) { GroupMovesPerMinute = 2 }, 80, 80, calls)
        {
            SendLateness = Latency,
            GroupsCheck = check,
            Groups =
            [
                new ShardsGroupSummary("group-1", 1, ofGroup, null, 2, new ShardsServerCost(30, 500, 4000, 1)),
                new ShardsGroupSummary("group-2", 1, ofGroup, null, 2, new ShardsServerCost(30, 500, 4000, 1)) { Postgres = Postgres() }
            ]
        };
    }

    private static StressPostgresSummary Postgres()
    {
        return new StressPostgresSummary(
            "db", 10, 1, 13, 1, 5, 3, 0, 10, 0, 1000, 10, 40, 1000, 0, 100, 100, 0, 0, 0, 0, 0, 0,
            new StressItemInvariantSummary(0, 0, 0, 0, new StressEconomyAuditSummary("clean", 0, 100, null, [])));
    }

    private static StressRunReport Report(ShardsRunSummary shards)
    {
        var (path, request) = StressLoadPlanRequest.Parse(["--scenario", SmokePath, "--run-folder", Path.GetTempPath()]);
        var plan = StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
        return StressRunReport.CreateShards(Start, Start.AddSeconds(60), Parse(plan, plan.GeneratorArguments), null, null, Postgres(), shards);
    }

    private static StressGeneratorOptions Parse(StressLoadPlan plan, IEnumerable<string> arguments)
    {
        return StressGeneratorOptions.Parse(
            arguments.ToArray(),
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name));
    }

    private static IEnumerable<string> Without(StressLoadPlan plan, string option)
    {
        var index = plan.GeneratorArguments.ToList().IndexOf(option);
        return plan.GeneratorArguments.Where((_, position) => position != index && position != index + 1);
    }

    private static string[] ShardIds(IReadOnlyDictionary<string, string> environment)
    {
        return
        [
            .. environment
                .Where(entry => entry.Key.StartsWith("Simulation__Topology__Shards__", StringComparison.Ordinal)
                    && entry.Key.EndsWith("__Id", StringComparison.Ordinal))
                .Select(entry => entry.Value)
                .Order(StringComparer.Ordinal)
        ];
    }

    private string Write(Action<JsonNode> change)
    {
        var scenario = JsonNode.Parse(File.ReadAllText(SmokePath))!;
        change(scenario);
        var path = Path.Combine(folder.FullName, "groups-changed.json");
        File.WriteAllText(path, scenario.ToJsonString());
        return path;
    }

    private StressLoadPlan Plan(string scenarioPath, params string[] overrides)
    {
        var (path, request) = StressLoadPlanRequest.Parse(["--scenario", scenarioPath, "--run-folder", folder.FullName, .. overrides]);
        return StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
    }

    private static string Argument(StressLoadPlan plan, string name)
    {
        return plan.GeneratorArguments.SkipWhile(argument => argument != name).Skip(1).First();
    }

    private static string Connection(string host, string database) => $"Host={host};Database={database};Username=user;Password=unused";
}
