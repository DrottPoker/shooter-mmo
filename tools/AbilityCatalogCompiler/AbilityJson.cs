using Mmorpg.Tools.ContentPipeline;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.Tools.AbilityCatalogCompiler;

public static class AbilityJson
{
    public static AbilityAuthoringEntry DeserializeDefinition(string json)
    {
        return StrictContentJson.Deserialize<AbilityAuthoringEntry>(json, "Ability definition");
    }

    public static AbilityCatalogRuntimeDocument DeserializeRuntime(string json)
    {
        return StrictContentJson.Deserialize<AbilityCatalogRuntimeDocument>(json, "Ability catalog runtime");
    }

    public static string SerializeRuntime(AbilityCatalogRuntimeDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return StrictContentJson.Serialize(document);
    }
}
