using System.Diagnostics.Metrics;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.DirectoryService;
using Mmorpg.GameService;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.PasswordHashing;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Audit;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Retention;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Server.Telemetry;
using Mmorpg.Testing;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace Mmorpg.GameService.Tests;

public sealed class GameServiceTelemetryTests
{
    [Fact]
    public void EveryMeterIsDeclaredByTheModuleThatCreatesIt()
    {
        var configuration = TestConfiguration();
        // Platform is no module; it declares its meters in PlatformMeters.
        var declaredByAssembly = GameServiceComposition.CreateModules(configuration)
            .ToDictionary(module => module.GetType().Assembly, module => module.MeterNames);
        declaredByAssembly[GameServiceAssemblies.Platform] = PlatformMeters.Names;
        var meterOwners = GameServiceAssemblies.All
            .Except([GameServiceAssemblies.Accounts])
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(field => field.FieldType == typeof(Meter)))
            .ToArray();

        Assert.NotEmpty(meterOwners);
        foreach (var owner in meterOwners)
        {
            var meterName = owner.GetField("MeterName", BindingFlags.Public | BindingFlags.Static);
            Assert.True(
                meterName is { IsLiteral: true },
                $"{owner.FullName} must publish its meter name as a public const MeterName.");
            Assert.True(
                declaredByAssembly.TryGetValue(owner.Assembly, out var declared),
                $"{owner.FullName} creates a meter outside a module, so the host never exports it.");
            Assert.Contains((string)meterName!.GetRawConstantValue()!, declared);
        }

        Assert.Equal(
            meterOwners.Length + 2,
            GameServiceTelemetry.MeterNames(configuration).Count);
        Assert.Contains(ServiceEndpointPool.MeterName, GameServiceTelemetry.MeterNames(configuration));
        Assert.Contains(
            ServiceTelemetry.NpgsqlInstrumentationName,
            GameServiceTelemetry.MeterNames(configuration));
    }

    // Every alert and dashboard that tells the groups apart rests on this attribute.
    [Fact]
    public async Task EverythingThatGameServiceSendsNamesItsShardGroup()
    {
        var builder = WebApplication.CreateBuilder();
        var configuration = TestConfiguration();
        builder.AddGameServiceTelemetry(configuration with
        {
            Placement = configuration.Placement with { ShardGroupId = "group-7" },
            Telemetry = configuration.Telemetry with { OtlpEndpoint = new Uri("http://127.0.0.1:1") }
        });
        await using var application = builder.Build();

        var attributes = application.Services.GetRequiredService<MeterProvider>().GetResource().Attributes;

        Assert.Equal("group-7", Assert.Single(attributes, attribute => attribute.Key == "mmorpg.shard_group.id").Value);
        Assert.Contains(
            "- mmorpg.shard_group.id",
            File.ReadAllText(Path.Combine(RepositoryPaths.Root, "observability", "prometheus", "prometheus.yml")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void DashboardsAndAlertsReferenceOnlyPublishedGameServiceMetrics()
    {
        // The metrics of accounts have the name of GameService, and DirectoryService publishes them.
        var meterNames = GameServiceTelemetry.MeterNames(TestConfiguration())
            .Union(DirectoryServiceTelemetry.MeterNames(DirectoryTestService.Load(DirectoryTestService.Settings())))
            .ToArray();
        var published = new HashSet<string>(StringComparer.Ordinal);
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, _) =>
            {
                if (instrument.Meter.Name.StartsWith(
                        ServerTelemetry.ProjectInstrumentationPrefix,
                        StringComparison.Ordinal)
                    && meterNames.Contains(instrument.Meter.Name))
                {
                    lock (published)
                    {
                        published.UnionWith(ObservabilityAssets.PrometheusNames(instrument));
                    }
                }
            }
        };
        listener.Start();
        using var redisMetrics = new RedisAccelerationMetrics();
        using var passwordHashingMetrics = new PasswordHashingMetrics();
        using var shardGroupMetrics = new ShardGroupMetrics();
        using var itemMetrics = new ItemOperationsMetrics();
        using var placementMetrics = new PlacementMetrics();
        using var retentionMetrics = new RetentionMetrics();
        using var auditMetrics = new AuditMetrics();

        var referenced = ObservabilityAssets.ReferencedMetricNames("game_service_");

        Assert.NotEmpty(referenced);
        string[] unknown;
        lock (published)
        {
            unknown = referenced.Where(name => !published.Contains(name)).ToArray();
        }

        Assert.Equal([], unknown);
    }

    private static GameServiceConfiguration TestConfiguration()
    {
        return GameServiceTestComposition.CreateConfiguration(
            "Host=localhost;Database=telemetry_test;Username=test;Password=test");
    }
}
