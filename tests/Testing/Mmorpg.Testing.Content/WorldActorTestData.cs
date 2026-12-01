using Mmorpg.Testing;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Testing.Content;

// Simulation and compiler rule tests use the test-owned spawn layout in Fixtures/WorldActors,
// so the development Worlds can change without breaking them. Content tests name a World
// and read its checked-in spawns and generated runtime instead. Every World compiles against
// the one checked-in actor catalog, and the actor catalog compiles against the checked-in item
// catalog, whose stat catalog gives a combat profile written from a Power its values.
public static class WorldActorTestData
{
    private static readonly Lazy<ItemCatalogRuntimeDocument> CheckedInItems = new(ItemCatalogTestData.Compile);

    // The fixture runs under the identity the realtime test harness joins.
    public const string FixtureWorldId = "development-world-1";

    public static string ActorsDirectory => ContentLayout.ActorsDirectory(RepositoryPaths.Content);

    public static WorldActorCatalogAuthoringDocument LoadActors()
    {
        return WorldActorContent.LoadCatalog(ActorsDirectory);
    }

    public static WorldActorSpawnAuthoringDocument LoadSpawns()
    {
        return WorldActorJson.DeserializeSpawns(SpawnAuthoringJson);
    }

    // The compiled checked-in item catalog that every actor compile of the tests uses. It is
    // shared, so a test that changes it compiles its own with ItemCatalogTestData.Compile().
    public static ItemCatalogRuntimeDocument ItemCatalog => CheckedInItems.Value;

    public static WorldActorCatalogRuntimeDocument CompileCatalog()
    {
        return WorldActorCompiler.CompileCatalog(LoadActors(), ItemCatalog);
    }

    // The checked-in catalog with the fixture spawns.
    public static WorldActorRuntime Compile()
    {
        return WorldActorCompiler.Compile(LoadActors(), LoadSpawns(), ItemCatalog);
    }

    public static string ActorCatalogJson => File.ReadAllText(
        ContentLayout.CatalogPath(ActorsDirectory));

    public static string SpawnAuthoringJson => File.ReadAllText(
        RepositoryPaths.WorldActorFixtureSpawnsPath);

    public static WorldActorSpawnAuthoringDocument LoadWorldSpawns(string worldId)
    {
        return WorldActorContent.LoadSpawns(RepositoryPaths.Content, worldId);
    }

    public static WorldActorRuntime CompileWorld(string worldId)
    {
        return WorldActorCompiler.Compile(LoadActors(), LoadWorldSpawns(worldId), ItemCatalog);
    }

    public static string CatalogRuntimeJson => File.ReadAllText(
        ContentLayout.GeneratedActorCatalogPath(RepositoryPaths.Generated));

    public static string SpawnRuntimeJsonFor(string worldId)
    {
        return File.ReadAllText(
            ContentLayout.GeneratedWorldActorSpawnsPath(RepositoryPaths.Generated, worldId));
    }

    // Every checked-in World, for content tests that must cover all of them.
    public static IReadOnlyList<string> CheckedInWorldIds()
    {
        return ContentLayout.ListWorldIds(RepositoryPaths.Worlds);
    }
}
