using Microsoft.Extensions.Configuration;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.StackStress;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.Server.Common.Items;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Tests;

public sealed class GameServiceConfigurationValidationTests
{
    [Fact]
    public void TheMigrationLockTimeoutIsOptionalAndBounded()
    {
        var defaults = GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(Settings(includeSecrets: true))
            .Build());
        var settings = Settings(includeSecrets: true);
        settings["Database:MigrationLockTimeoutMilliseconds"] = "50";

        var exception = Assert.Throws<InvalidOperationException>(() =>
            GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build()));

        Assert.Equal(TimeSpan.FromSeconds(5), defaults.Platform.MigrationLockTimeout);
        Assert.Contains("Database:MigrationLockTimeoutMilliseconds must be an integer from 100 to 600000", exception.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("86401")]
    [InlineData("soon")]
    public void TheMigrationCommandTimeoutIsOptionalAndBounded(string invalid)
    {
        var defaults = GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(Settings(includeSecrets: true))
            .Build());
        var settings = Settings(includeSecrets: true);
        settings["Database:MigrationCommandTimeoutSeconds"] = "900";
        var set = GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build());
        settings["Database:MigrationCommandTimeoutSeconds"] = invalid;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build()));

        Assert.Equal(TimeSpan.FromSeconds(300), defaults.Platform.MigrationCommandTimeout);
        Assert.Equal(TimeSpan.FromSeconds(900), set.Platform.MigrationCommandTimeout);
        Assert.Contains("Database:MigrationCommandTimeoutSeconds must be an integer from 1 to 86400", exception.Message);
    }

    [Fact]
    public void GameServiceRejectsMissingSecretsAndConnections()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(Settings(includeSecrets: false))
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceCoreConfiguration.FromConfiguration(configuration));

        Assert.Contains("ConnectionStrings:Postgres is required", exception.Message);
        Assert.Contains("SIMULATION_WORKER_SERVICE_SECRET", exception.Message);
        Assert.Contains("Directory:Secret must be at least 32 characters", exception.Message);
    }

    [Fact]
    public void GameServiceAcceptsCompleteConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(Settings(includeSecrets: true))
            .Build();

        var config = GameServiceCoreConfiguration.FromConfiguration(configuration);

        Assert.Equal(TimeSpan.FromSeconds(30), config.Placement.WorkerHeartbeatTimeout);
        var postgres = new NpgsqlConnectionStringBuilder(config.Platform.PostgresConnectionString);
        Assert.Equal(64, postgres.MaxPoolSize);
        Assert.Equal(PlatformOptions.DefaultMaximumPreparedStatements, postgres.MaxAutoPrepare);
        Assert.Equal(ServiceContract.Version, ServicePeers.Parse(GameServiceIdentity.Value, postgres.ApplicationName!)?.ContractVersion);
        Assert.Contains("idle_in_transaction_session_timeout=10000", postgres.Options, StringComparison.Ordinal);
        Assert.Contains("tcp_user_timeout=30000", postgres.Options, StringComparison.Ordinal);
    }

    [Fact]
    public void PlacementMetricsIntervalIsOptionalAndBounded()
    {
        var defaults = GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(Settings(includeSecrets: true))
            .Build());
        var settings = Settings(includeSecrets: true);
        settings["Simulation:MetricsIntervalSeconds"] = "0";

        var exception = Assert.Throws<InvalidOperationException>(() =>
            GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build()));

        Assert.Equal(TimeSpan.FromSeconds(15), defaults.Placement.MetricsInterval);
        Assert.Contains("Simulation:MetricsIntervalSeconds must be an integer from 1 to 3600", exception.Message);
    }

    [Theory]
    [InlineData("Directory:ServiceAddresses", null, "Directory:ServiceAddresses is required.")]
    [InlineData("Directory:ServiceAddresses", "localhost:5000", "Directory:ServiceAddresses must be an absolute HTTP or HTTPS URL")]
    [InlineData("Directory:ServiceAddresses", "http://one;http://one", "Directory:ServiceAddresses must not name the same address twice.")]
    [InlineData("Directory:ShardGroupId", "", "Directory:ShardGroupId must use a valid Shard Group identifier.")]
    [InlineData("Directory:ShardGroupId", "group 2", "Directory:ShardGroupId must use a valid Shard Group identifier.")]
    [InlineData("Directory:Secret", null, "Directory:Secret must be at least 32 characters")]
    [InlineData("Directory:Secret", "hidden-word", "Directory:Secret must be at least 32 characters")]
    [InlineData("Directory:Secret", "replace-with-a-long-hidden-word-of-a-group", "Directory:Secret")]
    public void AGroupNeedsAddressesAndASecretOfTheDirectory(string key, string? value, string expected)
    {
        var settings = Settings(includeSecrets: true);
        settings[key] = value;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            GameServiceCoreConfiguration.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build()));

        Assert.Contains($"- {expected}", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden-word", exception.Message, StringComparison.Ordinal);
    }

    // A game with one group has no setting for it.
    [Theory]
    [InlineData(null, "group-1")]
    [InlineData("group-2", "group-2")]
    public void TheGroupComesFromTheSettings(string? setting, string expected)
    {
        var settings = Settings(includeSecrets: true);
        settings["Directory:ShardGroupId"] = setting;

        var configuration = GameServiceCoreConfiguration.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        Assert.Equal(expected, configuration.Directory.ShardGroupId);
    }

    // What a deployment from before the directory still has in its environment does no harm.
    [Fact]
    public void ALeftOverSettingOfTheDirectoryIsIgnored()
    {
        var settings = Settings(includeSecrets: true);
        settings["ConnectionStrings:Redis"] = "not a connection string";
        settings["Auth:SessionIdleLifetimeDays"] = "never";
        settings["RedisAcceleration:Enabled"] = "perhaps";
        settings["Game:MaxCharactersPerAccount"] = "many";
        settings["RateLimiting:Authentication:PermitLimit"] = "0";
        settings["Social:ServiceKey"] = "short";

        var configuration = GameServiceCoreConfiguration.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        Assert.Equal(new Uri("http://127.0.0.1:1"), configuration.Directory.ServiceAddresses.Single());
    }

    [Theory]
    [InlineData("0", "positive integer")]
    [InlineData("1001", "must not exceed")]
    public void GameServiceRejectsUnsafePostgresPoolSize(
        string maximumPoolSize,
        string expectedMessage)
    {
        var settings = Settings(includeSecrets: true);
        settings["Database:MaximumPoolSize"] = maximumPoolSize;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceCoreConfiguration.FromConfiguration(configuration));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    // 0 turns prepared statements off, for a proxy that shares server connections.
    [Theory]
    [InlineData("0", 0)]
    [InlineData("64", 64)]
    [InlineData("-1", null)]
    [InlineData("5001", null)]
    public void PreparedStatementsAreBoundedAndCanBeTurnedOff(string value, int? expected)
    {
        var settings = Settings(includeSecrets: true);
        settings[PlatformOptions.MaximumPreparedStatementsKey] = value;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        if (expected is null)
        {
            var exception = Assert.Throws<InvalidOperationException>(
                () => GameServiceCoreConfiguration.FromConfiguration(configuration));
            Assert.Contains("Database:MaximumPreparedStatements must be an integer from 0 to 5000", exception.Message);
            return;
        }

        var config = GameServiceCoreConfiguration.FromConfiguration(configuration);
        Assert.Equal(
            expected,
            new NpgsqlConnectionStringBuilder(config.Platform.PostgresConnectionString).MaxAutoPrepare);
    }

    [Theory]
    [InlineData("Simulation:JoinTicketLifetimeSeconds", "60", "from 1 to 59")]
    public void GameServiceRejectsOutOfRangeAccessLimits(
        string key,
        string value,
        string expectedMessage)
    {
        var settings = Settings(includeSecrets: true);
        settings[key] = value;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceCoreConfiguration.FromConfiguration(configuration));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GameServiceRejectsThePlaceholderWorkerSecret()
    {
        var settings = Settings(includeSecrets: true);
        settings.Remove("ServiceAuthentication:SimulationWorkers:local-simulation-worker-1");
        settings["SIMULATION_WORKER_SERVICE_SECRET"] =
            "replace-with-a-long-local-simulation-worker-secret";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceCoreConfiguration.FromConfiguration(configuration));

        Assert.Contains("placeholder", exception.Message);
    }

    [Fact]
    public void GameServiceAcceptsSharedWorkerSecretWithoutEnvironmentWorkerIdentity()
    {
        var settings = Settings(includeSecrets: true);
        settings.Remove("ServiceAuthentication:SimulationWorkers:local-simulation-worker-1");
        settings["SIMULATION_WORKER_SERVICE_SECRET"] =
            "test-shared-simulation-secret-at-least-32-characters";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var config = GameServiceCoreConfiguration.FromConfiguration(configuration);

        Assert.Equal(TimeSpan.FromSeconds(30), config.Placement.WorkerHeartbeatTimeout);
    }

    [Fact]
    public void StackStressFixturesRequireDevelopmentLoopbackTestDatabaseAndSecret()
    {
        var settings = new Dictionary<string, string?>
        {
            ["StackStressFixtures:Enabled"] = "true",
            ["StackStressFixtures:InventoryDefinitionId"] = "fixture.potion",
            ["StackStressFixtures:LootDefinitionId"] = "fixture.ore",
            [StackStressFixtureOptions.SecretEnvironmentVariable] =
                "test-stack-stress-fixture-secret-at-least-32-characters"
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var options = StackStressFixtureOptions.FromConfiguration(
            configuration,
            isDevelopment: true,
            "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test");

        Assert.True(options.Enabled);
        Assert.Equal("fixture.potion", options.InventoryDefinitionId);
        Assert.Equal("fixture.ore", options.LootDefinitionId);

        settings.Remove("StackStressFixtures:LootDefinitionId");
        var missingDefinition = Assert.Throws<InvalidOperationException>(() =>
            StackStressFixtureOptions.FromConfiguration(
                new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
                isDevelopment: true,
                "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test"));
        Assert.Contains("LootDefinitionId", missingDefinition.Message, StringComparison.Ordinal);

        var production = Assert.Throws<InvalidOperationException>(() =>
            StackStressFixtureOptions.FromConfiguration(
                configuration,
                isDevelopment: false,
                "Host=database.example;Database=game;Username=test;Password=test"));
        Assert.Contains("Development", production.Message, StringComparison.Ordinal);
        Assert.Contains("loopback", production.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("stress", production.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StackStressKitsComeFromConfigurationAndAMalformedKitIsRejected()
    {
        var settings = new Dictionary<string, string?>
        {
            ["StackStressFixtures:Kits:bow:0:DefinitionId"] = "fixture.bow",
            ["StackStressFixtures:Kits:bow:0:Quantity"] = "1",
            ["StackStressFixtures:Kits:bow:1:DefinitionId"] = "fixture.arrow",
            ["StackStressFixtures:Kits:bow:1:Quantity"] = "40"
        };

        var options = StackStressFixtureOptions.FromConfiguration(
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            isDevelopment: true,
            "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test");

        var kit = Assert.Single(options.Kits);
        Assert.Equal("bow", kit.Key);
        Assert.Equal(
            [new StackStressFixtureOptions.KitGrant("fixture.bow", 1), new StackStressFixtureOptions.KitGrant("fixture.arrow", 40)],
            kit.Value);

        settings["StackStressFixtures:Kits:bow:1:Quantity"] = "0";
        settings["StackStressFixtures:Kits:Bad_Name:0:DefinitionId"] = "fixture.sword";
        settings["StackStressFixtures:Kits:Bad_Name:0:Quantity"] = "1";
        var invalid = Assert.Throws<InvalidOperationException>(() =>
            StackStressFixtureOptions.FromConfiguration(
                new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
                isDevelopment: true,
                "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test"));
        Assert.Contains("Kits:bow:1", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("Kits:Bad_Name", invalid.Message, StringComparison.Ordinal);
    }

    // The checked-in Development settings name only items of the compiled catalog, so a renamed
    // item fails here instead of in a load run.
    [Fact]
    public void TheCheckedInStackStressFixturesNameCatalogItems()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(
                RepositoryPaths.Root,
                "src",
                "Server",
                "GameService",
                "Config",
                "appsettings.Development.json"))
            .Build();
        var options = StackStressFixtureOptions.FromConfiguration(
            configuration,
            isDevelopment: true,
            "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test");
        var definitions = ItemCatalogFileLoader
            .Load(Path.Combine(RepositoryPaths.Generated, "Items", "core.item-catalog.json"))
            .Definitions
            .Select(definition => definition.Id)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains(options.InventoryDefinitionId, definitions);
        Assert.Contains(options.LootDefinitionId, definitions);
        Assert.NotEmpty(options.Kits);
        Assert.All(
            options.Kits.Values.SelectMany(kit => kit),
            grant => Assert.Contains(grant.DefinitionId, definitions));
    }

    [Fact]
    public void NpcItemLifecycleRequiresPositiveServerOwnedInsurancePrice()
    {
        var validConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Items:NpcLifecycle:InsurancePrice"] = "175",
                ["Items:NpcLifecycle:QuestGrantId"] = "quest.test.grant",
                ["Items:NpcLifecycle:QuestItemDefinitionId"] = "quest_item.test",
                ["Items:NpcLifecycle:QuestItemQuantity"] = "1"
            })
            .Build();

        var options = NpcItemLifecycleOptions.FromConfiguration(validConfiguration);
        Assert.Equal(175, options.InsurancePrice);

        var invalidConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Items:NpcLifecycle:InsurancePrice"] = "0"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            NpcItemLifecycleOptions.FromConfiguration(invalidConfiguration));
    }

    [Fact]
    public void GameServiceRejectsInvalidTopologyAndWorkerCredentialIdentity()
    {
        var settings = Settings(includeSecrets: true);
        settings.Remove("ServiceAuthentication:SimulationWorkers:local-simulation-worker-1");
        settings["ServiceAuthentication:SimulationWorkers:invalid/worker"] =
            "test-simulation-worker-secret-at-least-32-characters";
        settings["Simulation:Topology:Shards:0:FleetId"] = "missing-fleet";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceCoreConfiguration.FromConfiguration(configuration));

        Assert.Contains("must use a valid worker identifier", exception.Message);
        Assert.Contains("FleetId references an unknown fleet", exception.Message);
    }

    private static Dictionary<string, string?> Settings(bool includeSecrets)
    {
        var settings = new Dictionary<string, string?>
        {
            ["HealthChecks:TimeoutMilliseconds"] = "1000",
            ["Database:RunMigrationsOnStartup"] = "true",
            ["Database:MaximumPoolSize"] = "64",
            ["Directory:ServiceAddresses"] = "http://127.0.0.1:1",
            ["Simulation:JoinTicketLifetimeSeconds"] = "30",
            ["Simulation:SessionLeaseLifetimeSeconds"] = "30",
            ["Simulation:WorkerHeartbeatTimeoutSeconds"] = "30",
            ["Simulation:Topology:Fleets:0:Id"] = "local-fleet",
            ["Simulation:Topology:Fleets:0:DisplayName"] = "Local Development",
            ["Simulation:Topology:Fleets:0:RegionCode"] = "LOCAL",
            ["Simulation:Topology:Nodes:0:Id"] = "local-node-1",
            ["Simulation:Topology:Nodes:0:FleetId"] = "local-fleet",
            ["Simulation:Topology:Nodes:0:DisplayName"] = "Local Node 1",
            ["Simulation:Topology:Shards:0:Id"] = "local-shard-1",
            ["Simulation:Topology:Shards:0:FleetId"] = "local-fleet",
            ["Simulation:Topology:Shards:0:DisplayName"] = "Local Shard 1",
            ["Simulation:Topology:Shards:0:RuleSet"] = "mvp-open-risk",
            ["Items:NpcLifecycle:InsurancePrice"] = "100",
            ["Items:NpcLifecycle:QuestGrantId"] = "quest.fixture.letter",
            ["Items:NpcLifecycle:QuestItemDefinitionId"] = "fixture.letter",
            ["Items:NpcLifecycle:QuestItemQuantity"] = "1"
        };

        if (includeSecrets)
        {
            settings["ConnectionStrings:Postgres"] =
                "Host=localhost;Port=5432;Database=game;Username=game;Password=test-password";
            settings["ServiceAuthentication:SimulationWorkers:local-simulation-worker-1"] =
                "test-simulation-worker-secret-at-least-32-characters";
            settings["Directory:Secret"] = "the-secret-of-group-1-in-the-settings-tests";
        }

        return settings;
    }
}
