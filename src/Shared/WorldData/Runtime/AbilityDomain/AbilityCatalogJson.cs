using System;
using System.Linq;

namespace Mmorpg.WorldData.Abilities
{
    // The camelCase field shape of the compiled ability catalog for Unity's JsonUtility, which reads
    // fields by their exact names. A client that reads the catalog checks the result with
    // AbilityCatalogCompiler.ValidateRuntime, so a new runtime field is added here too.
    [Serializable]
    public sealed class AbilityCatalogJsonDocument
    {
        public int formatVersion;
        public string catalogId;
        public string revision;
        public float globalCooldownSeconds;
        public AbilityJsonDefinition[] abilities;
        public ConsumableJsonDefinition[] consumables;

        public AbilityCatalogRuntimeDocument ToRuntime()
        {
            return new AbilityCatalogRuntimeDocument
            {
                FormatVersion = formatVersion,
                CatalogId = catalogId,
                Revision = revision,
                GlobalCooldownSeconds = globalCooldownSeconds,
                Abilities = (abilities ?? Array.Empty<AbilityJsonDefinition>())
                    .Select(ability => ability?.ToRuntime())
                    .ToArray(),
                Consumables = (consumables ?? Array.Empty<ConsumableJsonDefinition>())
                    .Select(consumable => consumable?.ToRuntime())
                    .ToArray()
            };
        }
    }

    [Serializable]
    public sealed class AbilityJsonDefinition
    {
        public string id;
        public string combatStyle;
        public AbilityJsonWeaponRequirement weaponRequirement;
        public string targetRule;
        public AbilityJsonRange range;
        public int manaCost;
        public float castTimeSeconds;
        public float cooldownSeconds;
        public bool globalCooldown;
        public bool usableWhileMoving;
        public AbilityJsonEffect[] effects;

        public AbilityDefinition ToRuntime()
        {
            return new AbilityDefinition
            {
                Id = id,
                CombatStyle = combatStyle,
                WeaponRequirement = weaponRequirement == null
                    ? null
                    : new AbilityWeaponRequirementDefinition
                    {
                        CombatStyle = weaponRequirement.combatStyle,
                        WeaponFamilies = weaponRequirement.weaponFamilies ?? Array.Empty<string>()
                    },
                TargetRule = targetRule,
                Range = range == null ? null : new AbilityRangeDefinition { Kind = range.kind, Distance = range.distance },
                ManaCost = manaCost,
                CastTimeSeconds = castTimeSeconds,
                CooldownSeconds = cooldownSeconds,
                GlobalCooldown = globalCooldown,
                UsableWhileMoving = usableWhileMoving,
                Effects = (effects ?? Array.Empty<AbilityJsonEffect>())
                    .Select(effect => effect?.ToRuntime())
                    .ToArray()
            };
        }
    }

    [Serializable]
    public sealed class ConsumableJsonDefinition
    {
        public string itemId;
        public string cooldownGroup;
        public float cooldownSeconds;
        public AbilityJsonEffect[] effects;

        public ConsumableDefinition ToRuntime()
        {
            return new ConsumableDefinition
            {
                ItemId = itemId,
                CooldownGroup = cooldownGroup,
                CooldownSeconds = cooldownSeconds,
                Effects = (effects ?? Array.Empty<AbilityJsonEffect>())
                    .Select(effect => effect?.ToRuntime())
                    .ToArray()
            };
        }
    }

    [Serializable]
    public sealed class AbilityJsonWeaponRequirement
    {
        public string combatStyle;
        public string[] weaponFamilies;
    }

    [Serializable]
    public sealed class AbilityJsonRange
    {
        public string kind;
        public float distance;
    }

    [Serializable]
    public sealed class AbilityJsonEffect
    {
        public string kind;
        public string recipient;
        public string damageType;
        public AbilityJsonAmount amount;

        public AbilityEffectDefinition ToRuntime()
        {
            return new AbilityEffectDefinition
            {
                Kind = kind,
                Recipient = recipient,
                DamageType = damageType,
                Amount = amount == null
                    ? null
                    : new AbilityAmountDefinition
                    {
                        Base = amount.@base,
                        WeaponPercent = amount.weaponPercent,
                        Stat = amount.stat,
                        StatPercent = amount.statPercent
                    }
            };
        }
    }

    [Serializable]
    public sealed class AbilityJsonAmount
    {
        public int @base;
        public int weaponPercent;
        public string stat;
        public int statPercent;
    }
}
