using Microsoft.Extensions.Configuration;
using Mmorpg.Server.Common.Abilities;
using Mmorpg.Server.Common.Items;
using Mmorpg.Server.Common.Quests;
using Mmorpg.Server.Common.Worlds;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.Tools.WorldActorCompiler;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class SimulationWorkerConfigurationValidationTests
{
    [Fact]
    public void SimulationWorkerRejectsInvalidPortsAndMissingSecret()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:UdpPort"] = "70000";
        settings["SimulationWorker:AdvertisedHost"] = "http://world.example.test/path";
        settings["SimulationWorker:AdvertisedUdpPort"] = "70001";
        settings.Remove("SimulationWorker:GameServiceSecret");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains("UdpPort must be between 1 and 65535", exception.Message);
        Assert.Contains("AdvertisedUdpPort must be between 1 and 65535", exception.Message);
        Assert.Contains("AdvertisedHost must be a host name or IP address", exception.Message);
        Assert.Contains("GameServiceSecret is required", exception.Message);
    }

    [Fact]
    public void SimulationWorkerAcceptsCompleteConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(WorkerSettings())
            .Build();

        var config = SimulationWorkerConfig.FromConfiguration(configuration);

        Assert.Equal("local-simulation-worker-1", config.SimulationWorkerId);
        Assert.Equal("local-fleet", config.FleetId);
        Assert.Equal("local-node-1", config.NodeId);
        Assert.Equal("local-shard-1", config.ShardId);
        Assert.Equal("development-world-1", config.WorldId);
        Assert.Equal(
            WorldManifestFileStore.ResolveActorSpawnsPath(
                WorldDataRootPath(),
                "development-world-1"),
            config.ActorSpawnsPath);
        Assert.Equal("127.0.0.1", config.AdvertisedHost);
        Assert.Equal(27015, config.AdvertisedUdpPort);
        Assert.Equal(100, config.MaxConnections);
        Assert.Equal(TimeSpan.FromSeconds(10), config.RegistryHeartbeatInterval);
        Assert.Equal(TimeSpan.FromSeconds(60), config.SessionComparisonInterval);
        Assert.Equal(8, config.SessionReleaseMaxConcurrency);
        Assert.Equal(128f, config.InterestManagement.EnterRadius);
        Assert.Equal(3, config.InterestManagement.RefreshIntervalSnapshots);
        Assert.Equal(
            9_500,
            config.SnapshotReplication.OverloadTargetUtilizationBasisPoints);
        Assert.Equal((50f, 58f), (config.InterestManagement.NearRadius, config.InterestManagement.NearExitRadius));
        Assert.Equal((70f, 78f), (config.InterestManagement.DetailRadius, config.InterestManagement.DetailExitRadius));
        Assert.Equal(
            (32_768, 3, 3, 15),
            (config.SnapshotReplication.PlayerBytesPerSecond,
                config.SnapshotReplication.FarIntervalSnapshots,
                config.SnapshotReplication.StopRepeats,
                config.SnapshotReplication.RefreshIntervalSnapshots));
        Assert.Equal(2, config.CollisionStreaming.LoadRadiusChunks);
        Assert.Equal(38 * 1024 * 1024, config.UdpQuotas.AggregateSnapshotBytesPerSecond);
        Assert.Equal(4 * 1024 * 1024, config.UdpQuotas.AggregateSnapshotByteBurst);
        Assert.Equal(30, config.MovementSimulation.TickRateHz);
        Assert.Equal(15, config.SnapshotRateHz);
        Assert.Equal(0.35f, config.MovementSimulation.CharacterCollision.Radius);
        Assert.Equal(3f, config.ItemInteraction.CorpseInteractionRadius);
        Assert.Equal(32f, config.ItemInteraction.CorpseDiscoveryRadius);
        Assert.Equal(TimeSpan.FromSeconds(30), config.ItemInteraction.DurableCorpseRefreshInterval);
    }

    [Fact]
    public void SimulationWorkerReadsTheItemCatalogCopiedToItsOutputUnlessConfigured()
    {
        var defaults = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(WorkerSettings())
            .Build());
        var settings = WorkerSettings();
        settings["SimulationWorker:ItemCatalogPath"] = RepositoryPaths.ItemCatalogFixtureRuntimePath;
        var configured = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build());

        Assert.Equal(
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                SimulationWorkerConfig.DefaultItemCatalogPath)),
            defaults.ItemCatalogPath);
        Assert.Equal(
            ItemCatalogTestData.Compile().Revision,
            ItemCatalogFileLoader.Load(defaults.ItemCatalogPath).Revision);
        Assert.Equal(
            Path.GetFullPath(RepositoryPaths.ItemCatalogFixtureRuntimePath),
            configured.ItemCatalogPath);
    }

    // The actor catalog lies outside the World directories, which hold only Worlds.
    [Fact]
    public void SimulationWorkerReadsTheActorCatalogCopiedToItsOutputUnlessConfigured()
    {
        var defaults = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(WorkerSettings())
            .Build());
        var configuredPath = Path.Combine(Path.GetTempPath(), "actors", "core.actor-catalog.json");
        var settings = WorkerSettings();
        settings["SimulationWorker:ActorCatalogPath"] = configuredPath;
        var configured = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build());

        Assert.Equal(
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                SimulationWorkerConfig.DefaultActorCatalogPath)),
            defaults.ActorCatalogPath);
        Assert.Equal(
            WorldActorTestData.CompileCatalog().Revision,
            WorldActorJson.DeserializeCatalogRuntime(File.ReadAllText(defaults.ActorCatalogPath)).Revision);
        Assert.Equal(Path.GetFullPath(configuredPath), configured.ActorCatalogPath);
    }

    [Fact]
    public void SimulationWorkerReadsTheQuestCatalogCopiedToItsOutputUnlessConfigured()
    {
        var defaults = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(WorkerSettings())
            .Build());
        var settings = WorkerSettings();
        settings["SimulationWorker:QuestCatalogPath"] = RepositoryPaths.QuestCatalogFixtureRuntimePath;
        var configured = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build());

        Assert.Equal(
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                SimulationWorkerConfig.DefaultQuestCatalogPath)),
            defaults.QuestCatalogPath);
        Assert.Equal(
            QuestCatalogTestData.Compile().Revision,
            QuestCatalogFileLoader.Load(defaults.QuestCatalogPath).Revision);
        Assert.Equal(
            Path.GetFullPath(RepositoryPaths.QuestCatalogFixtureRuntimePath),
            configured.QuestCatalogPath);
    }

    [Fact]
    public void SimulationWorkerReadsTheAbilityCatalogCopiedToItsOutputUnlessConfigured()
    {
        var defaults = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(WorkerSettings())
            .Build());
        var configuredPath = Path.Combine(Path.GetTempPath(), "configured-ability-catalog.json");
        var settings = WorkerSettings();
        settings["SimulationWorker:AbilityCatalogPath"] = configuredPath;
        var configured = SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build());

        Assert.Equal(
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                SimulationWorkerConfig.DefaultAbilityCatalogPath)),
            defaults.AbilityCatalogPath);
        Assert.Equal(
            AbilityCatalogTestData.Compile().Revision,
            AbilityCatalogFileLoader.Load(defaults.AbilityCatalogPath).Revision);
        Assert.Equal(Path.GetFullPath(configuredPath), configured.AbilityCatalogPath);
    }

    [Fact]
    public void SimulationWorkerDerivesActorSpawnsPathFromWorldIdentity()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:WorldId"] = "development-world-2";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var config = SimulationWorkerConfig.FromConfiguration(configuration);
        var manifest = WorldManifestFileStore.Load(WorldDataRootPath(), "development-world-2");

        Assert.Equal(
            WorldManifestFileStore.ResolveActorSpawnsPath(
                WorldDataRootPath(),
                "development-world-2"),
            config.ActorSpawnsPath);
        Assert.Equal(manifest.bounds.minimumX, config.MovementSimulation.MinimumX);
        Assert.Equal(manifest.bounds.maximumX, config.MovementSimulation.MaximumX);
        Assert.Equal(manifest.spawn.z, config.MovementSpawn.Z);
    }

    [Fact]
    public void SimulationWorkerRejectsMissingSelectedWorldManifest()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:WorldId"] = "missing-world";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains(
            "could not load the configured World",
            exception.Message);
    }

    [Fact]
    public void DevelopmentGlobalItemAccessIsExplicitAndEnvironmentGuarded()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DevelopmentItemInteractions:GlobalBankAndRecoveryAccess"] = "true"
            })
            .Build();

        var productionError = Assert.Throws<InvalidOperationException>(() =>
            DevelopmentItemInteractionOptions.FromConfiguration(
                configuration,
                isDevelopment: false));
        Assert.Contains("can only be true in the Development environment", productionError.Message);

        var options = DevelopmentItemInteractionOptions.FromConfiguration(
            configuration,
            isDevelopment: true);
        Assert.True(options.GlobalBankAndRecoveryAccess);
    }

    // A snapshot record names a position within 256 m of the recipient, so no view may reach further.
    [Theory]
    [InlineData("240", false)]
    [InlineData("241", true)]
    public void SimulationWorkerRejectsAnInterestBeyondTheReachOfASnapshotRecord(string exitRadius, bool rejected)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:InterestManagement:ExitRadius"] = exitRadius;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        if (!rejected)
        {
            Assert.Equal(240f, SimulationWorkerConfig.FromConfiguration(configuration).InterestManagement.ExitRadius);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains("SimulationWorker:InterestManagement:ExitRadius must be at most 240 m", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SimulationWorkerRejectsUnsafeResilienceLimits()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:SessionReleaseMaxConcurrency"] = "129";
        settings["SimulationWorker:UdpQuotas:InboundPacketBurst"] = "20001";
        settings["SimulationWorker:UdpQuotas:AggregateSnapshotBytesPerSecond"] = "268435457";
        settings["SimulationWorker:InterestManagement:CellSize"] = "1";
        settings["SimulationWorker:InterestManagement:ExitRadius"] = "100";
        settings["SimulationWorker:CollisionStreaming:UnloadRadiusChunks"] = "17";
        settings["SimulationWorker:RegistryAcquireTimeoutSeconds"] = "10";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains("SessionReleaseMaxConcurrency must not exceed 128", exception.Message);
        Assert.Contains("UDP quota rates or bursts exceed", exception.Message);
        Assert.Contains("aggregate snapshot quota exceeds", exception.Message);
        Assert.Contains("no more than 64 searched cells", exception.Message);
        Assert.Contains("UnloadRadiusChunks must not exceed 16", exception.Message);
        Assert.Contains(
            "RegistryAcquireTimeoutSeconds must be longer than RegistryHeartbeatSeconds",
            exception.Message);
    }

    // Entities enter a view only while the reliable queue holds less than half of the limit that
    // disconnects a peer, and that half must hold one burst of 128 entities of 2 packets: 512
    // is the least limit that does, and a smaller one is a configuration error that says so.
    [Theory]
    [InlineData("511", true)]
    [InlineData("256", true)]
    [InlineData("512", false)]
    [InlineData("1024", false)]
    public void SimulationWorkerRejectsAQueueLimitThatLeavesNoRoomForABurstOfEntries(string limit, bool rejected)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:Admission:MaxReliableQueuedPackets"] = limit;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (!rejected)
        {
            Assert.Equal(
                int.Parse(limit, System.Globalization.CultureInfo.InvariantCulture),
                SimulationWorkerConfig.FromConfiguration(configuration).Admission.MaxReliableQueuedPackets);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains(
            "SimulationWorker:Admission:MaxReliableQueuedPackets must be at least 512: entities enter a view only while the reliable queue holds less than half of it, and that half has to hold one burst of 128 entities of 2 packets each.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // Underground places keep out of each other's sight only by their spacing, so a World with an
    // underground place needs an interest exit radius below it; a World without one does not.
    [Theory]
    [InlineData(true, "199.9", false)]
    [InlineData(true, "200", true)]
    [InlineData(false, "200", false)]
    public void SimulationWorkerRejectsAnInterestThatReachesFromOneUndergroundPlaceToTheNext(
        bool underground,
        string exitRadius,
        bool rejected)
    {
        var root = Path.Combine(Path.GetTempPath(), "shooter-mmo-underground-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = WorkerSettings();
            settings["SimulationWorker:WorldDataPath"] = root;
            settings["SimulationWorker:InterestManagement:ExitRadius"] = exitRadius;
            WriteWorld(root, "development-world-1", underground);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

            if (!rejected)
            {
                Assert.Equal(underground, SimulationWorkerConfig.FromConfiguration(configuration).Places.HasUndergroundPlace);
                return;
            }

            var exception = Assert.Throws<InvalidOperationException>(
                () => SimulationWorkerConfig.FromConfiguration(configuration));
            Assert.Contains(
                "SimulationWorker:InterestManagement:ExitRadius must be less than 200 m, the least distance between two underground places, because the World has an underground place",
                exception.Message,
                StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SimulationWorkerRejectsAnInterestRefreshIntervalLongerThanOneSecond()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:InterestManagement:RefreshIntervalSnapshots"] = "16";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains("RefreshIntervalSnapshots must not exceed one second", exception.Message);
    }

    [Theory]
    [InlineData("InterestManagement:NearRadius", "0", "NearRadius must be positive")]
    [InlineData("InterestManagement:NearExitRadius", "40", "NearExitRadius at least NearRadius")]
    [InlineData("InterestManagement:NearExitRadius", "129", "at most EnterRadius")]
    [InlineData("InterestManagement:DetailRadius", "0", "DetailRadius must be positive")]
    [InlineData("InterestManagement:DetailRadius", "49", "DetailRadius must be positive and at least NearRadius")]
    [InlineData("InterestManagement:DetailExitRadius", "69", "DetailExitRadius at least DetailRadius")]
    [InlineData("InterestManagement:DetailExitRadius", "145", "at most ExitRadius")]
    [InlineData("SnapshotReplication:PlayerBytesPerSecond", "1000", "PlayerBytesPerSecond must hold")]
    [InlineData("SnapshotReplication:PlayerBytesPerSecond", "300000", "at most UdpQuotas:SnapshotBytesPerSecond")]
    [InlineData("SnapshotReplication:FarIntervalSnapshots", "16", "must not exceed one second of snapshots")]
    [InlineData("SnapshotReplication:StopRepeats", "0", "StopRepeats must be a positive integer")]
    [InlineData("SnapshotReplication:RefreshIntervalSnapshots", "2", "RefreshIntervalSnapshots must lie between")]
    [InlineData("SnapshotReplication:RefreshIntervalSnapshots", "151", "RefreshIntervalSnapshots must lie between")]
    public void SimulationWorkerRejectsInvalidTiersAndRecordSchedules(string key, string value, string message)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:" + key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SimulationWorkerRejectsInvalidSharedItemInteractionRadii()
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:ItemInteraction:CorpseInteractionRadius"] = "21";
        settings["SimulationWorker:ItemInteraction:CorpseDiscoveryRadius"] = "2";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));

        Assert.Contains("CorpseInteractionRadius must be greater than 0 and at most 20", exception.Message);
        Assert.Contains("CorpseDiscoveryRadius must be at least the interaction radius", exception.Message);
    }

    [Theory]
    [InlineData(null, 30, null)]
    [InlineData("5", 5, null)]
    [InlineData("0", 0, "SimulationWorker:CharacterCheckpointSeconds must be a positive integer.")]
    [InlineData("3601", 0, "SimulationWorker:CharacterCheckpointSeconds must not exceed 3600.")]
    public void TheCharacterCheckpointIntervalDefaultsToThirtySecondsAndIsBounded(
        string? value,
        int expectedSeconds,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:CharacterCheckpointSeconds"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            var config = SimulationWorkerConfig.FromConfiguration(configuration);
            Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), config.CharacterCheckpointInterval);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    [Theory]
    [InlineData(null, 20, null)]
    [InlineData("1", 1, null)]
    [InlineData("3600", 3600, null)]
    [InlineData("0", 0, "SimulationWorker:LingeringBodySeconds must be a positive integer.")]
    [InlineData("-5", 0, "SimulationWorker:LingeringBodySeconds must be a positive integer.")]
    [InlineData("3601", 0, "SimulationWorker:LingeringBodySeconds must not exceed 3600.")]
    public void TheLingeringBodyTimeDefaultsToTwentySecondsAndIsBounded(
        string? value,
        int expectedSeconds,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:LingeringBodySeconds"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            Assert.Equal(expectedSeconds, SimulationWorkerConfig.FromConfiguration(configuration).LingeringBodySeconds);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    // The worker plays on for the outage tolerance without GameService and retries an uncertain
    // operation for the horizon, which must leave a minute more than the tolerance.
    [Theory]
    [InlineData(null, null, null, 120, 600, 2000, null)]
    [InlineData("10", "70", "500", 10, 70, 500, null)]
    [InlineData("600", "3600", null, 600, 3600, 2000, null)]
    [InlineData("9", null, null, 0, 0, 0, "SimulationWorker:GameServiceOutageToleranceSeconds must be between 10 and 600.")]
    [InlineData("601", "3600", null, 0, 0, 0, "SimulationWorker:GameServiceOutageToleranceSeconds must be between 10 and 600.")]
    [InlineData("120", "179", null, 0, 0, 0, "SimulationWorker:UncertainOperationRetryHorizonSeconds must be at least GameServiceOutageToleranceSeconds plus 60")]
    [InlineData(null, "3601", null, 0, 0, 0, "SimulationWorker:UncertainOperationRetryHorizonSeconds must be at least GameServiceOutageToleranceSeconds plus 60 and must not exceed 3600.")]
    [InlineData(null, null, "10000", 0, 0, 0, "SimulationWorker:RegistryHeartbeatRetryMilliseconds must be shorter than RegistryHeartbeatSeconds.")]
    public void TheOutageToleranceRetryHorizonAndHeartbeatRetryHaveDefaultsAndBounds(
        string? tolerance,
        string? horizon,
        string? retry,
        int expectedTolerance,
        int expectedHorizon,
        int expectedRetryMilliseconds,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:GameServiceOutageToleranceSeconds"] = tolerance;
        settings["SimulationWorker:UncertainOperationRetryHorizonSeconds"] = horizon;
        settings["SimulationWorker:RegistryHeartbeatRetryMilliseconds"] = retry;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            var config = SimulationWorkerConfig.FromConfiguration(configuration);
            Assert.Equal(TimeSpan.FromSeconds(expectedTolerance), config.GameServiceOutageTolerance);
            Assert.Equal(TimeSpan.FromSeconds(expectedHorizon), config.UncertainOperationRetryHorizon);
            Assert.Equal(TimeSpan.FromMilliseconds(expectedRetryMilliseconds), config.RegistryHeartbeatRetryDelay);
            Assert.Equal(
                config.GameServiceOutageTolerance
                    + SimulationWorkerConfig.OutageMonitorPollInterval
                    + config.RegistryHeartbeatRetryDelay
                    + config.GameServiceTimeout,
                config.MinimumSessionLease);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    // The comparison finds what a lost message left behind and is all that renews a development
    // bot, so it neither runs all the time nor rarer than once a minute.
    [Theory]
    [InlineData("10", 10, null)]
    [InlineData("60", 60, null)]
    [InlineData("9", 0, "SimulationWorker:SessionComparisonSeconds must be between 10 and 60.")]
    [InlineData("61", 0, "SimulationWorker:SessionComparisonSeconds must be between 10 and 60.")]
    [InlineData("0", 0, "SimulationWorker:SessionComparisonSeconds must be a positive integer.")]
    [InlineData(null, 0, "SimulationWorker:SessionComparisonSeconds must be a positive integer.")]
    public void TheSessionComparisonIntervalStaysBetweenTenSecondsAndAMinute(
        string? value,
        int expectedSeconds,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:SessionComparisonSeconds"] = value;

        AssertBounds(settings, expectedError, config => Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), config.SessionComparisonInterval));
    }

    // The releases of a stop share the calls to GameService with the rest of the stop, so how many
    // run at once has an upper bound.
    [Theory]
    [InlineData("1", 1, null)]
    [InlineData("128", 128, null)]
    [InlineData("129", 0, "SimulationWorker:SessionReleaseMaxConcurrency must not exceed 128.")]
    [InlineData("0", 0, "SimulationWorker:SessionReleaseMaxConcurrency must be a positive integer.")]
    public void TheReleasesOfAStopRunWithABoundedConcurrency(
        string value,
        int expectedConcurrency,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:SessionReleaseMaxConcurrency"] = value;

        AssertBounds(settings, expectedError, config => Assert.Equal(expectedConcurrency, config.SessionReleaseMaxConcurrency));
    }

    private static void AssertBounds(
        Dictionary<string, string?> settings,
        string? expectedError,
        Action<SimulationWorkerConfig> accepted)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        if (expectedError is null)
        {
            accepted(SimulationWorkerConfig.FromConfiguration(configuration));
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    // The wait for an acknowledged reason ends in the disconnect only within LiteNetLib's
    // disconnect timeout, the join handshake timeout of 10 seconds here.
    [Theory]
    [InlineData(null, 2000, null)]
    [InlineData("1", 1, null)]
    [InlineData("10000", 10000, null)]
    [InlineData("0", 0, "SimulationWorker:GracefulDisconnectMaximumMilliseconds must be a positive integer.")]
    [InlineData("10001", 0, "SimulationWorker:GracefulDisconnectMaximumMilliseconds must not exceed JoinHandshakeTimeoutSeconds.")]
    public void TheGracefulDisconnectMaximumDefaultsToTwoSecondsAndStaysWithinTheDisconnectTimeout(
        string? value,
        int expectedMilliseconds,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:GracefulDisconnectMaximumMilliseconds"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            Assert.Equal(
                TimeSpan.FromMilliseconds(expectedMilliseconds),
                SimulationWorkerConfig.FromConfiguration(configuration).GracefulDisconnectMaximum);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    [Theory]
    [InlineData(null, 30, null)]
    [InlineData("1", 1, null)]
    [InlineData("500", 500, null)]
    [InlineData("0", 0, "SimulationWorker:TickPhaseFailureLimit must be a positive integer.")]
    [InlineData("-3", 0, "SimulationWorker:TickPhaseFailureLimit must be a positive integer.")]
    public void TheTickPhaseFailureLimitDefaultsToThirtyAndIsAtLeastOne(
        string? value,
        int expectedLimit,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:TickPhaseFailureLimit"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            Assert.Equal(expectedLimit, SimulationWorkerConfig.FromConfiguration(configuration).TickPhaseFailureLimit);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    // The realtime loop thread runs at Normal priority unless the setting raises it.
    [Theory]
    [InlineData(null, ThreadPriority.Normal, null)]
    [InlineData("Normal", ThreadPriority.Normal, null)]
    [InlineData("aboveNormal", ThreadPriority.AboveNormal, null)]
    [InlineData(" Highest ", ThreadPriority.Highest, null)]
    [InlineData("BelowNormal", ThreadPriority.Normal, "SimulationWorker:Realtime:LoopThreadPriority must be Normal, AboveNormal, or Highest.")]
    [InlineData("3", ThreadPriority.Normal, "SimulationWorker:Realtime:LoopThreadPriority must be Normal, AboveNormal, or Highest.")]
    [InlineData("TimeCritical", ThreadPriority.Normal, "SimulationWorker:Realtime:LoopThreadPriority must be Normal, AboveNormal, or Highest.")]
    public void TheLoopThreadPriorityIsNormalAboveNormalOrHighest(
        string? value,
        ThreadPriority expectedPriority,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:Realtime:LoopThreadPriority"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            Assert.Equal(expectedPriority, SimulationWorkerConfig.FromConfiguration(configuration).LoopThreadPriority);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    // The steps follow the movement tick rate, 30 Hz here; 0 keeps the plain run-ahead.
    [Theory]
    [InlineData(null, 3, 90, null)]
    [InlineData("0", 0, 0, null)]
    [InlineData("5", 5, 150, null)]
    [InlineData("6", 0, 0, "SimulationWorker:Movement:PathContinuationSeconds must be a whole number from 0 to 5.")]
    [InlineData("-1", 0, 0, "SimulationWorker:Movement:PathContinuationSeconds must be a whole number from 0 to 5.")]
    [InlineData("1.5", 0, 0, "SimulationWorker:Movement:PathContinuationSeconds must be a whole number from 0 to 5.")]
    public void ThePathContinuationDefaultsToThreeSecondsAndStaysWithinFive(
        string? value,
        int expectedSeconds,
        int expectedSteps,
        string? expectedError)
    {
        var settings = WorkerSettings();
        settings["SimulationWorker:Movement:PathContinuationSeconds"] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        if (expectedError is null)
        {
            var config = SimulationWorkerConfig.FromConfiguration(configuration);
            Assert.Equal(expectedSeconds, config.PathContinuationSeconds);
            Assert.Equal(expectedSteps, config.PathContinuationSteps);
            return;
        }

        var exception = Assert.Throws<InvalidOperationException>(
            () => SimulationWorkerConfig.FromConfiguration(configuration));
        Assert.Contains(expectedError, exception.Message);
    }

    [Fact]
    public void ThePerformanceReportPathIsOptionalAndResolvedToAFullPath()
    {
        var settings = WorkerSettings();
        var unset = SimulationWorkerConfig.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        settings["SimulationWorker:PerformanceReportPath"] = "artifacts/load/worker-performance.jsonl";
        var set = SimulationWorkerConfig.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        Assert.Null(unset.PerformanceReportPath);
        Assert.Equal(
            Path.GetFullPath("artifacts/load/worker-performance.jsonl"),
            set.PerformanceReportPath);
    }

    internal static Dictionary<string, string?> WorkerSettings()
    {
        return new Dictionary<string, string?>
        {
            ["SimulationWorker:SimulationWorkerId"] = "local-simulation-worker-1",
            ["SimulationWorker:FleetId"] = "local-fleet",
            ["SimulationWorker:NodeId"] = "local-node-1",
            ["SimulationWorker:ShardId"] = "local-shard-1",
            ["SimulationWorker:WorldId"] = "development-world-1",
            ["SimulationWorker:WorldDataPath"] = WorldDataRootPath(),
            ["SimulationWorker:UdpPort"] = "27015",
            ["SimulationWorker:AdvertisedHost"] = "127.0.0.1",
            ["SimulationWorker:AdvertisedUdpPort"] = "27015",
            ["SimulationWorker:MaxConnections"] = "100",
            ["SimulationWorker:JoinHandshakeTimeoutSeconds"] = "10",
            ["SimulationWorker:NetworkPollIntervalMilliseconds"] = "15",
            ["SimulationWorker:GameServiceBaseUrl"] = "http://localhost:5000",
            ["SimulationWorker:GameServiceTimeoutSeconds"] = "5",
            ["SimulationWorker:GameServiceSecret"] = "test-simulation-worker-secret-at-least-32-characters",
            ["SimulationWorker:SessionComparisonSeconds"] = "60",
            ["SimulationWorker:SessionReleaseMaxConcurrency"] = "8",
            ["SimulationWorker:RegistryHeartbeatSeconds"] = "10",
            ["SimulationWorker:NetworkMetricsLogSeconds"] = "30",
            ["SimulationWorker:UdpQuotas:InboundPacketsPerSecond"] = "120",
            ["SimulationWorker:UdpQuotas:InboundPacketBurst"] = "240",
            ["SimulationWorker:UdpQuotas:InboundBytesPerSecond"] = "131072",
            ["SimulationWorker:UdpQuotas:InboundByteBurst"] = "262144",
            ["SimulationWorker:UdpQuotas:SnapshotBytesPerSecond"] = "262144",
            ["SimulationWorker:UdpQuotas:SnapshotByteBurst"] = "524288",
            ["SimulationWorker:UdpQuotas:AggregateSnapshotBytesPerSecond"] = "39845888",
            ["SimulationWorker:UdpQuotas:AggregateSnapshotByteBurst"] = "4194304",
            ["SimulationWorker:InterestManagement:CellSize"] = "64",
            ["SimulationWorker:InterestManagement:EnterRadius"] = "128",
            ["SimulationWorker:InterestManagement:ExitRadius"] = "144",
            ["SimulationWorker:CollisionStreaming:LoadRadiusChunks"] = "2",
            ["SimulationWorker:CollisionStreaming:UnloadRadiusChunks"] = "3",
            ["SimulationWorker:Movement:TickRateHz"] = "30",
            ["SimulationWorker:Movement:SnapshotRateHz"] = "15",
            ["SimulationWorker:Movement:WalkSpeed"] = "5",
            ["SimulationWorker:Movement:RotationSpeedDegrees"] = "720",
            ["SimulationWorker:Movement:Gravity"] = "-24",
            ["SimulationWorker:Movement:MaximumFallSpeed"] = "55",
            ["SimulationWorker:Movement:GroundedVerticalVelocity"] = "-2",
            ["SimulationWorker:Movement:CharacterRadius"] = "0.35",
            ["SimulationWorker:Movement:CharacterHeight"] = "2",
            ["SimulationWorker:Movement:StepHeight"] = "0.35",
            ["SimulationWorker:Movement:MaximumSlopeDegrees"] = "45",
            ["SimulationWorker:Movement:GroundSnapDistance"] = "0.4",
            ["SimulationWorker:Movement:MaximumSubstepDistance"] = "0.1",
            ["SimulationWorker:Movement:MaximumPenetrationIterations"] = "6"
        };
    }

    // A World whose surface reaches 31 m from the origin, with a cellar in the underground area
    // when asked for.
    private static void WriteWorld(string root, string worldId, bool underground)
    {
        var cellar = underground
            ? """
              ,
                  {
                    "id": "cellar",
                    "kind": "underground",
                    "bounds": { "minimumX": -20.0, "maximumX": 20.0, "minimumZ": 1010.0, "maximumZ": 1050.0 }
                  }
              """
            : string.Empty;
        var directory = Directory.CreateDirectory(Path.Combine(root, worldId)).FullName;
        File.WriteAllText(
            Path.Combine(directory, "world.json"),
            $$"""
            {
              "formatVersion": 4,
              "worldId": "{{worldId}}",
              "displayName": "Underground Test World",
              "clientSceneName": "UndergroundTestWorld",
              "groundHeight": 0.0,
              "bounds": { "minimumX": -31.0, "maximumX": 31.0, "minimumZ": -31.0, "maximumZ": 1100.0 },
              "undergroundStartZ": 1000.0,
              "places": [
                {
                  "id": "surface",
                  "kind": "surface",
                  "bounds": { "minimumX": -31.0, "maximumX": 31.0, "minimumZ": -31.0, "maximumZ": 31.0 }
                }{{cellar}}
              ],
              "transitions": [],
              "spawn": { "x": 0.0, "y": 0.0, "z": 0.0, "yawDegrees": 0.0 }
            }
            """);
    }

    private static string WorldDataRootPath()
    {
        return RepositoryPaths.Worlds;
    }
}
