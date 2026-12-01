using Mmorpg.WorldData.Items;

namespace Mmorpg.Tools.ItemCatalogCompiler;

// The warnings of a compiled catalog as the command line prints them to standard output, one
// line each after the summary. A warning never changes the exit code.
public static class ItemCatalogWarningOutput
{
    public static IReadOnlyList<string> Lines(
        ItemCatalogAuthoringDocument authoring,
        ItemCatalogRuntimeDocument catalog)
    {
        return ItemCatalogWarnings.Find(authoring, catalog)
            .Select(warning => "Warning: " + warning.ReadableMessage)
            .ToArray();
    }
}
