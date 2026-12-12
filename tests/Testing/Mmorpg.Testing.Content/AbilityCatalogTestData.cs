using Mmorpg.Testing;
using Mmorpg.Tools.AbilityCatalogCompiler;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Content;

namespace Mmorpg.Testing.Content;

// The real ability content, compiled against the real item catalog.
public static class AbilityCatalogTestData
{
    public static string AbilitiesDirectory => ContentLayout.AbilitiesDirectory(RepositoryPaths.Content);

    public static AbilityCatalogAuthoringDocument LoadAuthoring()
    {
        return AbilityContent.LoadCatalog(AbilitiesDirectory);
    }

    public static AbilityCatalogRuntimeDocument Compile()
    {
        return AbilityCatalogCompiler.Compile(LoadAuthoring(), ItemCatalogTestData.Compile());
    }

    public static string RuntimePath => ContentLayout.GeneratedAbilityCatalogPath(RepositoryPaths.Generated);

    public static string RuntimeJson => File.ReadAllText(RuntimePath);
}
