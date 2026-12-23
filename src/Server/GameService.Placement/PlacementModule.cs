using Microsoft.AspNetCore.Authentication;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Placement.Persistence;
using Mmorpg.GameService.Placement.Retention;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Placement;

// Placement: topology, the worker registry, Shard placement, join tickets, simulation
// session leases, and Development simulation bots.
public sealed class PlacementModule(PlacementModuleOptions options) : IGameServiceModule
{
    public string Name => "Placement";

    public IReadOnlyList<DatabaseMigration> Migrations => PlacementSchemaMigrations.All;

    public IReadOnlyList<string> MeterNames { get; } = [PlacementMetrics.MeterName];

    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(provider => new SocialServiceKey(
            provider.GetRequiredService<IConfiguration>()[SocialServiceKey.Setting],
            provider.GetRequiredService<IHostEnvironment>().IsDevelopment(),
            TimeProvider.System, Directory.GetCurrentDirectory(), AppContext.BaseDirectory));
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SocialAuthenticationHandler>(
            SocialAuthenticationHandler.Policy, _ => { });
        services.AddAuthorizationBuilder().AddPolicy(SocialAuthenticationHandler.Policy, policy =>
            policy.AddAuthenticationSchemes(SocialAuthenticationHandler.Policy).RequireAuthenticatedUser());
        services.AddSingleton(options);
        services.AddSingleton(options.Worlds);
        services.AddSingleton(options.DevelopmentSimulationBots);
        services.AddSingleton(options.WorkerLeasePolicy);
        services.AddSingleton<IAccountSessionLifecycleHandler, SimulationAccountSessionLifecycleHandler>();
        services.AddSingleton<IChatMuteHandler, SimulationChatMuteHandler>();
        services.AddSingleton<IAccountSessionReferences, SimulationAccountSessionReferences>();
        // Join tickets go first in a pass: a session waits for the tickets that name it.
        services.AddSingleton<IRetentionTask, JoinTicketRetentionTask>();
        services.AddSingleton<IRetentionTask, SimulationSessionRetentionTask>();
        services.AddSingleton<IRetentionTask, SimulationAssignmentRetentionTask>();
        services.AddSingleton<ISimulationSessionAuthority, SimulationSessionAuthority>();
        services.AddSingleton<ISimulationWorkerAuthority, SimulationWorkerAuthority>();
        services.AddSingleton<ISimulationPresence, SimulationPresence>();
        services.AddSingleton<DevelopmentSimulationBotAuthority>();
        services.AddSingleton<SimulationTopologySeeder>();
        services.AddSingleton<IDatabaseSeeder>(provider => provider.GetRequiredService<SimulationTopologySeeder>());
        services.AddSingleton<IRunningCatalogCheck, WorkerAbilityCatalogCheck>();
        services.AddSingleton<PlacementMetrics>();
        services.AddScoped<ShardService>();
        services.AddScoped<SimulationSessionService>();
        services.AddScoped<SimulationSessionComparisonService>();
        services.AddScoped<SimulationSessionChangeFeed>();
        services.AddScoped<SimulationAppearanceService>();
        services.AddScoped<SimulationAbilityBarService>();
        services.AddScoped<SimulationActionBarService>();
        services.AddScoped<SimulationWorkerRegistryService>();
        services.AddScoped<DevelopmentSimulationBotPlacementService>();
        services.AddScoped<DevelopmentSimulationBotTicketService>();
        services.AddHostedService<PlacementMetricsReporterService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapSimulationEndpoints();
        endpoints.MapSocialEndpoints();
        endpoints.MapDevelopmentSimulationBotEndpoints(options.DevelopmentSimulationBots);
    }
}
