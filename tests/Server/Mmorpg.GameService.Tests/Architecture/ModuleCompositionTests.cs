using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// Every SPI runs inside the caller's transaction. A missing implementation would
// silently skip required work, so the composition requires exactly one, from the
// module that owns the data.
public sealed class ModuleCompositionTests
{
    private static readonly (Type Spi, string ImplementingModule)[] Spis =
    [
        (typeof(IGroupNotes), "Mmorpg.GameService.Placement"),
        (typeof(IGroupPlays), "Mmorpg.GameService.Placement"),
        (typeof(IGroupShards), "Mmorpg.GameService.Placement"),
        (typeof(IGroupCharacters), "Mmorpg.GameService.Characters"),
        (typeof(IGroupMoves), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterLifecycleHandler), "Mmorpg.GameService.Items"),
        (typeof(ICharacterPreviewEquipment), "Mmorpg.GameService.Items"),
        (typeof(ICharacterPresence), "Mmorpg.GameService.Placement"),
        (typeof(ISimulationCharacterStateProvider), "Mmorpg.GameService.Items"),
        (typeof(IShardWorldLocalStateProbe), "Mmorpg.GameService.Items"),
        (typeof(IServedContent), "Mmorpg.GameService.Content"),
        (typeof(IQuestCatalogRevisionProvider), "Mmorpg.GameService.Quests"),
        // Items' quest drop demand and item catalog check, which Quests implements.
        (typeof(IQuestDropDemand), "Mmorpg.GameService.Quests"),
        (typeof(IItemCatalogReferences), "Mmorpg.GameService.Quests")
    ];

    private static readonly (Type Contract, string ImplementingModule)[] Contracts =
    [
        (typeof(ICharacterLocks), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterPreviews), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterWallet), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterProgression), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterSimulationStates), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterAbilityBars), "Mmorpg.GameService.Characters"),
        (typeof(ICharacterActionBars), "Mmorpg.GameService.Characters"),
        (typeof(ISimulationSessionAuthority), "Mmorpg.GameService.Placement"),
        (typeof(ISimulationWorkerAuthority), "Mmorpg.GameService.Placement"),
        (typeof(ISimulationPresence), "Mmorpg.GameService.Placement"),
        (typeof(ICharacterQuestLog), "Mmorpg.GameService.Quests"),
        (typeof(IQuestGatherCredit), "Mmorpg.GameService.Quests")
    ];

    [Fact]
    public void EachSpiAndContractHasExactlyOneImplementationFromItsModule()
    {
        var services = ComposeProductionServices();

        foreach (var (type, module) in Spis.Concat(Contracts))
        {
            var descriptor = Assert.Single(services, descriptor => descriptor.ServiceType == type);
            Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
            Assert.Equal(module, descriptor.ImplementationType?.Assembly.GetName().Name);
        }
    }

    // One client answers for the directory, so it has one pool of connections and one secret.
    [Fact]
    public void TheContractsOfTheDirectoryAreCallsToDirectoryService()
    {
        var services = ComposeProductionServices();
        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<DirectoryClient>();

        Type[] contracts =
        [
            typeof(IAccountDirectory),
            typeof(IAccountLogins),
            typeof(IDirectoryNotes),
            typeof(IDirectoryPlays),
            typeof(IDirectoryShards)
        ];
        Assert.All(contracts, contract =>
        {
            Assert.Single(services, descriptor => descriptor.ServiceType == contract);
            Assert.Same(client, provider.GetRequiredService(contract));
        });
    }

    [Fact]
    public void CompositionRejectsAMissingSpiImplementation()
    {
        var services = ComposeProductionServices();
        services.Remove(services.Single(descriptor =>
            descriptor.ServiceType == typeof(ICharacterLifecycleHandler)));

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceComposition.ValidateSpis(services));

        Assert.Contains(nameof(ICharacterLifecycleHandler), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CompositionRejectsADuplicateSpiImplementation()
    {
        var services = ComposeProductionServices();
        services.Add(services.Single(descriptor =>
            descriptor.ServiceType == typeof(IGroupNotes)));

        var exception = Assert.Throws<InvalidOperationException>(
            () => GameServiceComposition.ValidateSpis(services));

        Assert.Contains(nameof(IGroupNotes), exception.Message, StringComparison.Ordinal);
    }

    private static IServiceCollection ComposeProductionServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGameService(GameServiceTestComposition.CreateConfiguration(
            "Host=localhost;Database=module_composition_test;Username=test;Password=test"));
        return services;
    }
}
