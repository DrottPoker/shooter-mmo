using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Abilities
{
    // Ability content refers to the separately compiled item catalog through the weapon families of
    // a weapon requirement and the item of every consumable. The ability compiler checks them
    // against the catalog it compiled with; this checks a loaded ability catalog against the item
    // catalog that a service loads, so no service runs an ability whose weapon families, or a
    // consumable whose item, it does not have, nor a consumable whose item is not one that is used
    // up, such as a weapon or a material. SimulationWorker runs it at startup.
    public static class AbilityItemReferences
    {
        public static void Validate(AbilityCatalogRuntimeDocument abilities, ItemCatalogRuntimeDocument itemCatalog)
        {
            AbilityCatalogCompiler.ValidateItemReferences(abilities, itemCatalog);
        }
    }
}
