using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Shared.Tests;

public sealed class WorldActorPlacesTests
{
    public static TheoryData<string> CheckedInWorldIds => new(WorldActorTestData.CheckedInWorldIds());

    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void EveryActorOfTheCheckedInWorldsStandsAndPatrolsInOnePlace(string worldId)
    {
        var spawns = WorldActorTestData.CompileWorld(worldId).Spawns;

        WorldActorPlaces.Validate(spawns, WorldActorContent.LoadManifest(RepositoryPaths.Content, worldId));
    }

    [Fact]
    public void ActorsThatStandAndPatrolInOnePlaceAreAccepted()
    {
        var spawns = Spawns(
            Instance("wolf-camp:0000", "mob.feral_wolf", -50f, 0f, "cellar-loop"),
            Instance("guard-post:0000", "npc.guard", -50f, 0f, patrolPathId: null),
            Instance("cellar-rat:0000", "mob.rat", 50f, 950f, "cellar-round"));
        spawns.PatrolPaths =
        [
            Patrol("cellar-loop", (-60f, -10f), (-10f, 10f)),
            Patrol("cellar-round", (40f, 940f), (60f, 960f))
        ];

        WorldActorPlaces.Validate(spawns, Manifest());
    }

    [Fact]
    public void AnActorOutsideEveryPlaceIsRejectedByName()
    {
        var spawns = Spawns(
            Instance("wolf-camp:0000", "mob.feral_wolf", -50f, 0f, patrolPathId: null),
            Instance("stray-wolf:0000", "mob.feral_wolf", 50f, 0f, patrolPathId: null));

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorPlaces.Validate(spawns, Manifest()));

        Assert.Equal(
            ["actor mob.feral_wolf at spawn stray-wolf:0000 stands at (50, 0), which lies in no place of World 'test-world'."],
            exception.Errors);
    }

    [Fact]
    public void APatrolPointInAnotherPlaceThanTheSpawnOrInNoPlaceIsRejectedByName()
    {
        var spawns = Spawns(Instance("wolf-camp:0000", "mob.feral_wolf", -50f, 0f, "wolf-path"));
        spawns.PatrolPaths = [Patrol("wolf-path", (-60f, 0f), (50f, 950f), (50f, 0f))];

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorPlaces.Validate(spawns, Manifest()));

        Assert.Equal(
            [
                "actor mob.feral_wolf at spawn wolf-camp:0000 stands in place 'surface' but patrols through point 1 of patrol wolf-path at (50, 950) in place 'cellar'.",
                "actor mob.feral_wolf at spawn wolf-camp:0000 patrols through point 2 of patrol wolf-path at (50, 0), which lies in no place of World 'test-world'."
            ],
            exception.Errors);
    }

    [Fact]
    public void SpawnsOfAnotherWorldAreRejected()
    {
        var spawns = Spawns(Instance("wolf-camp:0000", "mob.feral_wolf", -50f, 0f, patrolPathId: null));
        spawns.WorldId = "other-world";

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorPlaces.Validate(spawns, Manifest()));

        Assert.Contains("other-world", Assert.Single(exception.Errors), StringComparison.Ordinal);
    }

    // A surface west of x = 0 and a cellar in the underground area. The east half of the surface
    // area lies in no place.
    private static WorldManifestDocument Manifest()
    {
        var manifest = new WorldManifestDocument
        {
            formatVersion = WorldManifestFormat.Version,
            worldId = "test-world",
            displayName = "Test World",
            clientSceneName = "TestWorld",
            bounds = Bounds(-100f, 100f, -100f, 1000f),
            undergroundStartZ = 900f,
            places =
            [
                new WorldPlaceDocument
                {
                    id = "surface",
                    kind = WorldPlaceKinds.Surface,
                    bounds = Bounds(-100f, 0f, -100f, 100f)
                },
                new WorldPlaceDocument
                {
                    id = "cellar",
                    kind = WorldPlaceKinds.Underground,
                    bounds = Bounds(0f, 100f, 900f, 1000f)
                }
            ],
            spawn = new WorldSpawnDocument { x = -50f, z = -50f }
        };
        WorldManifestValidator.Validate(manifest);
        return manifest;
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

    private static WorldActorSpawnRuntimeDocument Spawns(params WorldActorSpawnInstanceDefinition[] instances)
    {
        return new WorldActorSpawnRuntimeDocument
        {
            FormatVersion = WorldActorDataFormat.Version,
            CatalogId = "core",
            WorldId = "test-world",
            SpawnSources = [],
            SpawnInstances = instances,
            PatrolPaths = []
        };
    }

    private static WorldActorSpawnInstanceDefinition Instance(
        string id,
        string actorId,
        float x,
        float z,
        string? patrolPathId)
    {
        return new WorldActorSpawnInstanceDefinition
        {
            Id = id,
            SpawnDefinitionId = id.Split(':')[0],
            ActorId = actorId,
            X = x,
            Z = z,
            PatrolPathId = patrolPathId!
        };
    }

    private static WorldActorPatrolPathDefinition Patrol(string id, params (float X, float Z)[] points)
    {
        return new WorldActorPatrolPathDefinition
        {
            Id = id,
            Points = [.. points.Select(point => new WorldActorPatrolPointDefinition { X = point.X, Z = point.Z })]
        };
    }
}
