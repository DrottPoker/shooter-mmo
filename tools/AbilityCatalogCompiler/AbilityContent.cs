using Mmorpg.Tools.ContentPipeline;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Content;

namespace Mmorpg.Tools.AbilityCatalogCompiler;

// content/abilities/catalog.json: the format, the catalog id, and the global cooldown.
public sealed class AbilityCatalogHeaderDocument
{
    public int FormatVersion;
    public string? CatalogId;
    public float? GlobalCooldownSeconds;
}

// Assembles ability authoring from catalog.json, one file per ability definition, and one file per
// consumable, named after its item id.
public static class AbilityContent
{
    public static AbilityCatalogAuthoringDocument LoadCatalog(string abilitiesDirectory)
    {
        var header = StrictContentJson.DeserializeFile<AbilityCatalogHeaderDocument>(
            ContentLayout.CatalogPath(abilitiesDirectory),
            "Ability catalog");
        return new AbilityCatalogAuthoringDocument
        {
            FormatVersion = header.FormatVersion,
            CatalogId = header.CatalogId,
            GlobalCooldownSeconds = header.GlobalCooldownSeconds,
            Abilities = ContentLayout.ListDefinitionFiles(abilitiesDirectory)
                .Select(LoadDefinition)
                .ToArray(),
            Consumables = ContentLayout.ListConsumableFiles(abilitiesDirectory)
                .Select(LoadConsumable)
                .ToArray()
        };
    }

    private static ConsumableAuthoringEntry LoadConsumable(ContentDefinitionFile file)
    {
        var consumable = StrictContentJson.DeserializeFile<ConsumableAuthoringEntry>(file.Path, "Consumable");
        if (!string.Equals(consumable.ItemId, file.Id, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Consumable file '{file.Path}' must contain itemId '{file.Id}'.");
        }

        return consumable;
    }

    private static AbilityAuthoringEntry LoadDefinition(ContentDefinitionFile file)
    {
        var ability = StrictContentJson.DeserializeFile<AbilityAuthoringEntry>(file.Path, "Ability definition");
        if (!string.Equals(ability.Id, file.Id, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Ability definition file '{file.Path}' must contain id '{file.Id}'.");
        }

        return ability;
    }
}
