using Mmorpg.Server.Common.Worlds;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class WorldActorLoaderTests
{
    public static TheoryData<string> CheckedInWorldIds => new(WorldActorTestData.CheckedInWorldIds());

    [Fact]
    public void RuntimeStructuralTamperingFailsStartupValidation()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Catalog.Actors[0].Level++;

        Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.ValidateRuntime(runtime));
        Assert.Throws<InvalidDataException>(
            () => WorldActorLoader.Validate(
                runtime,
                runtime.Spawns.WorldId,
                WorldPlaceLayout.Unrestricted));
    }

    // The worker checks the spawns against the places of the World it runs.
    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void TheCheckedInCatalogAndSpawnsLoadTogether(string worldId)
    {
        var runtime = WorldActorLoader.Load(
            ContentLayout.GeneratedActorCatalogPath(RepositoryPaths.Generated),
            ContentLayout.GeneratedWorldActorSpawnsPath(RepositoryPaths.Generated, worldId),
            worldId,
            WorldPlaceLayout.FromManifest(WorldManifestFileStore.Load(RepositoryPaths.Worlds, worldId)));

        Assert.Equal(WorldActorTestData.CompileCatalog().Revision, runtime.Catalog.Revision);
        Assert.Equal(worldId, runtime.Spawns.WorldId);
    }

    // A spawn file compiled for other places of the World, such as before its world.json
    // changed, stops the worker at start and names the actor.
    [Fact]
    public void ALoaderRefusesAnActorOutsideThePlacesOfTheWorld()
    {
        var runtime = WorldActorTestData.CompileWorld(WorldActorTestData.FixtureWorldId);
        var manifest = WorldManifestFileStore.Load(RepositoryPaths.Worlds, WorldActorTestData.FixtureWorldId);
        var spawn = manifest.spawn;
        manifest.places[0].bounds = new WorldBoundsDocument
        {
            minimumX = spawn.x - 1f,
            maximumX = spawn.x + 1f,
            minimumZ = spawn.z - 1f,
            maximumZ = spawn.z + 1f
        };

        var exception = Assert.Throws<InvalidDataException>(
            () => LoadFromFiles(runtime, WorldPlaceLayout.FromManifest(manifest)));

        Assert.Contains(
            "World actor runtime data does not fit the places of the configured World",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "which lies in no place of World '" + WorldActorTestData.FixtureWorldId + "'",
            exception.Message,
            StringComparison.Ordinal);
    }

    // The two files are compiled together but deployed apart, so a spawn file compiled against
    // another catalog must stop the worker.
    [Fact]
    public void ALoaderRefusesSpawnsOfAnotherCatalog()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Spawns.CatalogId = "other";
        WorldActorCompiler.StampSpawns(runtime.Spawns);

        var exception = Assert.Throws<InvalidDataException>(() => LoadFromFiles(runtime));

        Assert.Contains(
            "runtime spawn catalogId 'other' does not match actor catalog 'core'",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ALoaderRefusesSpawnsOfAnActorTheCatalogLacks()
    {
        var runtime = WorldActorTestData.Compile();
        var source = runtime.Spawns.SpawnSources.First(value => value.ActorId == "mob.feral_wolf");
        source.ActorId = "mob.missing";
        foreach (var instance in runtime.Spawns.SpawnInstances.Where(value => value.SpawnDefinitionId == source.Id))
        {
            instance.ActorId = "mob.missing";
        }

        WorldActorCompiler.StampSpawns(runtime.Spawns);
        WorldActorCompiler.ValidateRuntime(runtime.Spawns);

        var exception = Assert.Throws<InvalidDataException>(() => LoadFromFiles(runtime));

        Assert.Contains("references missing id 'mob.missing'", exception.Message, StringComparison.Ordinal);
    }

    private static WorldActorRuntime LoadFromFiles(WorldActorRuntime runtime)
    {
        return LoadFromFiles(runtime, WorldPlaceLayout.Unrestricted);
    }

    private static WorldActorRuntime LoadFromFiles(WorldActorRuntime runtime, WorldPlaceLayout places)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Mmorpg.WorldActorLoaderTests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var catalogPath = Path.Combine(directory, ContentLayout.ActorCatalogFileName);
            var spawnsPath = Path.Combine(directory, ContentLayout.WorldActorSpawnsFileName);
            File.WriteAllText(catalogPath, WorldActorJson.SerializeCatalogRuntime(runtime.Catalog));
            File.WriteAllText(spawnsPath, WorldActorJson.SerializeSpawnRuntime(runtime.Spawns));
            return WorldActorLoader.Load(catalogPath, spawnsPath, runtime.Spawns.WorldId, places);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
