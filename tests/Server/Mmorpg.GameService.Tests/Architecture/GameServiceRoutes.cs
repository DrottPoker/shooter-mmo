using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Mmorpg.GameService;
using Mmorpg.GameService.Config;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// The routes that the host maps when every optional route is on. Nothing connects anywhere.
internal static class GameServiceRoutes
{
    public static async Task<IReadOnlyList<RouteEndpoint>> LoadAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.Configuration.AddInMemoryCollection(Settings());
        var configuration = GameServiceConfiguration.Load(builder.Configuration, builder.Environment);
        builder.Services.AddGameService(configuration);
        await using var app = builder.Build();
        app.MapGameService(configuration);

        return ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();
    }

    private static Dictionary<string, string?> Settings()
    {
        return new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] =
                "Host=localhost;Port=5432;Database=route_snapshot_test;Username=test;Password=test",
            ["ConnectionStrings:Redis"] = "localhost:6379",
            ["HealthChecks:TimeoutMilliseconds"] = "1000",
            ["Database:RunMigrationsOnStartup"] = "false",
            ["Database:MaximumPoolSize"] = "8",
            ["Auth:SessionIdleLifetimeDays"] = "14",
            ["Auth:SessionMaximumLifetimeDays"] = "90",
            ["Game:MaxCharactersPerAccount"] = "5",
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
            ["RateLimiting:Authentication:PermitLimit"] = "5",
            ["RateLimiting:Authentication:WindowSeconds"] = "60",
            ["ServiceAuthentication:SimulationWorkers:local-simulation-worker-1"] =
                "test-simulation-worker-secret-at-least-32-characters",
            ["WorldData:WorldsPath"] = RepositoryPaths.Worlds,
            ["Items:NpcLifecycle:InsurancePrice"] = "100",
            ["Items:NpcLifecycle:QuestGrantId"] = "quest.fixture.letter",
            ["Items:NpcLifecycle:QuestItemDefinitionId"] = "fixture.letter",
            ["Items:NpcLifecycle:QuestItemQuantity"] = "1",
            ["DevelopmentSimulationBots:Enabled"] = "true",
            ["ACTIVE_SIMULATION_BOTS_SECRET"] = "test-active-simulation-bots-secret-at-least-32-characters",
            ["StackStressFixtures:Enabled"] = "true",
            ["StackStressFixtures:InventoryDefinitionId"] = "fixture.potion",
            ["StackStressFixtures:LootDefinitionId"] = "fixture.ore",
            ["STACK_STRESS_FIXTURE_SECRET"] = "test-stack-stress-fixture-secret-at-least-32-characters"
        };
    }
}
