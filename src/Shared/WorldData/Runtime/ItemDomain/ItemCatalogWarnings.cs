using System;
using System.Collections.Generic;
using System.Globalization;

namespace Mmorpg.WorldData.Items
{
    // A finding about valid content that never blocks a compile: an item whose Gear Power is
    // above the Gear Power ceiling of its required level.
    public sealed class ItemCatalogWarning
    {
        public const string RequiredCharacterLevelField = "requiredCharacterLevel";

        public ItemCatalogWarning(
            int definitionIndex,
            string definitionId,
            int requiredCharacterLevel,
            long ceilingTenths,
            long gearPowerTenths)
        {
            DefinitionIndex = definitionIndex;
            DefinitionId = definitionId ?? string.Empty;
            RequiredCharacterLevel = requiredCharacterLevel;
            CeilingTenths = ceilingTenths;
            GearPowerTenths = gearPowerTenths;
        }

        // The index of the definition in the authoring order, which the field path names.
        public int DefinitionIndex { get; }

        public string DefinitionId { get; }

        public int RequiredCharacterLevel { get; }

        public long CeilingTenths { get; }

        public long GearPowerTenths { get; }

        // The finding with the field path first, as the compiler writes its errors, such as
        // "definitions[4].requiredCharacterLevel 1 allows Gear Power 150, and the item has 163.3.".
        public string Message =>
            "definitions[" + DefinitionIndex.ToString(CultureInfo.InvariantCulture) + "]."
            + RequiredCharacterLevelField + " "
            + RequiredCharacterLevel.ToString(CultureInfo.InvariantCulture)
            + Consequence;

        // The finding for a person, with the definition id first, such as
        // "weapon.iron_greataxe: required level 1 allows Gear Power 150, and the item has 163.3.".
        public string ReadableMessage =>
            DefinitionId + ": required level "
            + RequiredCharacterLevel.ToString(CultureInfo.InvariantCulture)
            + Consequence;

        private string Consequence =>
            " allows Gear Power " + FormatTenths(CeilingTenths)
            + ", and the item has " + FormatTenths(GearPowerTenths) + ".";

        // Whole Gear Power without a decimal, otherwise with its one decimal: 150 or 163.3.
        public static string FormatTenths(long tenths)
        {
            return (tenths / 10m).ToString("0.#", CultureInfo.InvariantCulture);
        }
    }

    // The warnings of a valid catalog. Compile never fails for them.
    public static class ItemCatalogWarnings
    {
        // Every authoring definition whose compiled Gear Power is above the Gear Power ceiling of
        // its required level, in the authoring order of the definitions. An item exactly at its
        // ceiling has no warning. Compiled is the catalog that ItemCatalogCompiler.Compile made
        // from authoring.
        public static IReadOnlyList<ItemCatalogWarning> Find(
            ItemCatalogAuthoringDocument authoring,
            ItemCatalogRuntimeDocument compiled)
        {
            if (authoring == null)
            {
                throw new ArgumentNullException(nameof(authoring));
            }

            if (compiled == null)
            {
                throw new ArgumentNullException(nameof(compiled));
            }

            var ceiling = compiled.GearPowerCeiling
                ?? throw new ArgumentException("The compiled catalog has no Gear Power ceiling.", nameof(compiled));
            var gearPowerById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var definition in compiled.Definitions ?? Array.Empty<ItemDefinition>())
            {
                if (definition?.Id != null)
                {
                    gearPowerById[definition.Id] = definition.GearPowerTenths;
                }
            }

            var definitions = authoring.Definitions ?? Array.Empty<ItemDefinitionAuthoringEntry>();
            var warnings = new List<ItemCatalogWarning>();
            for (var index = 0; index < definitions.Length; index++)
            {
                var definition = definitions[index];
                if (definition?.Id == null || !gearPowerById.TryGetValue(definition.Id, out var gearPowerTenths))
                {
                    throw new ArgumentException(
                        "Authoring definitions[" + index.ToString(CultureInfo.InvariantCulture)
                            + "] is not in the compiled catalog.",
                        nameof(compiled));
                }

                var ceilingTenths = GearPower.CeilingTenths(definition.RequiredCharacterLevel, ceiling);
                if (gearPowerTenths > ceilingTenths)
                {
                    warnings.Add(new ItemCatalogWarning(
                        index,
                        definition.Id,
                        definition.RequiredCharacterLevel,
                        ceilingTenths,
                        gearPowerTenths));
                }
            }

            return warnings;
        }
    }
}
