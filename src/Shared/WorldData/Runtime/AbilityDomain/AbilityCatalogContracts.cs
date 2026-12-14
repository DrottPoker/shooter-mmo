using System;
using System.Collections.Generic;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Abilities
{
    public static class AbilityCatalogFormat
    {
        public const int Version = 2;
        public const string AbilitiesDirectoryName = "abilities";
        public const string CatalogFileName = "core.ability-catalog.json";

        // One file per consumable below the abilities directory, named after its item id.
        public const string ConsumablesDirectoryName = "consumables";

        // Every ability id starts with this, followed by a lower_snake name.
        public const string IdPrefix = "ability.";
    }

    // The limits keep an ability readable in its tooltip and every number of its amount inside
    // the whole-number math of combat.
    public static class AbilityContentRules
    {
        public const int MaximumAbilities = 500;
        public const int MaximumDisplayNameLength = 64;
        public const int MaximumDescriptionLength = 500;
        public const int MinimumEffects = 1;
        public const int MaximumEffects = 4;
        public const int MaximumWeaponFamilies = 16;
        public const int MaximumManaCost = 100_000;
        public const float MaximumCastTimeSeconds = 30f;
        public const float MaximumCooldownSeconds = 3600f;
        public const float MaximumGlobalCooldownSeconds = 10f;
        public const int MaximumBaseAmount = 100_000;
        public const int MaximumPercent = 1000;
        public const int MaximumConsumables = 500;

        // A cooldown group is a lower_snake name, which the owner's ability state carries. Every
        // group of the catalog can run at once, and the owner's ability state carries them all, so
        // both limits equal RealtimeProtocolLimits.MaximumCooldownGroupLength and
        // MaximumConsumableCooldowns, which a test pins.
        public const int MaximumCooldownGroupLength = 64;
        public const int MaximumCooldownGroups = 16;

        // The item categories whose items a consumable may name. The item is also no bag, weapon,
        // ammunition, or equipment, because a use spends one carried item of its definition.
        private static readonly string[] ConsumableItemCategoryValues =
        {
            ItemCategoryIds.Food,
            ItemCategoryIds.Potion
        };

        public static IReadOnlyList<string> ConsumableItemCategories => ConsumableItemCategoryValues;

        public static bool IsConsumableItemCategory(string category)
        {
            return category != null && Array.IndexOf(ConsumableItemCategoryValues, category) >= 0;
        }
    }

    // The combat style of an ability: one of CombatStyleIds, or none for an ability that deals no
    // damage of a style, such as a heal.
    public static class AbilityCombatStyleIds
    {
        public const string None = "none";
    }

    // Which target an ability is used on, as the target rule of the ability design reads it.
    public static class AbilityTargetRuleIds
    {
        public const string Hostile = "hostile";

        // A friendly target, with the caster as the fallback.
        public const string FriendlyOrSelf = "friendly_or_self";

        // The caster only.
        public const string Self = "self";

        // No target at all.
        public const string None = "none";

        private static readonly string[] Values = { Hostile, FriendlyOrSelf, Self, None };

        public static IReadOnlyList<string> All => Values;

        public static bool IsKnown(string value)
        {
            return value != null && Array.IndexOf(Values, value) >= 0;
        }

        // A rule without a target uses every effect on the caster and has no range.
        public static bool UsesCasterOnly(string targetRule)
        {
            return string.Equals(targetRule, Self, StringComparison.Ordinal)
                || string.Equals(targetRule, None, StringComparison.Ordinal);
        }
    }

    public static class AbilityRangeKindIds
    {
        // The range of the main-hand weapon.
        public const string Weapon = "weapon";

        // A fixed distance in the unit of a weapon's range.
        public const string Fixed = "fixed";

        // Only in the compiled catalog: an ability whose target rule needs no range.
        public const string None = "none";
    }

    // What an effect does. Each kind is written once in code and takes its numbers from content.
    public static class AbilityEffectKindIds
    {
        public const string Damage = "damage";
        public const string Heal = "heal";

        // Restores an amount of mana. For now only a consumable has it.
        public const string RestoreMana = "restore_mana";

        private static readonly string[] Values = { Damage, Heal, RestoreMana };

        public static IReadOnlyList<string> All => Values;

        public static bool IsKnown(string value)
        {
            return value != null && Array.IndexOf(Values, value) >= 0;
        }
    }

    // Who an effect lands on: the target of the ability, or the caster.
    public static class AbilityEffectRecipientIds
    {
        public const string Target = "target";
        public const string Self = "self";

        public static bool IsKnown(string value)
        {
            return string.Equals(value, Target, StringComparison.Ordinal)
                || string.Equals(value, Self, StringComparison.Ordinal);
        }
    }

    // The authored shape: a null field is one the file leaves out, which the compiler reports as
    // missing, except where null has a meaning of its own.
#pragma warning disable UAC1001 // Never Unity-serialized; null marks a missing authoring field.
    [Serializable]
    public sealed class AbilityCatalogAuthoringDocument
    {
        public int FormatVersion;
        public string CatalogId;
        public float? GlobalCooldownSeconds;
        public AbilityAuthoringEntry[] Abilities;

        // Null for none.
        public ConsumableAuthoringEntry[] Consumables;
    }

    // What using one item of a definition does: its effects on the one who uses it, and the
    // cooldown group that the use starts. A consumable has no text of its own; the item has its name.
    [Serializable]
    public sealed class ConsumableAuthoringEntry
    {
        public string ItemId;
        public string CooldownGroup;
        public float? CooldownSeconds;
        public AbilityEffectAuthoringEntry[] Effects;
    }

    [Serializable]
    public sealed class AbilityAuthoringEntry
    {
        public string Id;
        public string DisplayName;
        public string Description;
        public string CombatStyle;

        // Null for none.
        public AbilityWeaponRequirementAuthoringEntry WeaponRequirement;
        public string TargetRule;

        // Null exactly when the target rule uses the caster only.
        public AbilityRangeAuthoringEntry Range;
        public int? ManaCost;
        public float? CastTimeSeconds;
        public float? CooldownSeconds;
        public bool? GlobalCooldown;
        public bool? UsableWhileMoving;
        public AbilityEffectAuthoringEntry[] Effects;
    }

    // Exactly one of a combat style and a list of weapon families, checked against the main hand.
    [Serializable]
    public sealed class AbilityWeaponRequirementAuthoringEntry
    {
        public string CombatStyle;
        public string[] WeaponFamilies;
    }

    [Serializable]
    public sealed class AbilityRangeAuthoringEntry
    {
        public string Kind;

        // Only for a fixed range.
        public float? Distance;
    }

    [Serializable]
    public sealed class AbilityEffectAuthoringEntry
    {
        public string Kind;
        public string Recipient;

        // Only for damage.
        public string DamageType;
        public AbilityAmountAuthoringEntry Amount;
    }

    [Serializable]
    public sealed class AbilityAmountAuthoringEntry
    {
        public int? Base;
        public int? WeaponPercent;

        // Null for no stat share.
        public string Stat;
        public int? StatPercent;
    }
#pragma warning restore UAC1001

    // The compiled catalog carries no text: the names and descriptions are in the ability text
    // table. It holds no null either: an absent requirement, range, damage type, or stat is
    // written as its empty form.
    [Serializable]
    public sealed class AbilityCatalogRuntimeDocument
    {
        public int FormatVersion;
        public string CatalogId;
        public string Revision;
        public float GlobalCooldownSeconds;
        public AbilityDefinition[] Abilities;

        // In ordinal order of the item ids.
        public ConsumableDefinition[] Consumables;
    }

    // Every effect lands on the one who uses the item, with a base amount only.
    [Serializable]
    public sealed class ConsumableDefinition
    {
        public string ItemId;
        public string CooldownGroup;
        public float CooldownSeconds;
        public AbilityEffectDefinition[] Effects;
    }

    [Serializable]
    public sealed class AbilityDefinition
    {
        public string Id;
        public string CombatStyle;
        public AbilityWeaponRequirementDefinition WeaponRequirement;
        public string TargetRule;
        public AbilityRangeDefinition Range;
        public int ManaCost;
        public float CastTimeSeconds;
        public float CooldownSeconds;
        public bool GlobalCooldown;
        public bool UsableWhileMoving;
        public AbilityEffectDefinition[] Effects;
    }

    // No requirement when both are empty; otherwise exactly one is set. The families are sorted.
    [Serializable]
    public sealed class AbilityWeaponRequirementDefinition
    {
        public string CombatStyle;
        public string[] WeaponFamilies;
    }

    // Kind none has no distance; a weapon range takes the main hand's and has a distance of 0.
    [Serializable]
    public sealed class AbilityRangeDefinition
    {
        public string Kind;
        public float Distance;
    }

    [Serializable]
    public sealed class AbilityEffectDefinition
    {
        public string Kind;
        public string Recipient;

        // Empty for a heal and a mana restore.
        public string DamageType;
        public AbilityAmountDefinition Amount;
    }

    // base + (weapon roll x WeaponPercent + stat x StatPercent) / 100, as AbilityAmounts rounds it.
    [Serializable]
    public sealed class AbilityAmountDefinition
    {
        public int Base;
        public int WeaponPercent;

        // Empty for no stat share.
        public string Stat;
        public int StatPercent;
    }

    public sealed class AbilityValidationException : Exception
    {
        public AbilityValidationException(IReadOnlyList<string> errors)
            : base("Ability content is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, errors))
        {
            Errors = errors;
        }

        public IReadOnlyList<string> Errors { get; }
    }
}
