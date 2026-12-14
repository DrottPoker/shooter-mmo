using Mmorpg.SimulationWorker.Combat;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests;

// The worker runs every ability of the checked-in ability catalog, so no ability that content
// adds is refused as one of a later slice without this test failing first.
public sealed class SupportedAbilitiesTests
{
    [Fact]
    public void TheWorkerSupportsEveryAbilityOfTheCatalog()
    {
        var catalog = AbilityCatalogTestData.Compile();

        Assert.NotEmpty(catalog.Abilities);
        Assert.All(
            catalog.Abilities,
            ability => Assert.True(SupportedAbilities.IsSupported(ability), $"The worker cannot run {ability.Id}."));
    }
}
