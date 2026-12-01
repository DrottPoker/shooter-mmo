using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Items;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;

namespace Mmorpg.Client.Ui
{
    // One line of the Equipment window's stats block: a stat's name, its value, and for Armor and
    // Magic Defense the share it takes off an example hit, or empty.
    public sealed class CharacterStatLine
    {
        public CharacterStatLine(string statId, string name, string value, string example)
        {
            StatId = statId ?? string.Empty;
            Name = name ?? string.Empty;
            Value = value ?? string.Empty;
            Example = example ?? string.Empty;
        }

        public string StatId { get; }

        public string Name { get; }

        public string Value { get; }

        public string Example { get; }
    }

    // The texts of the Equipment window's stats block, from the stat sheet the worker sent. The
    // client formats what the sheet carries and computes no stat and no Gear Power; only the share
    // of an example hit comes from the formula the server's damage uses.
    public static class CharacterStatsPresentation
    {
        // The hit that Armor and Magic Defense are shown against, on the scale of today's hits.
        // Tune it as hits grow, so the share stays telling.
        public const int ExampleHit = 10;

        // The first line of the block, such as "Gear Power 204". The sum of the worn gear is
        // rounded once to the whole number a player sees, so 143.3 shows as 143.
        public static string GearPowerText(TextCatalog texts, int gearPowerTenths)
        {
            return texts == null
                ? string.Empty
                : texts.Format(
                    "ui/inventory/stats-gear-power",
                    MessageArgument.Text("power", GearPower.FormatWhole(gearPowerTenths)));
        }

        // A stat's value, such as "110", "-6", or "10 %" for a chance.
        public static string ValueText(TextCatalog texts, string statId, int value)
        {
            var number = value.ToString(CultureInfo.InvariantCulture);
            if (!GearStatIds.IsChance(statId))
            {
                return number;
            }

            return texts == null
                ? number
                : texts.Format("ui/inventory/stats-percent", MessageArgument.Text("value", number));
        }

        // Whether a stat shows the share it takes off an example hit: Armor and Magic Defense.
        public static bool HasExample(string statId)
        {
            return string.Equals(statId, GearStatIds.Armor, StringComparison.Ordinal)
                || string.Equals(statId, GearStatIds.MagicDefense, StringComparison.Ordinal);
        }

        // The share a defense takes off a hit of ExampleHit, such as "15 % off a hit of 10", by the
        // catalog's Armor hit factor; empty without a valid factor and for a defense that takes
        // nothing off, so a character without Armor shows no "0 %" line.
        public static string ExampleText(TextCatalog texts, int defense, int armorHitFactor)
        {
            if (texts == null || armorHitFactor <= 0 || defense <= 0)
            {
                return string.Empty;
            }

            var share = GearStatFormulas.DefenseSharePercent(defense, ExampleHit, armorHitFactor);
            return texts.Format(
                "ui/inventory/stats-defense-example",
                MessageArgument.Text("share", share.ToString(CultureInfo.InvariantCulture)),
                MessageArgument.Text("hit", ExampleHit.ToString(CultureInfo.InvariantCulture)));
        }

        // The lines of a sheet in the order of the stat catalog. A stat that the catalog does not
        // know, or that the sheet does not carry, has no line; no sheet gives none.
        public static IReadOnlyList<CharacterStatLine> Lines(ClientItemCatalog catalog, RealtimeOwnerCharacterStats sheet)
        {
            if (catalog == null || sheet?.Stats == null)
            {
                return Array.Empty<CharacterStatLine>();
            }

            var values = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var stat in sheet.Stats)
            {
                if (stat != null && !values.ContainsKey(stat.StatId))
                {
                    values.Add(stat.StatId, stat.Value);
                }
            }

            var texts = catalog.Texts;
            var armorHitFactor = catalog.Gameplay?.StatRules?.ArmorHitFactor ?? 0;
            var lines = new List<CharacterStatLine>();
            foreach (var stat in catalog.Stats.Where(entry => entry != null))
            {
                if (!values.TryGetValue(stat.Id, out var value))
                {
                    continue;
                }

                lines.Add(new CharacterStatLine(
                    stat.Id,
                    catalog.GetStatName(stat.Id),
                    ValueText(texts, stat.Id, value),
                    HasExample(stat.Id) ? ExampleText(texts, value, armorHitFactor) : string.Empty));
            }

            return lines;
        }
    }
}
