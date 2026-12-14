using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Abilities
{
    // Compiles the authored abilities and consumables against the compiled item catalog, whose
    // weapon families a weapon requirement may name and whose items the consumables are. It collects every problem before it fails, so one run shows them
    // all, and equal input compiles to byte-for-byte equal output. The errors name their field by
    // index, such as abilities[2].effects[0].amount.base, so the content tools can point at it.
    public static class AbilityCatalogCompiler
    {
        private static readonly string[] DamageStats =
        {
            GearStatIds.MeleePower,
            GearStatIds.RangedPower,
            GearStatIds.MagicPower
        };

        public static AbilityCatalogRuntimeDocument Compile(
            AbilityCatalogAuthoringDocument authoring,
            ItemCatalogRuntimeDocument items)
        {
            if (authoring == null)
            {
                throw new ArgumentNullException(nameof(authoring));
            }

            if (items == null)
            {
                throw new ArgumentNullException(nameof(items));
            }

            var errors = new List<string>();
            var familyStyles = WeaponFamilyStyles(items);
            var itemDefinitions = ItemDefinitions(items);
            ValidateCatalog(authoring, errors);
            var abilities = authoring.Abilities ?? Array.Empty<AbilityAuthoringEntry>();
            ValidateIds(abilities, errors);
            for (var index = 0; index < abilities.Length; index++)
            {
                if (abilities[index] != null)
                {
                    ValidateAbility(abilities[index], Path(index), familyStyles, true, errors);
                }
            }

            var consumables = authoring.Consumables ?? Array.Empty<ConsumableAuthoringEntry>();
            ValidateConsumableIds(consumables, errors);
            for (var index = 0; index < consumables.Length; index++)
            {
                if (consumables[index] != null)
                {
                    ValidateConsumable(consumables[index], ConsumablePath(index), itemDefinitions, errors);
                }
            }

            if (errors.Count > 0)
            {
                throw new AbilityValidationException(errors);
            }

            var runtime = new AbilityCatalogRuntimeDocument
            {
                FormatVersion = AbilityCatalogFormat.Version,
                CatalogId = authoring.CatalogId,
                GlobalCooldownSeconds = authoring.GlobalCooldownSeconds.Value,
                Abilities = abilities
                    .Select(CompileAbility)
                    .OrderBy(ability => ability.Id, StringComparer.Ordinal)
                    .ToArray(),
                Consumables = consumables
                    .Select(CompileConsumable)
                    .OrderBy(consumable => consumable.ItemId, StringComparer.Ordinal)
                    .ToArray()
            };
            Stamp(runtime);
            return runtime;
        }

        // Writes the revision of a compiled catalog from its content. The hash coverage tests
        // require every serialized field to change it.
        public static void Stamp(AbilityCatalogRuntimeDocument runtime)
        {
            if (runtime == null)
            {
                throw new ArgumentNullException(nameof(runtime));
            }

            runtime.Revision = ComputeRevision(runtime);
        }

        // A loaded catalog must be exactly what the compiler wrote: its format and every rule of
        // the compiler that needs no other catalog are checked, and the revision is computed again
        // and compared. AbilityItemReferences checks the weapon families and the consumables' items
        // against an item catalog.
        public static void ValidateRuntime(AbilityCatalogRuntimeDocument runtime)
        {
            if (runtime == null)
            {
                throw new ArgumentNullException(nameof(runtime));
            }

            var errors = new List<string>();
            ValidateRuntimeAbilities(runtime, null, errors);
            ValidateRuntimeConsumables(runtime, null, errors);
            if (errors.Count == 0 && !string.Equals(runtime.Revision, ComputeRevision(runtime), StringComparison.Ordinal))
            {
                errors.Add("runtime ability catalog revision does not match its content.");
            }

            if (errors.Count > 0)
            {
                throw new AbilityValidationException(errors);
            }
        }

        // Checks a valid loaded catalog against the item catalog that a service loads: every
        // weapon family that a requirement names exists, its combat style still fits the
        // abilities that deal a share of its damage, and every consumable's item exists and is
        // still a consumable item.
        internal static void ValidateItemReferences(
            AbilityCatalogRuntimeDocument runtime,
            ItemCatalogRuntimeDocument items)
        {
            if (runtime == null)
            {
                throw new ArgumentNullException(nameof(runtime));
            }

            if (items == null)
            {
                throw new ArgumentNullException(nameof(items));
            }

            var errors = new List<string>();
            ValidateRuntimeAbilities(runtime, WeaponFamilyStyles(items), errors);
            ValidateRuntimeConsumables(runtime, ItemDefinitions(items), errors);
            if (errors.Count > 0)
            {
                throw new AbilityValidationException(errors);
            }
        }

        private static void ValidateRuntimeAbilities(
            AbilityCatalogRuntimeDocument runtime,
            IReadOnlyDictionary<string, string> familyStyles,
            List<string> errors)
        {
            if (runtime.FormatVersion != AbilityCatalogFormat.Version)
            {
                errors.Add("runtime ability catalog formatVersion must be " + AbilityCatalogFormat.Version + ".");
            }

            if (!ContentLayout.IsValidCatalogId(runtime.CatalogId))
            {
                errors.Add("runtime ability catalog catalogId must be " + ContentLayout.CatalogIdRule + ".");
            }

            if (!IsValidGlobalCooldown(runtime.GlobalCooldownSeconds))
            {
                errors.Add("runtime ability catalog globalCooldownSeconds must be above 0 and at most "
                    + Number(AbilityContentRules.MaximumGlobalCooldownSeconds) + ".");
            }

            if (runtime.Abilities == null)
            {
                errors.Add("runtime ability catalog must list its abilities.");
                return;
            }

            if (runtime.Abilities.Length > AbilityContentRules.MaximumAbilities)
            {
                errors.Add("runtime ability catalog must hold at most " + AbilityContentRules.MaximumAbilities + " abilities.");
            }

            // The abilities are in ordinal id order, which the default ability bar relies on.
            var ids = new HashSet<string>(StringComparer.Ordinal);
            string previous = null;
            foreach (var ability in runtime.Abilities)
            {
                if (ability == null || !IsAbilityId(ability.Id) || !ids.Add(ability.Id))
                {
                    errors.Add("runtime ability catalog holds a missing, invalid, or duplicate ability '" + ability?.Id + "'.");
                    continue;
                }

                var path = "runtime ability " + ability.Id;
                if (previous != null && string.CompareOrdinal(previous, ability.Id) > 0)
                {
                    errors.Add(path + " is out of id order.");
                }

                previous = ability.Id;
                if (!HasRuntimeFields(ability))
                {
                    errors.Add(path + " is missing a field or a list entry.");
                    continue;
                }

                ValidateRuntimeCanonicalForm(ability, path, errors);
                ValidateAbility(ToAuthoring(ability), path, familyStyles, false, errors);
            }
        }

        // itemDefinitions holds every item of the item catalog; without it the items are not checked.
        private static void ValidateRuntimeConsumables(
            AbilityCatalogRuntimeDocument runtime,
            IReadOnlyDictionary<string, ItemDefinition> itemDefinitions,
            List<string> errors)
        {
            if (runtime.Consumables == null)
            {
                errors.Add("runtime ability catalog must list its consumables.");
                return;
            }

            if (runtime.Consumables.Length > AbilityContentRules.MaximumConsumables)
            {
                errors.Add("runtime ability catalog must hold at most " + AbilityContentRules.MaximumConsumables + " consumables.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            string previous = null;
            foreach (var consumable in runtime.Consumables)
            {
                if (consumable == null || !IsIdentifier(consumable.ItemId) || !ids.Add(consumable.ItemId))
                {
                    errors.Add("runtime ability catalog holds a missing, invalid, or duplicate consumable '" + consumable?.ItemId + "'.");
                    continue;
                }

                var path = "runtime consumable " + consumable.ItemId;
                if (previous != null && string.CompareOrdinal(previous, consumable.ItemId) > 0)
                {
                    errors.Add(path + " is out of item id order.");
                }

                previous = consumable.ItemId;
                if (!HasRuntimeFields(consumable))
                {
                    errors.Add(path + " is missing a field or a list entry.");
                    continue;
                }

                ValidateConsumable(ToAuthoring(consumable), path, itemDefinitions, errors);
            }

            ValidateCooldownGroupCount(runtime.Consumables.Select(consumable => consumable?.CooldownGroup), errors);
        }

        // Every group of the catalog may run at once, and the owner's ability state carries every
        // running group, so a catalog never has more groups than it can carry.
        private static void ValidateCooldownGroupCount(IEnumerable<string> groups, List<string> errors)
        {
            var count = groups.Where(group => group != null).Distinct(StringComparer.Ordinal).Count();
            if (count > AbilityContentRules.MaximumCooldownGroups)
            {
                errors.Add("consumables must use at most " + AbilityContentRules.MaximumCooldownGroups
                    + " cooldown groups, not " + count + ".");
            }
        }

        private static bool HasRuntimeFields(ConsumableDefinition consumable)
        {
            return consumable.CooldownGroup != null
                && consumable.Effects != null
                && consumable.Effects.All(effect => effect != null
                    && effect.Kind != null
                    && effect.Recipient != null
                    && effect.DamageType != null
                    && effect.Amount != null
                    && effect.Amount.Stat != null);
        }

        private static ConsumableAuthoringEntry ToAuthoring(ConsumableDefinition consumable)
        {
            return new ConsumableAuthoringEntry
            {
                ItemId = consumable.ItemId,
                CooldownGroup = consumable.CooldownGroup,
                CooldownSeconds = consumable.CooldownSeconds,
                Effects = consumable.Effects.Select(ToAuthoring).ToArray()
            };
        }

        private static AbilityEffectAuthoringEntry ToAuthoring(AbilityEffectDefinition effect)
        {
            return new AbilityEffectAuthoringEntry
            {
                Kind = effect.Kind,
                Recipient = effect.Recipient,
                DamageType = effect.DamageType.Length > 0 ? effect.DamageType : null,
                Amount = new AbilityAmountAuthoringEntry
                {
                    Base = effect.Amount.Base,
                    WeaponPercent = effect.Amount.WeaponPercent,
                    Stat = effect.Amount.Stat.Length > 0 ? effect.Amount.Stat : null,
                    StatPercent = effect.Amount.StatPercent
                }
            };
        }

        // Every nested object, list, and text field is present; an absent value is its empty form.
        private static bool HasRuntimeFields(AbilityDefinition ability)
        {
            return ability.CombatStyle != null
                && ability.TargetRule != null
                && ability.WeaponRequirement != null
                && ability.WeaponRequirement.CombatStyle != null
                && ability.WeaponRequirement.WeaponFamilies != null
                && ability.WeaponRequirement.WeaponFamilies.All(family => family != null)
                && ability.Range != null
                && ability.Range.Kind != null
                && ability.Effects != null
                && ability.Effects.All(effect => effect != null
                    && effect.Kind != null
                    && effect.Recipient != null
                    && effect.DamageType != null
                    && effect.Amount != null
                    && effect.Amount.Stat != null);
        }

        // The forms that only the compiled catalog has: no range without a distance of 0, a
        // weapon range without a distance, and the weapon families in id order.
        private static void ValidateRuntimeCanonicalForm(AbilityDefinition ability, string path, List<string> errors)
        {
            if (string.Equals(ability.Range.Kind, AbilityRangeKindIds.None, StringComparison.Ordinal)
                && ability.Range.Distance != 0f)
            {
                errors.Add(path + " has no range but a range distance.");
            }

            var families = ability.WeaponRequirement.WeaponFamilies;
            if (!families.SequenceEqual(families.OrderBy(family => family, StringComparer.Ordinal), StringComparer.Ordinal))
            {
                errors.Add(path + " lists its weapon families out of id order.");
            }
        }

        // The compiled ability in its authored shape, so the compiler's own rules check it.
        private static AbilityAuthoringEntry ToAuthoring(AbilityDefinition ability)
        {
            var requirement = ability.WeaponRequirement;
            var hasRequirement = requirement.CombatStyle.Length > 0 || requirement.WeaponFamilies.Length > 0;
            AbilityRangeAuthoringEntry range = null;
            if (!string.Equals(ability.Range.Kind, AbilityRangeKindIds.None, StringComparison.Ordinal))
            {
                range = new AbilityRangeAuthoringEntry
                {
                    Kind = ability.Range.Kind,
                    Distance = string.Equals(ability.Range.Kind, AbilityRangeKindIds.Weapon, StringComparison.Ordinal)
                        && ability.Range.Distance == 0f
                            ? (float?)null
                            : ability.Range.Distance
                };
            }

            return new AbilityAuthoringEntry
            {
                Id = ability.Id,
                CombatStyle = ability.CombatStyle,
                WeaponRequirement = hasRequirement
                    ? new AbilityWeaponRequirementAuthoringEntry
                    {
                        CombatStyle = requirement.CombatStyle.Length > 0 ? requirement.CombatStyle : null,
                        WeaponFamilies = requirement.WeaponFamilies.Length > 0 ? requirement.WeaponFamilies : null
                    }
                    : null,
                TargetRule = ability.TargetRule,
                Range = range,
                ManaCost = ability.ManaCost,
                CastTimeSeconds = ability.CastTimeSeconds,
                CooldownSeconds = ability.CooldownSeconds,
                GlobalCooldown = ability.GlobalCooldown,
                UsableWhileMoving = ability.UsableWhileMoving,
                Effects = ability.Effects.Select(ToAuthoring).ToArray()
            };
        }

        private static void ValidateCatalog(AbilityCatalogAuthoringDocument authoring, List<string> errors)
        {
            if (authoring.FormatVersion != AbilityCatalogFormat.Version)
            {
                errors.Add("formatVersion must be " + AbilityCatalogFormat.Version + ".");
            }

            if (!ContentLayout.IsValidCatalogId(authoring.CatalogId))
            {
                errors.Add("catalogId must be " + ContentLayout.CatalogIdRule + ".");
            }

            if (authoring.GlobalCooldownSeconds == null)
            {
                errors.Add("globalCooldownSeconds is required.");
            }
            else if (!IsValidGlobalCooldown(authoring.GlobalCooldownSeconds.Value))
            {
                errors.Add("globalCooldownSeconds must be above 0 and at most "
                    + Number(AbilityContentRules.MaximumGlobalCooldownSeconds) + ".");
            }

            if (authoring.Abilities != null && authoring.Abilities.Length > AbilityContentRules.MaximumAbilities)
            {
                errors.Add("abilities must hold at most " + AbilityContentRules.MaximumAbilities + " abilities.");
            }

            if (authoring.Consumables != null && authoring.Consumables.Length > AbilityContentRules.MaximumConsumables)
            {
                errors.Add("consumables must hold at most " + AbilityContentRules.MaximumConsumables + " consumables.");
            }
        }

        private static void ValidateConsumableIds(ConsumableAuthoringEntry[] consumables, List<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < consumables.Length; index++)
            {
                var consumable = consumables[index];
                if (consumable == null)
                {
                    errors.Add(ConsumablePath(index) + " is required.");
                    continue;
                }

                if (!IsIdentifier(consumable.ItemId))
                {
                    errors.Add(ConsumablePath(index) + ".itemId must be a content identifier.");
                }
                else if (!ids.Add(consumable.ItemId))
                {
                    errors.Add("consumables contains duplicate itemId '" + consumable.ItemId + "'.");
                }
            }

            ValidateCooldownGroupCount(consumables.Select(consumable => consumable?.CooldownGroup), errors);
        }

        // A consumable uses its item on the one who uses it: every effect heals or restores mana
        // of the user by a base amount alone. itemDefinitions holds every item of the item catalog;
        // without it the item is not checked.
        private static void ValidateConsumable(
            ConsumableAuthoringEntry consumable,
            string path,
            IReadOnlyDictionary<string, ItemDefinition> itemDefinitions,
            List<string> errors)
        {
            if (itemDefinitions != null && IsIdentifier(consumable.ItemId))
            {
                if (itemDefinitions.TryGetValue(consumable.ItemId, out var item))
                {
                    ValidateConsumableItem(item, path + ".itemId", errors);
                }
                else
                {
                    errors.Add(path + ".itemId names unknown item '" + consumable.ItemId + "'.");
                }
            }

            if (!IsCooldownGroup(consumable.CooldownGroup))
            {
                errors.Add(path + ".cooldownGroup must be a lower_snake name of at most "
                    + AbilityContentRules.MaximumCooldownGroupLength + " characters.");
            }

            if (consumable.CooldownSeconds == null)
            {
                errors.Add(path + ".cooldownSeconds is required.");
            }
            else if (!CombatContentRules.IsFinite(consumable.CooldownSeconds.Value)
                || consumable.CooldownSeconds.Value <= 0f
                || consumable.CooldownSeconds.Value > AbilityContentRules.MaximumCooldownSeconds)
            {
                errors.Add(path + ".cooldownSeconds must be above 0 and at most "
                    + Number(AbilityContentRules.MaximumCooldownSeconds) + ".");
            }

            if (consumable.Effects == null
                || consumable.Effects.Length < AbilityContentRules.MinimumEffects
                || consumable.Effects.Length > AbilityContentRules.MaximumEffects)
            {
                errors.Add(path + ".effects must hold between " + AbilityContentRules.MinimumEffects + " and "
                    + AbilityContentRules.MaximumEffects + " effects.");
                return;
            }

            for (var index = 0; index < consumable.Effects.Length; index++)
            {
                ValidateConsumableEffect(consumable.Effects[index], path + ".effects[" + Index(index) + "]", errors);
            }
        }

        // A use spends one carried item of the definition, so the item is one that is used up: of
        // a consumable category, and no bag, weapon, ammunition, or equipment. A bag, weapon, or
        // ammunition counts as present the way ItemCatalogRuntimeVerifier reads it, so an item
        // catalog that Unity's JsonUtility loaded, with empty nested objects, reads the same.
        private static void ValidateConsumableItem(ItemDefinition item, string path, List<string> errors)
        {
            var named = path + " names item '" + item.Id + "' of category '" + item.Category + "'";
            if (!AbilityContentRules.IsConsumableItemCategory(item.Category))
            {
                errors.Add(named + ", which a consumable cannot name; its category must be one of "
                    + string.Join(", ", AbilityContentRules.ConsumableItemCategories) + ".");
            }

            if (item.Bag != null && item.Bag.Slots != null && item.Bag.Slots.Length > 0)
            {
                errors.Add(named + ", which is a bag.");
            }

            if (item.Weapon != null && !string.IsNullOrEmpty(item.Weapon.WeaponFamily))
            {
                errors.Add(named + ", which is a weapon.");
            }

            if (item.Ammunition != null && !string.IsNullOrEmpty(item.Ammunition.AmmunitionFamily))
            {
                errors.Add(named + ", which is ammunition.");
            }

            if (item.EquipmentSlots != null && item.EquipmentSlots.Length > 0)
            {
                errors.Add(named + ", which is equipment.");
            }
        }

        private static void ValidateConsumableEffect(AbilityEffectAuthoringEntry effect, string path, List<string> errors)
        {
            if (effect == null)
            {
                errors.Add(path + " is required.");
                return;
            }

            if (!string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal)
                && !string.Equals(effect.Kind, AbilityEffectKindIds.RestoreMana, StringComparison.Ordinal))
            {
                errors.Add(path + ".kind must be " + AbilityEffectKindIds.Heal + " or "
                    + AbilityEffectKindIds.RestoreMana + " for a consumable.");
            }

            if (!string.Equals(effect.Recipient, AbilityEffectRecipientIds.Self, StringComparison.Ordinal))
            {
                errors.Add(path + ".recipient must be 'self' for a consumable.");
            }

            if (effect.DamageType != null)
            {
                errors.Add(path + ".damageType must be left out for a consumable.");
            }

            var amount = ValidateAmount(effect.Amount, path + ".amount", errors);
            if (amount == null)
            {
                return;
            }

            if (amount.Base < 1)
            {
                errors.Add(path + ".amount.base must be at least 1 for a consumable.");
            }

            if (amount.WeaponPercent != 0 || amount.Stat != null || amount.StatPercent != 0)
            {
                errors.Add(path + ".amount must be a base alone for a consumable: no weaponPercent, stat, or statPercent.");
            }
        }

        private static void ValidateIds(AbilityAuthoringEntry[] abilities, List<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < abilities.Length; index++)
            {
                var ability = abilities[index];
                if (ability == null)
                {
                    errors.Add(Path(index) + " is required.");
                    continue;
                }

                if (!IsAbilityId(ability.Id))
                {
                    errors.Add(Path(index) + ".id must be '" + AbilityCatalogFormat.IdPrefix
                        + "' followed by a lower_snake name.");
                }
                else if (!ids.Add(ability.Id))
                {
                    errors.Add("abilities contains duplicate id '" + ability.Id + "'.");
                }
            }
        }

        // familyStyles maps every weapon family of the item catalog to its combat style; without
        // it the weapon families are not checked. The compiled catalog carries no text, so
        // validateTexts is false for it.
        private static void ValidateAbility(
            AbilityAuthoringEntry ability,
            string path,
            IReadOnlyDictionary<string, string> familyStyles,
            bool validateTexts,
            List<string> errors)
        {
            if (validateTexts)
            {
                ValidateText(ability.DisplayName, AbilityContentRules.MaximumDisplayNameLength, path + ".displayName", errors);
                ValidateText(ability.Description, AbilityContentRules.MaximumDescriptionLength, path + ".description", errors);
            }

            var combatStyleKnown = CombatStyleIds.IsKnown(ability.CombatStyle)
                || string.Equals(ability.CombatStyle, AbilityCombatStyleIds.None, StringComparison.Ordinal);
            if (!combatStyleKnown)
            {
                errors.Add(path + ".combatStyle " + Unsupported(ability.CombatStyle));
            }

            var requirementStyles = ValidateWeaponRequirement(
                ability.WeaponRequirement,
                path + ".weaponRequirement",
                familyStyles,
                errors);
            var targetRuleKnown = AbilityTargetRuleIds.IsKnown(ability.TargetRule);
            if (!targetRuleKnown)
            {
                errors.Add(path + ".targetRule " + Unsupported(ability.TargetRule));
            }
            else
            {
                ValidateRange(ability, path, errors);
            }

            if (ability.ManaCost == null)
            {
                errors.Add(path + ".manaCost is required.");
            }
            else if (ability.ManaCost.Value < 0 || ability.ManaCost.Value > AbilityContentRules.MaximumManaCost)
            {
                errors.Add(path + ".manaCost must be between 0 and " + AbilityContentRules.MaximumManaCost + ".");
            }

            ValidateSeconds(ability.CastTimeSeconds, AbilityContentRules.MaximumCastTimeSeconds, path + ".castTimeSeconds", errors);
            ValidateSeconds(ability.CooldownSeconds, AbilityContentRules.MaximumCooldownSeconds, path + ".cooldownSeconds", errors);
            if (ability.GlobalCooldown == null)
            {
                errors.Add(path + ".globalCooldown is required.");
            }

            if (ability.UsableWhileMoving == null)
            {
                errors.Add(path + ".usableWhileMoving is required.");
            }

            if (ability.Effects == null
                || ability.Effects.Length < AbilityContentRules.MinimumEffects
                || ability.Effects.Length > AbilityContentRules.MaximumEffects)
            {
                errors.Add(path + ".effects must hold between " + AbilityContentRules.MinimumEffects + " and "
                    + AbilityContentRules.MaximumEffects + " effects.");
                return;
            }

            for (var index = 0; index < ability.Effects.Length; index++)
            {
                ValidateEffect(
                    ability,
                    ability.Effects[index],
                    path + ".effects[" + Index(index) + "]",
                    combatStyleKnown,
                    targetRuleKnown,
                    requirementStyles,
                    errors);
            }
        }

        // The combat styles of the weapons that the requirement allows, or null when it allows
        // none, is invalid, or names families that cannot be looked up.
        private static HashSet<string> ValidateWeaponRequirement(
            AbilityWeaponRequirementAuthoringEntry requirement,
            string path,
            IReadOnlyDictionary<string, string> familyStyles,
            List<string> errors)
        {
            if (requirement == null)
            {
                return null;
            }

            if ((requirement.CombatStyle == null) == (requirement.WeaponFamilies == null))
            {
                errors.Add(path + " must name exactly one of combatStyle and weaponFamilies.");
                return null;
            }

            if (requirement.CombatStyle != null)
            {
                if (!CombatStyleIds.IsKnown(requirement.CombatStyle))
                {
                    errors.Add(path + ".combatStyle " + Unsupported(requirement.CombatStyle));
                    return null;
                }

                return new HashSet<string>(StringComparer.Ordinal) { requirement.CombatStyle };
            }

            var families = requirement.WeaponFamilies;
            if (families.Length < 1 || families.Length > AbilityContentRules.MaximumWeaponFamilies)
            {
                errors.Add(path + ".weaponFamilies must name between 1 and "
                    + AbilityContentRules.MaximumWeaponFamilies + " weapon families.");
            }

            var styles = familyStyles == null ? null : new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < families.Length; index++)
            {
                var family = families[index];
                var familyPath = path + ".weaponFamilies[" + Index(index) + "]";
                if (!IsIdentifier(family))
                {
                    errors.Add(familyPath + " must be a content identifier.");
                    styles = null;
                }
                else if (!seen.Add(family))
                {
                    errors.Add(path + ".weaponFamilies contains duplicate id '" + family + "'.");
                }
                else if (familyStyles != null)
                {
                    if (familyStyles.TryGetValue(family, out var style))
                    {
                        styles?.Add(style);
                    }
                    else
                    {
                        errors.Add(familyPath + " names unknown weapon family '" + family + "'.");
                        styles = null;
                    }
                }
            }

            return styles;
        }

        private static void ValidateRange(AbilityAuthoringEntry ability, string path, List<string> errors)
        {
            var range = ability.Range;
            if (AbilityTargetRuleIds.UsesCasterOnly(ability.TargetRule))
            {
                if (range != null)
                {
                    errors.Add(path + ".range must be null, because target rule '" + ability.TargetRule + "' has no target.");
                }

                return;
            }

            if (range == null)
            {
                errors.Add(path + ".range is required.");
                return;
            }

            switch (range.Kind)
            {
                case AbilityRangeKindIds.Weapon:
                    if (range.Distance != null)
                    {
                        errors.Add(path + ".range.distance must be left out for a weapon range.");
                    }

                    if (ability.WeaponRequirement == null)
                    {
                        errors.Add(path + ".range is the weapon's range, so it needs a weaponRequirement.");
                    }

                    break;
                case AbilityRangeKindIds.Fixed:
                    if (range.Distance == null)
                    {
                        errors.Add(path + ".range.distance is required.");
                    }
                    else if (!CombatContentRules.IsValidAttackRange(range.Distance.Value))
                    {
                        errors.Add(path + ".range.distance must be above 0 and at most "
                            + Number(CombatContentRules.MaximumAttackRangeMetres) + ".");
                    }

                    break;
                default:
                    errors.Add(path + ".range.kind " + Unsupported(range.Kind));
                    break;
            }
        }

        private static void ValidateEffect(
            AbilityAuthoringEntry ability,
            AbilityEffectAuthoringEntry effect,
            string path,
            bool combatStyleKnown,
            bool targetRuleKnown,
            HashSet<string> requirementStyles,
            List<string> errors)
        {
            if (effect == null)
            {
                errors.Add(path + " is required.");
                return;
            }

            var damage = string.Equals(effect.Kind, AbilityEffectKindIds.Damage, StringComparison.Ordinal);
            var heal = string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal);
            if (string.Equals(effect.Kind, AbilityEffectKindIds.RestoreMana, StringComparison.Ordinal))
            {
                errors.Add(path + ".kind '" + AbilityEffectKindIds.RestoreMana + "' is only for a consumable.");
            }
            else if (!damage && !heal)
            {
                errors.Add(path + ".kind " + Unsupported(effect.Kind));
            }

            if (!AbilityEffectRecipientIds.IsKnown(effect.Recipient))
            {
                errors.Add(path + ".recipient " + Unsupported(effect.Recipient));
            }
            else if (targetRuleKnown)
            {
                ValidateRecipient(ability.TargetRule, effect, damage, heal, path, errors);
            }

            var amount = ValidateAmount(effect.Amount, path + ".amount", errors);
            if (damage)
            {
                if (!DamageTypeIds.IsKnown(effect.DamageType))
                {
                    errors.Add(path + ".damageType must be one of " + string.Join(", ", DamageTypeIds.All) + ".");
                }

                if (string.Equals(ability.CombatStyle, AbilityCombatStyleIds.None, StringComparison.Ordinal))
                {
                    errors.Add(path + " deals damage, which needs a combat style, and the ability's combatStyle is 'none'.");
                }

                if (amount != null && amount.Stat != null && Array.IndexOf(DamageStats, amount.Stat) < 0)
                {
                    errors.Add(path + ".amount.stat must be one of " + string.Join(", ", DamageStats) + " for damage.");
                }
            }
            else if (heal)
            {
                if (effect.DamageType != null)
                {
                    errors.Add(path + ".damageType must be left out for a heal.");
                }

                if (amount != null
                    && amount.Stat != null
                    && !string.Equals(amount.Stat, GearStatIds.HealingPower, StringComparison.Ordinal))
                {
                    errors.Add(path + ".amount.stat must be " + GearStatIds.HealingPower + " for a heal.");
                }

                if (amount != null && amount.WeaponPercent > 0)
                {
                    errors.Add(path + ".amount.weaponPercent must be 0 for a heal.");
                }
            }

            if (amount == null || !(amount.WeaponPercent > 0))
            {
                return;
            }

            if (ability.WeaponRequirement == null)
            {
                errors.Add(path + ".amount.weaponPercent is a share of the weapon's damage, so it needs a weaponRequirement.");
                return;
            }

            // The weapon whose damage the share takes must attack with the ability's own style.
            if (damage && combatStyleKnown && requirementStyles != null)
            {
                foreach (var style in requirementStyles.OrderBy(value => value, StringComparer.Ordinal))
                {
                    if (!string.Equals(style, ability.CombatStyle, StringComparison.Ordinal))
                    {
                        errors.Add(path + ".amount.weaponPercent takes a share of a " + style
                            + " weapon, which does not match the ability's combatStyle '" + ability.CombatStyle + "'.");
                    }
                }
            }
        }

        private static void ValidateRecipient(
            string targetRule,
            AbilityEffectAuthoringEntry effect,
            bool damage,
            bool heal,
            string path,
            List<string> errors)
        {
            // No target rule lets an ability damage its own caster.
            if (damage && string.Equals(effect.Recipient, AbilityEffectRecipientIds.Self, StringComparison.Ordinal))
            {
                errors.Add(path + " damages the caster; damage lands only on the target of a '"
                    + AbilityTargetRuleIds.Hostile + "' ability.");
                return;
            }

            if (!string.Equals(effect.Recipient, AbilityEffectRecipientIds.Target, StringComparison.Ordinal))
            {
                return;
            }

            if (AbilityTargetRuleIds.UsesCasterOnly(targetRule))
            {
                errors.Add(path + ".recipient must be 'self', because target rule '" + targetRule + "' has no target.");
            }
            else if (damage && !string.Equals(targetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal))
            {
                errors.Add(path + " damages the target, which needs target rule '" + AbilityTargetRuleIds.Hostile + "'.");
            }
            else if (heal && !string.Equals(targetRule, AbilityTargetRuleIds.FriendlyOrSelf, StringComparison.Ordinal))
            {
                errors.Add(path + " heals the target, which needs target rule '" + AbilityTargetRuleIds.FriendlyOrSelf + "'.");
            }
        }

        // The amount when every part is present, so the effect's own rules can read it.
        private static AbilityAmountAuthoringEntry ValidateAmount(
            AbilityAmountAuthoringEntry amount,
            string path,
            List<string> errors)
        {
            if (amount == null)
            {
                errors.Add(path + " is required.");
                return null;
            }

            var complete = ValidateWhole(amount.Base, AbilityContentRules.MaximumBaseAmount, path + ".base", errors);
            complete &= ValidateWhole(amount.WeaponPercent, AbilityContentRules.MaximumPercent, path + ".weaponPercent", errors);
            complete &= ValidateWhole(amount.StatPercent, AbilityContentRules.MaximumPercent, path + ".statPercent", errors);
            if (amount.Stat != null && Array.IndexOf(GearStatIds.All, amount.Stat) < 0)
            {
                errors.Add(path + ".stat names unknown stat '" + amount.Stat + "'.");
                complete = false;
            }

            if (!complete)
            {
                return null;
            }

            if (amount.Base == 0 && amount.WeaponPercent == 0 && amount.StatPercent == 0)
            {
                errors.Add(path + " must have a base, a weaponPercent, or a statPercent above 0.");
            }

            if (amount.Stat == null && amount.StatPercent > 0)
            {
                errors.Add(path + ".statPercent is a share of a stat, so it needs a stat.");
            }
            else if (amount.Stat != null && amount.StatPercent == 0)
            {
                errors.Add(path + ".stat needs a statPercent above 0.");
            }

            return amount;
        }

        private static bool ValidateWhole(int? value, int maximum, string path, List<string> errors)
        {
            if (value == null)
            {
                errors.Add(path + " is required.");
                return false;
            }

            if (value.Value < 0 || value.Value > maximum)
            {
                errors.Add(path + " must be between 0 and " + maximum + ".");
                return false;
            }

            return true;
        }

        private static void ValidateSeconds(float? value, float maximum, string path, List<string> errors)
        {
            if (value == null)
            {
                errors.Add(path + " is required.");
            }
            else if (!CombatContentRules.IsFinite(value.Value) || value.Value < 0f || value.Value > maximum)
            {
                errors.Add(path + " must be between 0 and " + Number(maximum) + ".");
            }
        }

        private static bool IsValidGlobalCooldown(float seconds)
        {
            return CombatContentRules.IsFinite(seconds)
                && seconds > 0f
                && seconds <= AbilityContentRules.MaximumGlobalCooldownSeconds;
        }

        private static AbilityDefinition CompileAbility(AbilityAuthoringEntry ability)
        {
            var requirement = ability.WeaponRequirement;
            return new AbilityDefinition
            {
                Id = ability.Id,
                CombatStyle = ability.CombatStyle,
                WeaponRequirement = new AbilityWeaponRequirementDefinition
                {
                    CombatStyle = requirement?.CombatStyle ?? string.Empty,
                    WeaponFamilies = (requirement?.WeaponFamilies ?? Array.Empty<string>())
                        .OrderBy(family => family, StringComparer.Ordinal)
                        .ToArray()
                },
                TargetRule = ability.TargetRule,
                Range = ability.Range == null
                    ? new AbilityRangeDefinition { Kind = AbilityRangeKindIds.None, Distance = 0f }
                    : new AbilityRangeDefinition { Kind = ability.Range.Kind, Distance = ability.Range.Distance ?? 0f },
                ManaCost = ability.ManaCost.Value,
                CastTimeSeconds = ability.CastTimeSeconds.Value,
                CooldownSeconds = ability.CooldownSeconds.Value,
                GlobalCooldown = ability.GlobalCooldown.Value,
                UsableWhileMoving = ability.UsableWhileMoving.Value,
                Effects = ability.Effects.Select(CompileEffect).ToArray()
            };
        }

        private static ConsumableDefinition CompileConsumable(ConsumableAuthoringEntry consumable)
        {
            return new ConsumableDefinition
            {
                ItemId = consumable.ItemId,
                CooldownGroup = consumable.CooldownGroup,
                CooldownSeconds = consumable.CooldownSeconds.Value,
                Effects = consumable.Effects.Select(CompileEffect).ToArray()
            };
        }

        private static AbilityEffectDefinition CompileEffect(AbilityEffectAuthoringEntry effect)
        {
            return new AbilityEffectDefinition
            {
                Kind = effect.Kind,
                Recipient = effect.Recipient,
                DamageType = effect.DamageType ?? string.Empty,
                Amount = new AbilityAmountDefinition
                {
                    Base = effect.Amount.Base.Value,
                    WeaponPercent = effect.Amount.WeaponPercent.Value,
                    Stat = effect.Amount.Stat ?? string.Empty,
                    StatPercent = effect.Amount.StatPercent.Value
                }
            };
        }

        private static string ComputeRevision(AbilityCatalogRuntimeDocument runtime)
        {
            byte[] data;
            using (var stream = new MemoryStream())
            {
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write("ability-catalog");
                    writer.Write(runtime.FormatVersion);
                    writer.Write(runtime.CatalogId);
                    writer.Write(runtime.GlobalCooldownSeconds);
                    writer.Write(runtime.Abilities.Length);
                    foreach (var ability in runtime.Abilities)
                    {
                        WriteAbility(writer, ability);
                    }

                    writer.Write(runtime.Consumables.Length);
                    foreach (var consumable in runtime.Consumables)
                    {
                        writer.Write(consumable.ItemId);
                        writer.Write(consumable.CooldownGroup);
                        writer.Write(consumable.CooldownSeconds);
                        WriteEffects(writer, consumable.Effects);
                    }
                }

                data = stream.ToArray();
            }

            return WorldActorCompiler.ComputeSha256Hex(data);
        }

        private static void WriteAbility(BinaryWriter writer, AbilityDefinition ability)
        {
            writer.Write(ability.Id);
            writer.Write(ability.CombatStyle);
            writer.Write(ability.WeaponRequirement.CombatStyle);
            writer.Write(ability.WeaponRequirement.WeaponFamilies.Length);
            foreach (var family in ability.WeaponRequirement.WeaponFamilies)
            {
                writer.Write(family);
            }

            writer.Write(ability.TargetRule);
            writer.Write(ability.Range.Kind);
            writer.Write(ability.Range.Distance);
            writer.Write(ability.ManaCost);
            writer.Write(ability.CastTimeSeconds);
            writer.Write(ability.CooldownSeconds);
            writer.Write(ability.GlobalCooldown);
            writer.Write(ability.UsableWhileMoving);
            WriteEffects(writer, ability.Effects);
        }

        private static void WriteEffects(BinaryWriter writer, AbilityEffectDefinition[] effects)
        {
            writer.Write(effects.Length);
            foreach (var effect in effects)
            {
                writer.Write(effect.Kind);
                writer.Write(effect.Recipient);
                writer.Write(effect.DamageType);
                writer.Write(effect.Amount.Base);
                writer.Write(effect.Amount.WeaponPercent);
                writer.Write(effect.Amount.Stat);
                writer.Write(effect.Amount.StatPercent);
            }
        }

        // Every weapon family of the item catalog with its combat style.
        private static Dictionary<string, string> WeaponFamilyStyles(ItemCatalogRuntimeDocument items)
        {
            var styles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var family in items.WeaponFamilies ?? Array.Empty<ItemWeaponFamilyEntry>())
            {
                if (family?.Id != null && family.CombatStyle != null)
                {
                    styles[family.Id] = family.CombatStyle;
                }
            }

            return styles;
        }

        // Every item definition of the item catalog by id.
        private static Dictionary<string, ItemDefinition> ItemDefinitions(ItemCatalogRuntimeDocument items)
        {
            var definitions = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
            foreach (var definition in items.Definitions ?? Array.Empty<ItemDefinition>())
            {
                if (definition?.Id != null)
                {
                    definitions[definition.Id] = definition;
                }
            }

            return definitions;
        }

        // A lower_snake name: lowercase letters, digits, and underscores, starting and ending with
        // a letter or digit.
        private static bool IsCooldownGroup(string value)
        {
            return !string.IsNullOrEmpty(value)
                && value.Length <= AbilityContentRules.MaximumCooldownGroupLength
                && value.All(character => (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '_')
                && value[0] != '_'
                && value[value.Length - 1] != '_';
        }

        private static void ValidateText(string value, int maximumLength, string path, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(path + " is required.");
                return;
            }

            if (!string.Equals(value, value.Trim(), StringComparison.Ordinal)
                || value.Length > maximumLength
                || value.Any(BreaksLine))
            {
                errors.Add(path + " must be one trimmed line of at most " + maximumLength + " characters.");
            }
        }

        // Control characters and the Unicode line and paragraph separators, which would break the
        // one line that a name and a tooltip description are.
        private static bool BreaksLine(char value)
        {
            if (char.IsControl(value))
            {
                return true;
            }

            var category = char.GetUnicodeCategory(value);
            return category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator;
        }

        // ability.<name>, where the name holds lowercase letters, digits, and underscores and
        // starts and ends with a letter or digit.
        internal static bool IsAbilityId(string value)
        {
            if (!IsIdentifier(value)
                || !value.StartsWith(AbilityCatalogFormat.IdPrefix, StringComparison.Ordinal)
                || value.Length == AbilityCatalogFormat.IdPrefix.Length)
            {
                return false;
            }

            var name = value.Substring(AbilityCatalogFormat.IdPrefix.Length);
            return name.All(character => (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '_')
                && name[0] != '_'
                && name[name.Length - 1] != '_';
        }

        private static bool IsIdentifier(string value)
        {
            return ContentLayout.IsValidDefinitionId(value);
        }

        private static string Unsupported(string value)
        {
            return "has unsupported value '" + value + "'.";
        }

        private static string Number(float value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Path(int index)
        {
            return "abilities[" + Index(index) + "]";
        }

        private static string ConsumablePath(int index)
        {
            return "consumables[" + Index(index) + "]";
        }

        private static string Index(int index)
        {
            return index.ToString(CultureInfo.InvariantCulture);
        }
    }
}
