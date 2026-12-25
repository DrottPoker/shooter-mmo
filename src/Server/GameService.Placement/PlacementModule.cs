using Microsoft.AspNetCore.Authentication;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Placement.Persistence;
using Mmorpg.GameService.Placement.Retention;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Placement;

// Placement: topology, the worker registry with the workers' authentication, Shard placement, join
// tickets, simulation session leases, the group's copies of the accounts that play there, and
// Development simulation bots.
public sealed class PlacementModule(PlacementModuleOptions options) : IGameServiceModule
{
    public string Name => "Placement";

    public IReadOnlyList<DatabaseMigration> Migrations => PlacementSchemaMigrations.All;

    public IReadOnlyList<string> MeterNames { get; } = [PlacementMetrics.MeterName];

    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, SimulationWorkerAuthenticationHandler>(
            AuthenticationConstants.SimulationWorkerScheme, _ => { });
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, GroupLoginAuthenticationHandler>(
            AuthenticationConstants.GroupAccountSessionScheme, _ => { });
        services.AddAuthorizationBuilder()
            .AddPolicy(AuthenticationConstants.SimulationWorkerPolicy, policy =>
                policy.AddAuthenticationSchemes(AuthenticationConstants.SimulationWorkerScheme).RequireAuthenticatedUser())
            .AddPolicy(AuthenticationConstants.GroupAccountSessionPolicy, policy =>
                policy.AddAuthenticationSchemes(AuthenticationConstants.GroupAccountSessionScheme).RequireAuthenticatedUser());
        services.AddSingleton<RecentLogins>();
        services.AddScoped<GroupLogins>();
        services.AddSingleton(options.SimulationWorkerCredentials);
        services.AddSingleton(options);
        services.AddSingleton(options.Worlds);
        services.AddSingleton(new OwnShardGroup(options.ShardGroupId));
        services.AddSingleton(options.DevelopmentSimulationBots);
        services.AddSingleton(options.WorkerLeasePolicy);
        services.AddSingleton<IGroupNotes, SimulationAccountNotes>();
        services.AddSingleton<DirectoryNoteInbox>();
        services.AddSingleton<IGroupPlays, SimulationPlays>();
        services.AddSingleton<IGroupShards, SimulationShards>();
        services.AddSingleton<SimulationPlaySignal>();
        services.AddSingleton<SimulationPlayReporter>();
        services.AddSingleton<SimulationAccounts>();
        // Join tickets go first in a pass: a session waits for the tickets that name it.
        services.AddSingleton<IRetentionTask, JoinTicketRetentionTask>();
        services.AddSingleton<IRetentionTask, SimulationSessionRetentionTask>();
        services.AddSingleton<IRetentionTask, SimulationAssignmentRetentionTask>();
        services.AddSingleton<IRetentionTask, EndedLoginRetentionTask>();
        services.AddSingleton<IRetentionTask, SimulationPlayRetentionTask>();
        services.AddSingleton<ISimulationSessionAuthority, SimulationSessionAuthority>();
        services.AddSingleton<ISimulationWorkerAuthority, SimulationWorkerAuthority>();
        services.AddSingleton<ISimulationPresence, SimulationPresence>();
        services.AddSingleton<ICharacterPresence, CharacterPresence>();
        services.AddSingleton<DevelopmentSimulationBotAuthority>();
        services.AddSingleton<OwnGroupDatabase>();
        services.AddSingleton<IDatabaseOwnerCheck>(provider => provider.GetRequiredService<OwnGroupDatabase>());
        services.AddSingleton<IDatabaseSeeder>(provider => provider.GetRequiredService<OwnGroupDatabase>());
        services.AddSingleton<SimulationTopologySeeder>();
        services.AddSingleton<IDatabaseSeeder>(provider => provider.GetRequiredService<SimulationTopologySeeder>());
        services.AddSingleton<IRunningCatalogCheck, WorkerAbilityCatalogCheck>();
        services.AddSingleton<PlacementMetrics>();
        services.AddScoped<ShardService>();
        services.AddScoped<ShardReporter>();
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
        services.AddHostedService<DirectoryNoteHostedService>();
        services.AddHostedService<SimulationPlayHostedService>();
        services.AddHostedService<ShardReportHostedService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapSimulationEndpoints();
        endpoints.MapDevelopmentSimulationBotEndpoints(options.DevelopmentSimulationBots);
    }
}
