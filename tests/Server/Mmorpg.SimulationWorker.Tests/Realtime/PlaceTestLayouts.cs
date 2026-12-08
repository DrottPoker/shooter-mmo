using Mmorpg.SimulationWorker.Config;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Places and transitions on the 30 m flat ground of the harness World, whose movement bounds
// reach 14 m from the origin and whose spawn is (0, 0, -1). The test World is too small for an
// underground place, so the transitions join surface places: most join the one surface place to
// itself, which the manifest allows and the worker treats as any other transition, and the gate
// joins two surface places side by side.
internal static class PlaceTestLayouts
{
    public const string StairsId = "test-stairs";
    public const string BrokenId = "test-broken";
    public const string DoorId = "test-door";
    public const string GateId = "test-gate";
    public const string OneWayId = "test-one-way";

    // Stepping into the box around (9, -9) arrives at (-6, 0, 9) facing 90 degrees; stepping into
    // the box around (-9, 9) arrives at (6, 0, -9) facing 180 degrees.
    public static WorldTransitionDocument Stairs => Transition(
        StairsId,
        End(8f, 10f, -10f, -8f, arrivalX: 6f, arrivalY: 0f, arrivalZ: -9f, yaw: 180f),
        End(-10f, -8f, 8f, 10f, arrivalX: -6f, arrivalY: 0f, arrivalZ: 9f, yaw: 90f));

    // Stepping into the box around (9, 9) would arrive 10 m above the ground, where nobody stands.
    public static WorldTransitionDocument Broken => Transition(
        BrokenId,
        End(8f, 10f, 8f, 10f, arrivalX: 6f, arrivalY: 0f, arrivalZ: 9f, yaw: 0f),
        End(-10f, -8f, -10f, -8f, arrivalX: -6f, arrivalY: 10f, arrivalZ: -9f, yaw: 0f));

    // Stepping into the box around (2, -2), next to the city services NPC at (2.5, 0, -1), arrives
    // at (-9, 0, 10).
    public static WorldTransitionDocument Door => Transition(
        DoorId,
        End(1.5f, 2.5f, -2.5f, -1.5f, arrivalX: 0f, arrivalY: 0f, arrivalZ: -4f, yaw: 0f),
        End(-12f, -11f, 10f, 11f, arrivalX: -9f, arrivalY: 0f, arrivalZ: 10f, yaw: 0f));

    // Stepping into the box around (9, -9) arrives at (-6, 0, 9) facing 90 degrees. The other end
    // is arrival only: it has no volume, so nothing leads back, and the all-zero volume that its
    // document keeps would hold the point (0, 0, 0) if it counted.
    public static WorldTransitionDocument OneWay => Transition(
        OneWayId,
        End(8f, 10f, -10f, -8f, arrivalX: 6f, arrivalY: 0f, arrivalZ: -9f, yaw: 180f),
        ArrivalOnlyEnd(arrivalX: -6f, arrivalY: 0f, arrivalZ: 9f, yaw: 90f));

    // One surface place from the west edge of the World to placeMaximumX, with the transitions.
    public static WorldPlaceLayout Surface(float placeMaximumX, params WorldTransitionDocument[] transitions)
    {
        return WorldPlaceLayout.FromManifest(new WorldManifestDocument
        {
            formatVersion = WorldManifestFormat.Version,
            worldId = RealtimeServerHarness.WorldId,
            displayName = "Place Test World",
            clientSceneName = "PlaceTestWorld",
            groundHeight = 0f,
            bounds = Bounds(-14f, 14f),
            undergroundStartZ = 1000f,
            places =
            [
                new WorldPlaceDocument
                {
                    id = "surface",
                    kind = WorldPlaceKinds.Surface,
                    bounds = Bounds(-14f, placeMaximumX)
                }
            ],
            transitions = transitions,
            spawn = new WorldSpawnDocument { x = 0f, y = 0f, z = -1f, yawDegrees = 0f }
        });
    }

    public static WorldPlaceLayout Surface(params WorldTransitionDocument[] transitions)
    {
        return Surface(14f, transitions);
    }

    // The stairs between the two places of WestAndEast: stepping into the box around (9, -9) in
    // the east arrives at (-6, 0, 9) in the west, and stepping into the box around (-9, 9) in the
    // west arrives at (6, 0, -9) in the east.
    public static WorldTransitionDocument Gate => Transition(
        GateId,
        End(8f, 10f, -10f, -8f, arrivalX: 6f, arrivalY: 0f, arrivalZ: -9f, yaw: 180f, placeId: "east"),
        End(-10f, -8f, 8f, 10f, arrivalX: -6f, arrivalY: 0f, arrivalZ: 9f, yaw: 90f, placeId: "west"));

    // Two surface places: the west one up to x = 1, which holds the spawn, and the east one from
    // x = 2, with the transitions.
    public static WorldPlaceLayout WestAndEast(params WorldTransitionDocument[] transitions)
    {
        return WorldPlaceLayout.FromManifest(new WorldManifestDocument
        {
            formatVersion = WorldManifestFormat.Version,
            worldId = RealtimeServerHarness.WorldId,
            displayName = "Place Test World",
            clientSceneName = "PlaceTestWorld",
            groundHeight = 0f,
            bounds = Bounds(-14f, 14f),
            undergroundStartZ = 1000f,
            places =
            [
                new WorldPlaceDocument { id = "west", kind = WorldPlaceKinds.Surface, bounds = Bounds(-14f, 1f) },
                new WorldPlaceDocument { id = "east", kind = WorldPlaceKinds.Surface, bounds = Bounds(2f, 14f) }
            ],
            transitions = transitions,
            spawn = new WorldSpawnDocument { x = 0f, y = 0f, z = -1f, yawDegrees = 0f }
        });
    }

    private static WorldBoundsDocument Bounds(float minimumX, float maximumX)
    {
        return new WorldBoundsDocument { minimumX = minimumX, maximumX = maximumX, minimumZ = -14f, maximumZ = 14f };
    }

    private static WorldTransitionDocument Transition(string id, WorldTransitionEndDocument first, WorldTransitionEndDocument second)
    {
        return new WorldTransitionDocument { id = id, ends = [first, second] };
    }

    // A volume from 1 m below to 2 m above the ground over the given box.
    private static WorldTransitionEndDocument End(
        float minimumX,
        float maximumX,
        float minimumZ,
        float maximumZ,
        float arrivalX,
        float arrivalY,
        float arrivalZ,
        float yaw,
        string placeId = "surface")
    {
        return new WorldTransitionEndDocument
        {
            placeId = placeId,
            volume = new WorldVolumeDocument
            {
                minimumX = minimumX,
                maximumX = maximumX,
                minimumY = -1f,
                maximumY = 2f,
                minimumZ = minimumZ,
                maximumZ = maximumZ
            },
            arrival = new WorldArrivalDocument { x = arrivalX, y = arrivalY, z = arrivalZ, yawDegrees = yaw }
        };
    }

    // An end on the surface that a character only arrives at, without a volume.
    private static WorldTransitionEndDocument ArrivalOnlyEnd(float arrivalX, float arrivalY, float arrivalZ, float yaw)
    {
        return new WorldTransitionEndDocument
        {
            placeId = "surface",
            arrivalOnly = true,
            arrival = new WorldArrivalDocument { x = arrivalX, y = arrivalY, z = arrivalZ, yawDegrees = yaw }
        };
    }
}
