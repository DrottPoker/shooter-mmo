using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The scenarios of tools/load/scenarios and the plan that tools/Test-Load.ps1 runs them with.
public sealed class StressLoadPlanTests
{
    private static string LoadDirectory => Path.Combine(RepositoryPaths.Root, "tools", "load");

    [Fact]
    public void SeedOverrideAppliesToBothTheGeneratorAndTheNetworkProxy()
    {
        var (path, request) = StressLoadPlanRequest.Parse([
            "--scenario", Path.Combine(LoadDirectory, "scenarios", "smoke.json"),
            "--run-folder", RunFolder(), "--network", "normal", "--seed", "817"
        ]);
        var plan = StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
        foreach (var arguments in new[] { plan.GeneratorArguments, plan.Proxy!.Arguments })
        {
            Assert.Single(arguments, value => value == "--seed");
            Assert.Equal("817", arguments.SkipWhile(value => value != "--seed").Skip(1).First());
        }
    }

    public static TheoryData<string> Scenarios()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.EnumerateFiles(Path.Combine(LoadDirectory, "scenarios"), "*.json").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(path));
        }

        return data;
    }

    [Fact]
    public void TheShippedScenariosAreThere()
    {
        var names = Scenarios().Select(row => row.Data).ToArray();

        Assert.Subset(
            new HashSet<string>(names),
            new HashSet<string>
            {
                "smoke",
                "worker-only-200",
                "worker-only-500",
                "chat-500",
                "mixed-100",
                "mixed-250",
                "session-cache-on",
                "session-cache-off",
                "playing-smoke",
                "playing-100",
                "playing-200",
                "playing-250",
                "playing-400",
                "playing-500",
                "playing-600",
                "playing-750",
                "playing-1000",
                "hotspot-100",
                "focus-8",
                "soak-10min",
                "soak-30min",
                "soak-500-30min",
                "login-burst",
                "logout-burst",
                "outage-60s"
            });
    }

    [Theory]
    [InlineData("login-burst-2000", "1")]
    [InlineData("login-burst", "1")]
    [InlineData("logout-burst", "60")]
    [InlineData("playing-2000", "60")]
    public void OnlyALoginBurstCountsTheLoginsOfItsSharedAddressPerSecond(string name, string seconds)
    {
        var environment = Plan(LoadShipped(name)).DirectoryServiceEnvironment;
        // The highest limit that DirectoryService accepts.
        Assert.Equal("1000", environment["RateLimiting__Authentication__PermitLimit"]);
        Assert.Equal(seconds, environment["RateLimiting__Authentication__WindowSeconds"]);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(250)]
    [InlineData(400)]
    [InlineData(500)]
    [InlineData(600)]
    [InlineData(750)]
    [InlineData(1000)]
    [InlineData(1500)]
    [InlineData(2000)]
    public void PlayingScaleKeepsTheWorkloadAndSizesTheGeneratorForItsPopulation(int bots)
    {
        var name = $"playing-{bots}";
        var scenario = LoadShipped(name);
        var reference = LoadShipped("playing-500");
        Assert.Equal(name, Plan(scenario).Scenario);
        Assert.Equal("1000", Plan(scenario).DirectoryServiceEnvironment["RateLimiting__Authentication__PermitLimit"]);
        Assert.Equal(name + ".json", Path.GetFileName(scenario.SourcePath));
        Assert.Equal(300, scenario.Generator["duration-seconds"]);
        Assert.Equal(bots, scenario.Generator["bots"]);
        Assert.Equal(bots switch { 2000 => 16, 1500 => 12, 1000 => 8, 750 => 6, _ => 4 }, scenario.Generator["poll-threads"]);
        Assert.Equal(
            reference.Generator.Where(pair => pair.Key is not ("bots" or "poll-threads")),
            scenario.Generator.Where(pair => pair.Key is not ("bots" or "poll-threads")));
        Assert.Equal(JsonSerializer.Serialize(reference.Playing), JsonSerializer.Serialize(scenario.Playing));
        Assert.Equal(JsonSerializer.Serialize(reference.WorldVariant), JsonSerializer.Serialize(scenario.WorldVariant));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void ScaledPollThreadsMustStayInsideTheGeneratorLimits(int threads)
    {
        var folder = Directory.CreateTempSubdirectory("scale-");
        try
        {
            File.Copy(Path.Combine(LoadDirectory, "scenarios", "playing-500.json"), Path.Combine(folder.FullName, "base.json"));
            var path = Path.Combine(folder.FullName, "large.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { scaleFrom = "base", bots = 1000, description = "test", pollThreads = threads }));
            var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Load(path));
            Assert.Contains("pollThreads", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("../playing-500", 600, "sibling scenario")]
    [InlineData("playing-500", 0, "positive bot count")]
    [InlineData(null, 600, "unknown property 'scaleFrom'")]
    public void ScalingRejectsPathsInvalidCountsAndChaining(string? template, int bots, string reason)
    {
        var path = Path.Combine(Path.GetTempPath(), $"scale-{Guid.NewGuid():N}.json");
        try
        {
            var source = template ?? Path.GetFileNameWithoutExtension(path);
            File.WriteAllText(path, JsonSerializer.Serialize(new { scaleFrom = source, bots, description = "test" }));
            var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Load(path));
            Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The outage scenario hands its outage to the generator and makes both services write the
    // UTC time of every log entry; a scenario without one changes neither.
    [Fact]
    public void TheOutageScenarioPlansItsOutage()
    {
        var plan = Plan(LoadShipped("outage-60s"));
        var options = StressGeneratorOptions.Parse(
            plan.GeneratorArguments.ToArray(),
            RepositoryPaths.Root,
            variable => plan.GeneratorEnvironment.GetValueOrDefault(variable));

        Assert.Equal((60, 60), (plan.Outage!.AtSeconds, plan.Outage.Seconds));
        Assert.Equal(Path.Combine(RunFolder(), StressOutageOptions.RequestFileName), plan.Outage.RequestPath);
        Assert.Equal(Path.Combine(RunFolder(), StressOutageOptions.WindowFileName), plan.Outage.WindowPath);
        Assert.Equal((TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)), (options.Outage!.At, options.Outage.Duration));
        Assert.Equal(plan.Outage.WindowPath, options.Outage.WindowPath);
        Assert.Equal(plan.Outage.RequestPath, options.Outage.RequestPath);
        foreach (var environment in new[] { plan.WorkerEnvironment, plan.GameServiceEnvironment, plan.DirectoryServiceEnvironment })
        {
            Assert.Equal("simple", environment[StressLoadPlan.LogFormatterSetting]);
            Assert.Equal(StressLoadPlan.LogTimestampFormat, environment[StressLoadPlan.LogTimestampFormatSetting]);
            Assert.Equal("true", environment[StressLoadPlan.LogTimestampUtcSetting]);
        }

        var without = Plan(LoadShipped("playing-100"));
        Assert.Null(without.Outage);
        Assert.DoesNotContain(StressLoadPlan.LogTimestampFormatSetting, without.WorkerEnvironment.Keys);
        Assert.DoesNotContain("--outage-at-seconds", without.GeneratorArguments);
    }

    [Theory]
    [InlineData("mixed-gameplay", "\"atSeconds\": 10, \"seconds\": 20", "needs full-stack mode and the playing workload")]
    [InlineData("playing", "\"atSeconds\": 10", "positive whole number 'seconds'")]
    [InlineData("playing", "\"atSeconds\": 10, \"seconds\": 20, \"x\": 1", "unknown property 'x'")]
    public void AnOutageSectionIsValidated(string workload, string outage, string expected)
    {
        var json = Scenario(
            "\"mode\": \"full-stack\",",
            "\"bots\": 5, \"duration-seconds\": 10",
            (workload == "playing" ? "\"playing\": { \"roles\": { \"walker\": 100 } }," : string.Empty)
                + "\"outage\": { " + outage + " },",
            workload);

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", json, "bad.json"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    // The outage stays below the worker's outage tolerance and leaves a minute of the steady
    // interval after it, which the plan checks as the generator will.
    [Theory]
    [InlineData(60, 101, "--outage-seconds")]
    [InlineData(200, 60, "leaves less than 60 s")]
    public void AnOutageMustStayShortAndEndInTime(int at, int seconds, string expected)
    {
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(LoadDirectory, "scenarios", "outage-60s.json")))!;
        scenario["outage"]!["atSeconds"] = at;
        scenario["outage"]!["seconds"] = seconds;
        var path = Path.Combine(Path.GetTempPath(), $"outage-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, scenario.ToJsonString());
        try
        {
            var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(StressLoadScenario.Load(path)));

            Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The burst scenarios hand their burst to the generator, which a plan validates.
    [Theory]
    [InlineData("login-burst", StressBurstKind.Login)]
    [InlineData("logout-burst", StressBurstKind.Logout)]
    public void TheBurstScenariosPlanTheirBurst(string name, StressBurstKind kind)
    {
        var scenario = StressLoadScenario.Load(Path.Combine(LoadDirectory, "scenarios", name + ".json"));
        var plan = StressLoadPlan.Create(
            scenario,
            new StressLoadPlanRequest(Path.Combine(Path.GetTempPath(), "burst-plan"), Path.Combine(LoadDirectory, "quality-boundary.json")),
            RepositoryPaths.Root);
        var options = StressGeneratorOptions.Parse(
            plan.GeneratorArguments.ToArray(),
            RepositoryPaths.Root,
            variable => plan.GeneratorEnvironment.GetValueOrDefault(variable));

        Assert.Equal(kind, options.Burst?.Kind);
        Assert.Equal(kind == StressBurstKind.Login ? 400 : 500, options.Burst?.Accounts);
        Assert.True(options.Burst!.At + options.Burst.Deadline <= options.SteadyDuration);
    }

    // Every kit a playing scenario hands out is one the GameService kit fixture grants, and the
    // node fields hold at least one node for every gatherer, or for every two in the largest tiers.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EveryPlayingScenarioHandsOutGrantedKitsAndEnoughNodes(string name)
    {
        var scenario = StressLoadScenario.Load(Path.Combine(LoadDirectory, "scenarios", name + ".json"));
        if (scenario.Playing is not { } playing)
        {
            return;
        }

        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            RepositoryPaths.Root,
            "src",
            "Server",
            "GameService",
            "Config",
            "appsettings.Development.json")));
        var kits = settings.RootElement
            .GetProperty("StackStressFixtures")
            .GetProperty("Kits")
            .EnumerateObject()
            .Select(kit => kit.Name)
            .ToHashSet(StringComparer.Ordinal);
        var assignments = PlayingRoster.Assign(playing, scenario.Generator["bots"], 1, scenario.Generator.GetValueOrDefault("seed", 1337));

        Assert.All(
            assignments.Where(assignment => assignment.Kit is not null),
            assignment => Assert.Contains(assignment.Kit!, kits));
        var gatherers = assignments.Count(assignment => assignment.Role == PlayingRole.Gatherer);
        var nodes = scenario.WorldVariant?.Groups.Sum(group => group.Rows * group.Columns) ?? 0;
        // They keep the World of the smaller tiers, so only the population differs.
        var share = scenario.Generator["bots"] > 1000 ? 2 : 1;
        Assert.True(nodes * share >= gatherers, $"{nodes} nodes for {gatherers} gatherers");
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EveryShippedScenarioLoadsAndPlans(string name)
    {
        var scenario = StressLoadScenario.Load(Path.Combine(LoadDirectory, "scenarios", name + ".json"));

        var plan = Plan(scenario);

        Assert.Equal(name, plan.Scenario);
        Assert.Contains("--quality-boundary", plan.GeneratorArguments);
        if (!plan.NeedsWorker)
        {
            return;
        }

        Assert.Equal(plan.WorkerPerformancePath, plan.WorkerEnvironment["SimulationWorker__PerformanceReportPath"]);
        // Every shipped scenario can be judged: its steady interval holds the worker intervals
        // that the tick rules need.
        var steadySeconds = scenario.Generator["duration-seconds"];
        var metricsSeconds = int.Parse(
            plan.WorkerEnvironment[StressLoadPlan.MetricsIntervalSetting],
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(StressLoadPlan.MetricsIntervalSeconds(steadySeconds), metricsSeconds);
        Assert.True(steadySeconds >= metricsSeconds * (StressLoadPlan.MinimumSteadyWorkerIntervals + 1));
        Assert.Equal(scenario.ShardId, plan.WorkerEnvironment["SIMULATION_SHARD_ID"]);
        Assert.Equal(scenario.WorldId, plan.WorkerEnvironment["SIMULATION_WORLD_ID"]);
    }

    [Fact]
    public void AFullStackGameplayPlanSetsTheDocumentedServiceSettings()
    {
        var plan = Plan(LoadShipped("smoke"));

        Assert.True(plan.NeedsContainers);
        Assert.True(plan.NeedsGameService);
        Assert.Equal([5500, 5520], plan.TcpPorts);
        Assert.Equal([56432, 56379], plan.ContainerTcpPorts);
        Assert.Equal([27025], plan.UdpPorts);
        Assert.Equal("http://127.0.0.1:5520", plan.GameServiceEnvironment["ASPNETCORE_URLS"]);
        Assert.Equal("Development", plan.GameServiceEnvironment["DOTNET_ENVIRONMENT"]);
        Assert.Equal("true", plan.GameServiceEnvironment["StackStressFixtures__Enabled"]);
        Assert.Equal("false", plan.GameServiceEnvironment["DevelopmentSimulationBots__Enabled"]);
        Assert.Equal("true", plan.GameServiceEnvironment["Database__RunMigrationsOnStartup"]);
        Assert.Equal(
            plan.GameServiceEnvironment["SIMULATION_WORKER_SERVICE_SECRET"],
            plan.WorkerEnvironment["SIMULATION_WORKER_SERVICE_SECRET"]);
        Assert.False(plan.GameServiceEnvironment.ContainsKey("ConnectionStrings__Redis"));
        Assert.False(plan.WorkerEnvironment.ContainsKey("ConnectionStrings__Redis"));
        Assert.Equal("27025", plan.WorkerEnvironment["SIMULATION_WORKER_UDP_PORT"]);
        Assert.Equal("1", plan.WorkerEnvironment["SimulationWorker__ItemInteraction__DurableCorpseRefreshSeconds"]);
        Assert.Equal(
            plan.GameServiceEnvironment["STACK_STRESS_FIXTURE_SECRET"],
            plan.GeneratorEnvironment["STACK_STRESS_FIXTURE_SECRET"]);
        Assert.Contains("Database=shooter_mmo_stack_stress_test", plan.GeneratorEnvironment["STACK_STRESS_POSTGRES"], StringComparison.Ordinal);
        Assert.False(plan.WorkerEnvironment.ContainsKey("SimulationWorker__LingeringBodySeconds"));
    }

    // Players log in at DirectoryService, which has a database of its own and the raised limits of
    // the one address that every bot comes from, and it sends them to GameService.
    [Fact]
    public void AFullStackPlanStartsDirectoryServiceWithADatabaseOfItsOwn()
    {
        var plan = Plan(LoadShipped("smoke"));
        var directory = plan.DirectoryServiceEnvironment;

        Assert.Equal("http://127.0.0.1:5500", plan.DirectoryServiceUrl);
        Assert.Equal("http://127.0.0.1:5500", directory["ASPNETCORE_URLS"]);
        Assert.Equal("Development", directory["DOTNET_ENVIRONMENT"]);
        Assert.Equal("1000", directory["RateLimiting__Authentication__PermitLimit"]);
        Assert.Equal("100000", directory["RateLimiting__Public__PermitLimit"]);
        Assert.Equal("127.0.0.1:56379", directory["ConnectionStrings__Redis"]);
        Assert.Contains($"Database={StressLoadPlan.DirectoryDatabase}", directory["ConnectionStrings__Directory"], StringComparison.Ordinal);
        Assert.Equal("http://127.0.0.1:5520", directory["ShardGroups__group-1__PublicAddress"]);
        Assert.Equal("http://127.0.0.1:5520", directory["ShardGroups__group-1__ServiceAddresses"]);
        Assert.Equal("http://127.0.0.1:5500", plan.GameServiceEnvironment["Directory__ServiceAddresses"]);
        Assert.Equal(plan.GameServiceEnvironment["Directory__Secret"], directory["ServiceAuthentication__ShardGroups__group-1"]);
        Assert.Contains(
            $"Database={StressLoadPlan.DirectoryDatabase}",
            plan.GeneratorEnvironment["STACK_STRESS_DIRECTORY_POSTGRES"],
            StringComparison.Ordinal);
        Assert.Equal("http://127.0.0.1:5500", ArgumentOf(plan, "--directory-service-url"));
        Assert.Equal(StressLoadPlan.DirectoryDatabase, ArgumentOf(plan, "--confirm-disposable-directory-database"));
    }

    // The lookup of a logged-in session goes through Redis in DirectoryService only.
    [Fact]
    public void TheSessionCacheScenarioTurnsRedisOffInDirectoryService()
    {
        var settings = LoadShipped("session-cache-off").DirectoryServiceSettings;

        Assert.NotEmpty(settings);
        Assert.All(settings, setting => Assert.Equal(
            setting.Value,
            Plan(LoadShipped("session-cache-off")).DirectoryServiceEnvironment[setting.Key]));
    }

    [Fact]
    public void AWorkerOnlyPlanStartsNoDirectoryService()
    {
        var plan = Plan(LoadShipped("worker-only-200"));

        Assert.Null(plan.DirectoryServiceUrl);
        Assert.Empty(plan.DirectoryServiceEnvironment);
        Assert.DoesNotContain("--directory-service-url", plan.GeneratorArguments);
    }

    // The disposable stack has published passwords and the shared worker secret, which GameService
    // accepts only in the Development environment, so a lifecycle run uses it too, and every bot's
    // Shard list from the one address stays inside the public limit.
    [Fact]
    public void AFullStackLifecyclePlanRunsGameServiceInTheDevelopmentEnvironment()
    {
        var plan = Plan(LoadShipped("session-cache-on"));

        Assert.True(plan.NeedsGameService);
        Assert.Equal("Development", plan.GameServiceEnvironment["DOTNET_ENVIRONMENT"]);
        Assert.False(plan.GameServiceEnvironment.ContainsKey("StackStressFixtures__Enabled"));
        Assert.Equal("100000", plan.DirectoryServiceEnvironment["RateLimiting__Public__PermitLimit"]);
        Assert.Equal("60", plan.DirectoryServiceEnvironment["RateLimiting__Public__WindowSeconds"]);
    }

    // The worker refuses the load stack's shared and published secrets outside the Development
    // environment, so the worker of every shipped scenario starts there, in both modes, with the
    // two options of its Development settings off unless the run teleports its bots.
    [Fact]
    public void TheWorkerOfEveryShippedScenarioRunsInTheDevelopmentEnvironmentWithItsOptionsOff()
    {
        var scenarios = Directory.GetFiles(Path.Combine(LoadDirectory, "scenarios"), "*.json").Select(Path.GetFileNameWithoutExtension).ToArray();

        Assert.Contains("smoke", scenarios);
        Assert.Contains("worker-only-200", scenarios);
        Assert.All(scenarios, name =>
        {
            var scenario = LoadShipped(name!);
            var plan = Plan(scenario);
            if (!plan.NeedsWorker)
            {
                return;
            }

            Assert.Equal("Development", plan.WorkerEnvironment["DOTNET_ENVIRONMENT"]);
            Assert.Equal("false", plan.WorkerEnvironment["DevelopmentItemInteractions__GlobalBankAndRecoveryAccess"]);
            Assert.Equal(
                scenario.Playing?.TeleportToGrounds == true ? "true" : "false",
                plan.WorkerEnvironment["DevelopmentAdmin__Enabled"]);
        });
    }

    // The retention rules judge against GameService's own retention settings: the checked-in
    // ones, or the short windows that the soak scenarios give it.
    [Fact]
    public void AFullStackPlanPassesGameServicesRetentionSettingsToTheGenerator()
    {
        var smoke = Plan(LoadShipped("smoke"));
        var soak = Plan(LoadShipped("soak-10min"));

        Assert.Equal("1209600", ArgumentOf(smoke, "--retention-item-history-seconds"));
        Assert.Equal("60", ArgumentOf(smoke, "--retention-interval-seconds"));
        Assert.Equal("00:04:00", soak.GameServiceEnvironment["Retention__ItemHistory"]);
        Assert.Equal("00:03:00", soak.GameServiceEnvironment["Retention__ItemResult"]);
        Assert.Equal("00:04:00", soak.GameServiceEnvironment["Retention__SessionHistory"]);
        Assert.Equal("00:04:00", soak.DirectoryServiceEnvironment["Retention__SessionHistory"]);
        Assert.Equal("240", ArgumentOf(soak, "--retention-item-history-seconds"));
        Assert.Equal("15", ArgumentOf(soak, "--retention-interval-seconds"));
        Assert.DoesNotContain("--retention-item-history-seconds", Plan(LoadShipped("worker-only-200")).GeneratorArguments);
    }

    // The teleport to the home grounds needs the worker's development admin tools, which only
    // its Development environment allows; the other Development option of the worker stays off.
    [Fact]
    public void APlayingPlanEnablesTheAdminTeleportAndPointsWorkerAndBotsAtTheWorldVariant()
    {
        var scenario = LoadShipped("playing-smoke");

        var plan = Plan(scenario);

        Assert.Equal("playing", plan.Workload);
        Assert.Equal("Development", plan.WorkerEnvironment["DOTNET_ENVIRONMENT"]);
        Assert.Equal("true", plan.WorkerEnvironment["DevelopmentAdmin__Enabled"]);
        Assert.Equal("false", plan.WorkerEnvironment["DevelopmentItemInteractions__GlobalBankAndRecoveryAccess"]);
        Assert.Equal(Path.Combine(RunFolder(), StressLoadPlan.WorldVariantFolderName), plan.WorldVariantPath);
        var workerWorlds = StressWorldVariant.WorkerWorldsPath(plan.WorldVariantPath!);
        Assert.Equal(workerWorlds, plan.WorkerEnvironment["SimulationWorker__WorldDataPath"]);
        var arguments = plan.GeneratorArguments.ToList();
        Assert.Equal(workerWorlds, arguments[arguments.IndexOf("--world-data-path") + 1]);
        Assert.Equal(scenario.SourcePath, arguments[arguments.IndexOf("--scenario-file") + 1]);
        Assert.Equal("true", plan.GameServiceEnvironment["StackStressFixtures__Enabled"]);
    }

    [Theory]
    [InlineData("\"roles\": { \"fighter\": 50, \"walker\": 40 }", "add up to 100")]
    [InlineData("\"roles\": { \"walker\": 100 }, \"color\": 1", "unknown property 'color'")]
    [InlineData("\"roles\": { \"fighter\": 100 }", "at least one ground of kind 'hunting'")]
    [InlineData("\"roles\": { \"gatherer\": 100 }, \"grounds\": [ { \"name\": \"t\", \"kind\": \"town\", \"minimumX\": 0, \"minimumZ\": 0, \"maximumX\": 4, \"maximumZ\": 4 } ]", "at least one ground of kind 'nodes'")]
    [InlineData("\"roles\": { \"fighter\": 100 }, \"grounds\": [ { \"name\": \"h\", \"kind\": \"hunting\", \"minimumX\": 0, \"minimumZ\": 0, \"maximumX\": 4, \"maximumZ\": 4 } ]", "need a ground of kind 'town'")]
    [InlineData("\"roles\": { \"walker\": 100 }, \"grounds\": [ { \"name\": \"n\", \"kind\": \"nodes\", \"minimumX\": 0, \"minimumZ\": 0, \"maximumX\": 4, \"maximumZ\": 4 } ]", "needs the 'kit'")]
    [InlineData("\"roles\": { \"walker\": 100 }, \"grounds\": [ { \"name\": \"w\", \"kind\": \"walking\", \"kit\": \"sword\", \"minimumX\": 0, \"minimumZ\": 0, \"maximumX\": 4, \"maximumZ\": 4 } ]", "only a ground of kind 'nodes' names a kit")]
    public void APlayingSectionIsValidatedStrictly(string playing, string expected)
    {
        var json = Scenario(
            "\"mode\": \"full-stack\",",
            "\"bots\": 5, \"duration-seconds\": 10",
            "\"playing\": { " + playing + " },",
            "playing");

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", json, "bad.json"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyThePlayingWorkloadTakesAPlayingSectionAndItNeedsOne()
    {
        var walkers = "\"playing\": { \"roles\": { \"walker\": 100 } },";
        var withoutSection = Scenario("\"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 10", workload: "playing");
        var onOtherWorkload = Scenario("\"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 10", walkers);

        Assert.Contains(
            "needs a 'playing' section",
            Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", withoutSection, "bad.json")).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "only the playing workload",
            Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", onOtherWorkload, "bad.json")).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AWorkerOnlyPlanSharesOneEphemeralSecretAndStartsNoGameService()
    {
        var plan = Plan(LoadShipped("worker-only-500"));

        Assert.False(plan.NeedsContainers);
        Assert.False(plan.NeedsGameService);
        Assert.Empty(plan.GameServiceEnvironment);
        Assert.Equal([5099], plan.TcpPorts);
        Assert.Equal([27016], plan.UdpPorts);
        Assert.Equal("500", plan.WorkerEnvironment["SIMULATION_WORKER_MAX_CONNECTIONS"]);
        var secret = plan.WorkerEnvironment["SIMULATION_WORKER_SERVICE_SECRET"];
        Assert.True(secret.Length >= 32);
        var arguments = plan.GeneratorArguments.ToList();
        Assert.Equal(secret, arguments[arguments.IndexOf("--worker-secret") + 1]);
        Assert.Contains("--worker-secret", plan.Sensitive);
    }

    [Fact]
    public void OverridesReplaceTheBotsAndDurationAndKeepTheRampWithinTheBots()
    {
        var plan = StressLoadPlan.Create(
            LoadShipped("mixed-100"),
            new StressLoadPlanRequest(RunFolder(), BoundaryPath, Bots: 10, DurationSeconds: 30),
            RepositoryPaths.Root);

        var arguments = plan.GeneratorArguments.ToList();
        Assert.Equal("10", arguments[arguments.IndexOf("--bots") + 1]);
        Assert.Equal("30", arguments[arguments.IndexOf("--duration-seconds") + 1]);
        Assert.Equal("10", arguments[arguments.IndexOf("--ramp-step") + 1]);
    }

    [Theory]
    [InlineData("\"color\": \"red\",", "unknown property 'color'")]
    [InlineData("\"mode\": \"remote\",", "neither worker-only nor full-stack")]
    public void AScenarioWithAnUnknownPropertyOrModeIsRejected(string insert, string expected)
    {
        var json = Scenario(insert + "\n  \"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 10");
        if (insert.StartsWith("\"mode\"", StringComparison.Ordinal))
        {
            json = Scenario(insert, "\"bots\": 5, \"duration-seconds\": 10");
        }

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", json, "bad.json"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"bots\": 5, \"duration-seconds\": 10, \"output\": 3", "'output' is unknown or set by the plan")]
    [InlineData("\"bots\": 5, \"duration-seconds\": 10, \"botz\": 3", "'botz' is unknown")]
    [InlineData("\"bots\": \"5\", \"duration-seconds\": 10", "must be an integer")]
    [InlineData("\"duration-seconds\": 10", "'bots' is required")]
    public void AScenarioWithABadGeneratorOptionIsRejected(string generator, string expected)
    {
        var json = Scenario("\"mode\": \"full-stack\",", generator);

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", json, "bad.json"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AScenarioCannotReplaceASettingThatThePlanOwns()
    {
        var json = Scenario(
            "\"mode\": \"full-stack\",",
            "\"bots\": 5, \"duration-seconds\": 10",
            "\"workerSettings\": { \"SIMULATION_WORKER_UDP_PORT\": \"1\" },");
        var scenario = StressLoadScenario.Parse("bad", json, "bad.json");

        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(scenario));

        Assert.Contains("SIMULATION_WORKER_UDP_PORT", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOutOfRangeGeneratorValueFailsThePlanAsTheGeneratorWould()
    {
        var scenario = StressLoadScenario.Parse(
            "bad",
            Scenario("\"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 10, \"http-concurrency\": 9999"),
            "bad.json");

        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(scenario));

        Assert.Contains("--http-concurrency", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("gameServiceSettings")]
    [InlineData("directoryServiceSettings")]
    public void WorkerOnlyScenariosTakeNoServiceSettingsAndNoGameplayWorkload(string section)
    {
        var withSettings = Scenario(
            "\"mode\": \"worker-only\",",
            "\"bots\": 5, \"duration-seconds\": 10",
            $"\"{section}\": {{ \"X\": \"1\" }},",
            "lifecycle");
        var withGameplay = Scenario("\"mode\": \"worker-only\",", "\"bots\": 5, \"duration-seconds\": 10", workload: "inventory");

        Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", withSettings, "bad.json"));
        Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", withGameplay, "bad.json"));
    }

    // Under a network profile the worker advertises the proxy's port, so every bot joins through
    // the proxy, which forwards to the worker's own port with the run's seed.
    [Fact]
    public void AFullStackPlanUnderAProfilePutsTheProxyOnTheAdvertisedPort()
    {
        var plan = Plan(LoadShipped("smoke"), network: "normal");

        Assert.Equal("normal", plan.Network);
        Assert.Equal(Path.Combine(LoadDirectory, "network-profiles", "normal.json"), plan.NetworkProfilePath);
        Assert.Equal([27025, 27035], plan.UdpPorts);
        Assert.Equal(27025, plan.WorkerUdpPort);
        Assert.Equal("27025", plan.WorkerEnvironment["SIMULATION_WORKER_UDP_PORT"]);
        Assert.Equal("27035", plan.WorkerEnvironment["SIMULATION_WORKER_ADVERTISED_UDP_PORT"]);
        var proxy = plan.Proxy!;
        Assert.Equal(27035, proxy.UdpPort);
        Assert.Equal(27025, proxy.ForwardUdpPort);
        Assert.Equal(Path.Combine(RunFolder(), StressNetworkProfiles.CountsFileName), proxy.CountsPath);
        var proxyArguments = proxy.Arguments.ToList();
        Assert.Equal(plan.NetworkProfilePath, proxyArguments[proxyArguments.IndexOf("--profile") + 1]);
        Assert.Equal("127.0.0.1:27035", proxyArguments[proxyArguments.IndexOf("--listen") + 1]);
        Assert.Equal("127.0.0.1:27025", proxyArguments[proxyArguments.IndexOf("--forward") + 1]);
        Assert.Equal("1337", proxyArguments[proxyArguments.IndexOf("--seed") + 1]);
        Assert.Equal(proxy.CountsPath, proxyArguments[proxyArguments.IndexOf("--counts") + 1]);
        var arguments = plan.GeneratorArguments.ToList();
        Assert.Equal(plan.NetworkProfilePath, arguments[arguments.IndexOf("--network-profile") + 1]);
    }

    [Fact]
    public void AWorkerOnlyPlanUnderAProfileSendsTheBotsToTheProxy()
    {
        var plan = Plan(LoadShipped("worker-only-200"), network: "terrible");

        Assert.Equal([27016, 27026], plan.UdpPorts);
        Assert.Equal("27016", plan.WorkerEnvironment["SIMULATION_WORKER_UDP_PORT"]);
        Assert.Equal("27026", plan.WorkerEnvironment["SIMULATION_WORKER_ADVERTISED_UDP_PORT"]);
        var arguments = plan.GeneratorArguments.ToList();
        Assert.Equal("27026", arguments[arguments.IndexOf("--worker-udp-port") + 1]);
        Assert.Equal("127.0.0.1:27016", plan.Proxy!.Arguments[plan.Proxy.Arguments.ToList().IndexOf("--forward") + 1]);
    }

    // A scenario may name a profile, -Network overrides it, and none means no proxy at all.
    [Fact]
    public void AScenarioNamesAProfileAndTheRequestOverridesIt()
    {
        var scenario = StressLoadScenario.Parse(
            "networked",
            Scenario("\"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 40", "\"network\": \"poor\","),
            "networked.json");

        Assert.Equal("poor", scenario.Network);
        Assert.Equal("poor", Plan(scenario).Network);
        Assert.Equal("good", Plan(scenario, network: "good").Network);
        var direct = Plan(scenario, network: "none");
        Assert.Equal("none", direct.Network);
        Assert.Null(direct.Proxy);
        Assert.Null(direct.NetworkProfilePath);
        Assert.Equal([27025], direct.UdpPorts);
        Assert.DoesNotContain("--network-profile", direct.GeneratorArguments);
        Assert.Equal("27025", direct.WorkerEnvironment["SIMULATION_WORKER_ADVERTISED_UDP_PORT"]);
        Assert.Equal("none", Plan(LoadShipped("smoke")).Network);
    }

    [Theory]
    [InlineData("\"network\": \"Bad Name\",", "'network' must name a profile")]
    [InlineData("\"network\": 3,", "'network' must name a profile")]
    public void AScenarioWithABadNetworkNameIsRejected(string network, string expected)
    {
        var json = Scenario("\"mode\": \"full-stack\",", "\"bots\": 5, \"duration-seconds\": 40", network);

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Parse("bad", json, "bad.json"));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APlanUnderAnUnknownProfileFails()
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(LoadShipped("smoke"), network: "dial-up"));

        Assert.Contains("'dial-up' does not exist", exception.Message, StringComparison.Ordinal);
        Assert.Contains("normal", exception.Message, StringComparison.Ordinal);
    }

    // The measurement of the step: playing-100 runs under every profile, and the generator reads
    // the profile it is given.
    [Theory]
    [InlineData("good")]
    [InlineData("normal")]
    [InlineData("poor")]
    [InlineData("terrible")]
    public void PlayingOneHundredPlansUnderEveryProfile(string network)
    {
        var plan = Plan(LoadShipped("playing-100"), network: network);

        var options = StressGeneratorOptions.Parse(
            plan.GeneratorArguments.ToArray(),
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name));
        Assert.Equal(network, options.Network!.Name);
        Assert.Equal(plan.NetworkProfilePath, options.NetworkProfilePath);
    }

    private static string BoundaryPath => Path.Combine(LoadDirectory, "quality-boundary.json");

    private static string ArgumentOf(StressLoadPlan plan, string option)
    {
        var index = plan.GeneratorArguments.ToList().IndexOf(option);
        Assert.True(index >= 0, $"The plan passes no {option}.");
        return plan.GeneratorArguments[index + 1];
    }

    private static string RunFolder() => Path.Combine(Path.GetTempPath(), "load-plan-test");

    private static StressLoadScenario LoadShipped(string name)
    {
        return StressLoadScenario.Load(Path.Combine(LoadDirectory, "scenarios", name + ".json"));
    }

    private static StressLoadPlan Plan(StressLoadScenario scenario, string? network = null)
    {
        return StressLoadPlan.Create(
            scenario,
            new StressLoadPlanRequest(RunFolder(), BoundaryPath, SourceCommit: "abc", SourceTreeDirty: false, Network: network),
            RepositoryPaths.Root);
    }

    private static string Scenario(string modeLine, string generator, string extra = "", string workload = "mixed-gameplay")
    {
        return $$"""
            {
              "description": "test",
              {{modeLine}}
              "workload": "{{workload}}",
              "shardId": "local-shard-2",
              "worldId": "development-world-1",
              {{extra}}
              "generator": { {{generator}} }
            }
            """;
    }
}
