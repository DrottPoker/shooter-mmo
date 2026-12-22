using Mmorpg.GameProtocol;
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
    public void AHomeKeepsTheWalksAroundItInsideTheArea()
    {
        var area = new SimulationBotWalkArea(-190f, 190f, -190f, 190f);

        Assert.Equal(new SimulationBotWalkArea(-40f, 40f, -48f, 32f), area.Near(0f, -8f, 40f));
        Assert.Equal(new SimulationBotWalkArea(140f, 190f, -190f, -140f), area.Near(180f, -180f, 40f));
        Assert.Equal(area, area.Near(10f, 1007f, 40f));
    }

    [Fact]
    public void AWalkPassesAPortalOnlyWhereItCanBeEntered()
    {
        var world = WorldManifestFileStore.Load("WorldData/Worlds", "development-world-2");
        // The hatch of the root cellar in the town, and the end of its back way that nobody can enter.
        var hatch = world.transitions.Single(transition => transition.id == "town-root-cellar-hatch").ends[1].volume;
        var (x, z) = ((hatch.minimumX + hatch.maximumX) / 2f, (hatch.minimumZ + hatch.maximumZ) / 2f);
        bool Passes(float fromX, float fromZ, params (float X, float Z)[] way) => SimulationBotWalkArea.PassesPortal(
            world,
            new SimulationBotPosition(fromX, 0f, fromZ),
            [.. way.Select(point => new RealtimeMovementPathWaypoint(point.X, 0f, point.Z))]);

        Assert.True(Passes(x, z + 10f, (x, z)));
        Assert.True(Passes(x, z + 10f, (x, z - 10f)));
        Assert.True(Passes(x - 6f, z + 6f, (x - 6f, z), (x + 6f, z)));
        Assert.True(Passes(x - 6f, hatch.maximumZ + 0.9f, (x + 6f, hatch.maximumZ + 0.9f)));
        Assert.False(Passes(x - 6f, hatch.maximumZ + 1.1f, (x + 6f, hatch.maximumZ + 1.1f)));
        Assert.False(Passes(x, z + 10f, (x, hatch.maximumZ + 1.5f)));
        Assert.False(Passes(-41f, -18f, (-41f, -26f)));
        Assert.False(SimulationBotWalkArea.PassesPortal(null, default, [new RealtimeMovementPathWaypoint(x, 0f, z)]));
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
