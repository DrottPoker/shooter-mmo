using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Operators.Persistence;
using Mmorpg.GameService.Operators.Transactions.Handlers;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Platform.Security;

namespace Mmorpg.GameService.Operators;

// Operators: what the people who run the game see of a character and order for it, such as gold,
// experience, a level, or items. An order is an item command of Items' transaction kernel, and it
// reaches a character in the World through the worker that simulates it. What they do to an account
// belongs to the directory.
public sealed class OperatorsModule : IGameServiceModule
{
    public string Name => "Operators";

    public IReadOnlyList<DatabaseMigration> Migrations => OperatorsSchemaMigrations.All;

    public IReadOnlyList<string> MeterNames { get; } = [];

    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOperatorAuthentication();
        services.AddSingleton<OperatorOrders>();
        services.AddSingleton<ISimulationCharacterOrders>(provider => provider.GetRequiredService<OperatorOrders>());
        services.AddScoped<OperatorOrderExecution>();
        services.AddScoped<OperatorOrderService>();
        services.AddSingleton<OperatorCharacters>();
        services.AddSingleton<IItemCommandSource, OperatorCommandSource>();
        services.AddHostedService<OperatorOrderHostedService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapOperatorEndpoints();
    }
}
