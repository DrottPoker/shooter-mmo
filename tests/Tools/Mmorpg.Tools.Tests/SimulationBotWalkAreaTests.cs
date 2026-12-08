using Mmorpg.Server.Common.Worlds;
using Mmorpg.Testing;
using Mmorpg.Tools.SimulationBotClient;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.Tests;

public sealed class SimulationBotWalkAreaTests
{
    [Fact]
    public void AWalkAreaIsThePlaceTheBotStandsIn()
    {
        var world = TwoPlaceWorld();

        Assert.Equal(
            new SimulationBotWalkArea(-190f, 190f, -190f, 190f),
            SimulationBotWalkArea.Around(world, PlayingTestWorld.Movement, 30f, -12f));
        Assert.Equal(
            new SimulationBotWalkArea(0f, 20f, 1000f, 1014f),
            SimulationBotWalkArea.Around(world, PlayingTestWorld.Movement, 10f, 1007f));
    }

    [Fact]
    public void WithoutAPlaceOrAManifestTheWalkAreaIsTheMovementBounds()
    {
        var movementBounds = new SimulationBotWalkArea(-190f, 190f, -190f, 190f);

        Assert.Equal(
            movementBounds,
            SimulationBotWalkArea.Around(TwoPlaceWorld(), PlayingTestWorld.Movement, 100f, 600f));
        Assert.Equal(
            movementBounds,
            SimulationBotWalkArea.Around(null, PlayingTestWorld.Movement, 10f, 1007f));
    }

    [Fact]
    public void ClampKeepsTheMarginAndFallsToTheMiddleOfANarrowAxis()
    {
        var area = new SimulationBotWalkArea(0f, 20f, 1000f, 1003f);

        Assert.Equal((2f, 1001.5f), area.Clamp(-5d, 1020d, 2d));
        Assert.Equal((18f, 1001.5f), area.Clamp(25d, 990d, 2d));
        Assert.Equal((7f, 1001f), area.Clamp(7d, 1001d, 1d));
    }

    [Fact]
    public void TheActiveBotToolCarriesTheManifestsOfTheWorlds()
    {
        var copied = WorldManifestFileStore.Load("WorldData/Worlds", "development-world-2");
        var authored = WorldManifestFileStore.Load(
            Path.Combine(RepositoryPaths.Root, "content", "worlds"),
            "development-world-2");

        Assert.Equal(
            authored.places.Select(place => (place.id, place.bounds.minimumZ, place.bounds.maximumZ)),
            copied.places.Select(place => (place.id, place.bounds.minimumZ, place.bounds.maximumZ)));
    }

    // A surface and one underground place north of it, with an empty strip between them, the way
    // a World's manifest lays them out.
    public static WorldManifestDocument TwoPlaceWorld()
    {
        return new WorldManifestDocument
        {
            formatVersion = WorldManifestFormat.Version,
            worldId = "development-world-2",
            bounds = Bounds(-190f, 190f, -190f, 1014f),
            undergroundStartZ = 1000f,
            places =
            [
                new WorldPlaceDocument
                {
                    id = "surface",
                    kind = WorldPlaceKinds.Surface,
                    bounds = Bounds(-190f, 190f, -190f, 190f)
                },
                new WorldPlaceDocument
                {
                    id = "keep-cellar-upper",
                    kind = WorldPlaceKinds.Underground,
                    bounds = Bounds(0f, 20f, 1000f, 1014f)
                }
            ]
        };
    }

    private static WorldBoundsDocument Bounds(float minimumX, float maximumX, float minimumZ, float maximumZ)
    {
        return new WorldBoundsDocument
        {
            minimumX = minimumX,
            maximumX = maximumX,
            minimumZ = minimumZ,
            maximumZ = maximumZ
        };
    }
}
