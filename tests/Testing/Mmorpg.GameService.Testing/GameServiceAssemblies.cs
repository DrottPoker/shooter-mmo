using System.Reflection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Economy;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Operators;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Quests;

namespace Mmorpg.GameService.Testing;

// The GameService host and module assemblies, in dependency order.
internal static class GameServiceAssemblies
{
    public static Assembly Platform { get; } = typeof(IGameServiceModule).Assembly;

    // What the directory and the Shard Group know of each other.
    public static Assembly AccountsContracts { get; } = typeof(IAccountDirectory).Assembly;

    // How they reach each other as two services.
    public static Assembly AccountsCalls { get; } = typeof(ServiceCalls).Assembly;

    public static Assembly Accounts { get; } = typeof(AccountsModule).Assembly;

    public static Assembly Characters { get; } = typeof(CharactersModule).Assembly;

    public static Assembly Placement { get; } = typeof(PlacementModule).Assembly;

    public static Assembly Items { get; } = typeof(ItemsModule).Assembly;

    public static Assembly Quests { get; } = typeof(QuestsModule).Assembly;

    public static Assembly Economy { get; } = typeof(EconomyModule).Assembly;

    public static Assembly Operators { get; } = typeof(OperatorsModule).Assembly;

    public static Assembly Content { get; } = typeof(ContentModule).Assembly;

    public static Assembly Host { get; } = typeof(Mmorpg.GameService.Database.GameServiceSchema).Assembly;

    public static IReadOnlyList<Assembly> All { get; } =
        [Platform, AccountsContracts, AccountsCalls, Accounts, Characters, Placement, Items, Quests, Economy, Operators, Content, Host];
}
