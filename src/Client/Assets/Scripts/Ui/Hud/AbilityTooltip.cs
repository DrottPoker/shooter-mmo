using System;
using System.Globalization;
using System.Text;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The tooltip of an ability on the bar: its name, mana cost, range, whom a friendly ability
    // lands on, cast time, and cooldown, its description, and what each effect deals or heals. The
    // amount comes from AbilityAmounts, the worker's own formula, with the equipped weapon's
    // damage range and the character's stat from its stat sheet; without the weapon or the sheet
    // it names the formula in words. A heal names its formula beside its amount. A main
    // hand that does not meet the ability's weapon requirement counts as no weapon, since the
    // worker refuses the ability with it. The tooltip shows in the inventory tooltip's look,
    // above the bar, on hover only.
    public static class AbilityTooltip
    {
        // What the tooltip's numbers depend on besides the ability, so the shown text is built
        // again only when one of them changes.
        public readonly struct Inputs : IEquatable<Inputs>
        {
            public Inputs(bool hasWeapon, MainHandWeapon weapon, RealtimeOwnerCharacterStats stats)
            {
                HasWeapon = hasWeapon;
                Weapon = weapon;
                Stats = stats;
            }

            public bool HasWeapon { get; }

            public MainHandWeapon Weapon { get; }

            // The latest stat sheet, or null before the first.
            public RealtimeOwnerCharacterStats Stats { get; }

            // The inputs for one ability: a weapon that does not meet its requirement is none.
            public Inputs For(AbilityDefinition ability)
            {
                return HasWeapon && ability != null && !AbilitySlotRules.MeetsWeaponRequirement(ability, HasWeapon, Weapon)
                    ? new Inputs(false, default(MainHandWeapon), Stats)
                    : this;
            }

            public bool Equals(Inputs other)
            {
                return HasWeapon == other.HasWeapon
                    && Weapon.MinimumDamage == other.Weapon.MinimumDamage
                    && Weapon.MaximumDamage == other.Weapon.MaximumDamage
                    && Mathf.Approximately(Weapon.Range, other.Weapon.Range)
                    && ReferenceEquals(Stats, other.Stats);
            }
        }

        public static string Text(ClientAbilityCatalog catalog, AbilityDefinition ability, in Inputs loadout, UiTheme theme)
        {
            if (catalog == null || ability == null)
            {
                return string.Empty;
            }

            var inputs = loadout.For(ability);

            var texts = catalog.Texts;
            var builder = new StringBuilder(256);
            builder.Append("<b>").Append(catalog.GetDisplayName(ability.Id)).Append("</b>");
            AppendLine(builder, CostText(ability, texts));
            var range = RangeText(ability, inputs, texts);
            if (range.Length > 0)
            {
                AppendLine(builder, range);
            }

            var recipients = TargetText(ability, texts);
            if (recipients.Length > 0)
            {
                AppendLine(builder, recipients);
            }

            AppendLine(builder, CastText(ability, texts));
            if (ability.CooldownSeconds > 0f)
            {
                AppendLine(builder, CooldownText(ability, texts));
            }

            var description = catalog.GetDescription(ability.Id);
            var muted = theme != null ? UiFactory.ColorTag(theme.MutedTextColor) : string.Empty;
            if (description.Length > 0)
            {
                builder.Append('\n').Append('\n');
                if (muted.Length > 0)
                {
                    builder.Append("<color=").Append(muted).Append('>');
                }

                builder.Append(description);
                if (muted.Length > 0)
                {
                    builder.Append("</color>");
                }
            }

            var effects = ability.Effects ?? Array.Empty<AbilityEffectDefinition>();
            for (var index = 0; index < effects.Length; index++)
            {
                var effect = effects[index];
                if (effect?.Amount != null)
                {
                    AppendLine(builder, EffectText(ability, effect, inputs, texts));
                }
            }

            return builder.ToString();
        }

        // The mana an ability costs, or that it costs nothing.
        public static string CostText(AbilityDefinition ability, TextCatalog texts)
        {
            return ability.ManaCost > 0
                ? texts.Format("ui/abilities/mana-cost", Number("mana", ability.ManaCost))
                : texts.Get("ui/abilities/no-cost");
        }

        // The cast time of an ability, or Instant.
        public static string CastText(AbilityDefinition ability, TextCatalog texts)
        {
            return ability.CastTimeSeconds > 0f
                ? texts.Format("ui/abilities/cast-time", Decimal("seconds", ability.CastTimeSeconds))
                : texts.Get("ui/abilities/instant");
        }

        // The cooldown of an ability, or that it has none.
        public static string CooldownText(AbilityDefinition ability, TextCatalog texts)
        {
            return ability.CooldownSeconds > 0f
                ? texts.Format("ui/abilities/cooldown", Decimal("seconds", ability.CooldownSeconds))
                : texts.Get("ui/abilities/no-cooldown");
        }

        // Whom the ability lands on, for a friendly ability; empty for every other.
        public static string TargetText(AbilityDefinition ability, TextCatalog texts)
        {
            return string.Equals(ability.TargetRule, AbilityTargetRuleIds.FriendlyOrSelf, StringComparison.Ordinal)
                ? texts.Get("ui/abilities/target-friendly-or-self")
                : string.Empty;
        }

        // One effect: the amount as a range of whole numbers, or one number when the range is
        // one, or the formula in words when the client lacks the weapon or the stat it needs. A
        // heal of one number adds its formula in parentheses.
        public static string EffectText(
            AbilityDefinition ability,
            AbilityEffectDefinition effect,
            in Inputs loadout,
            TextCatalog texts)
        {
            var inputs = loadout.For(ability);
            var heal = string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal);
            var amount = effect.Amount;
            if (TryRange(ability, amount, inputs, out var range))
            {
                if (range.Minimum == range.Maximum)
                {
                    return heal
                        ? texts.Format(
                            "ui/abilities/heal-parts",
                            Number("amount", range.Minimum),
                            MessageArgument.Text("formula", Formula(amount, texts)))
                        : texts.Format("ui/abilities/damage", Number("amount", range.Minimum));
                }

                return texts.Format(
                    heal ? "ui/abilities/heal-range" : "ui/abilities/damage-range",
                    Number("minimum", range.Minimum),
                    Number("maximum", range.Maximum));
            }

            return texts.Format(
                heal ? "ui/abilities/heal-formula" : "ui/abilities/damage-formula",
                MessageArgument.Text("formula", Formula(amount, texts)));
        }

        // The amount over the weapon's damage range with the character's stat. A Ranged
        // ability's roll adds the arrow's, which the client does not resolve, so its weapon share
        // is named in words.
        public static bool TryRange(
            AbilityDefinition ability,
            AbilityAmountDefinition amount,
            in Inputs inputs,
            out AbilityAmountRange range)
        {
            range = default(AbilityAmountRange);
            var needsWeapon = amount.WeaponPercent > 0;
            var needsStat = amount.StatPercent > 0 && !string.IsNullOrEmpty(amount.Stat);
            if (needsWeapon
                && (!inputs.HasWeapon
                    || string.Equals(ability.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal)))
            {
                return false;
            }

            var statValue = 0;
            if (needsStat && !TryGetStat(inputs.Stats, amount.Stat, out statValue))
            {
                return false;
            }

            range = needsWeapon
                ? AbilityAmounts.Range(amount, inputs.Weapon.MinimumDamage, inputs.Weapon.MaximumDamage, statValue)
                : AbilityAmounts.Range(amount, 0, 0, statValue);
            return true;
        }

        // The formula in words, such as "150% of weapon damage + 40% of Melee Power".
        public static string Formula(AbilityAmountDefinition amount, TextCatalog texts)
        {
            string formula = null;
            if (amount.Base > 0)
            {
                formula = amount.Base.ToString(CultureInfo.InvariantCulture);
            }

            if (amount.WeaponPercent > 0)
            {
                formula = Plus(formula, texts.Format("ui/abilities/formula-weapon", Number("percent", amount.WeaponPercent)), texts);
            }

            if (amount.StatPercent > 0 && !string.IsNullOrEmpty(amount.Stat))
            {
                formula = Plus(
                    formula,
                    texts.Format(
                        "ui/abilities/formula-stat",
                        Number("percent", amount.StatPercent),
                        MessageArgument.TextKey("stat", TextKeys.StatName(amount.Stat))),
                    texts);
            }

            return formula ?? "0";
        }

        private static string RangeText(AbilityDefinition ability, in Inputs inputs, TextCatalog texts)
        {
            var kind = ability.Range?.Kind;
            if (string.Equals(kind, AbilityRangeKindIds.Weapon, StringComparison.Ordinal) && !inputs.HasWeapon)
            {
                return texts.Get("ui/abilities/weapon-range");
            }

            var range = AbilitySlotRules.RangeOf(ability, inputs.HasWeapon, inputs.Weapon);
            return range.HasValue
                ? texts.Format("ui/abilities/range", Decimal("range", range.Value))
                : string.Empty;
        }

        private static bool TryGetStat(RealtimeOwnerCharacterStats sheet, string statId, out int value)
        {
            value = 0;
            if (sheet?.Stats == null)
            {
                return false;
            }

            for (var index = 0; index < sheet.Stats.Length; index++)
            {
                if (string.Equals(sheet.Stats[index].StatId, statId, StringComparison.Ordinal))
                {
                    value = sheet.Stats[index].Value;
                    return true;
                }
            }

            // The sheet lists every stat of the stat catalog, so a stat it lacks is unknown here.
            return false;
        }

        private static string Plus(string first, string second, TextCatalog texts)
        {
            return first == null
                ? second
                : texts.Format("ui/abilities/formula-plus", MessageArgument.Text("first", first), MessageArgument.Text("second", second));
        }

        private static void AppendLine(StringBuilder builder, string line)
        {
            builder.Append('\n').Append(line);
        }

        private static MessageArgument Number(string name, long value)
        {
            return MessageArgument.Text(name, value.ToString(CultureInfo.InvariantCulture));
        }

        private static MessageArgument Decimal(string name, float value)
        {
            return MessageArgument.Text(name, value.ToString("0.##", CultureInfo.InvariantCulture));
        }
    }
}
