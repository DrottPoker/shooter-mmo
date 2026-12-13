using System;
using System.Globalization;
using Mmorpg.Client.Combat;
using Mmorpg.WorldData.Combat;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // How a slot of the ability bar looks: the placeholder icon of an ability, a flat tile in its
    // combat style's color with the initials of its name, and the texts and colors of its states.
    public static class AbilityBarPresentation
    {
        public const float FlashSeconds = 0.3f;
        public const float DecimalBelowSeconds = 3f;

        public static readonly Color MeleeColor = new Color(0.58f, 0.27f, 0.18f, 1f);
        public static readonly Color RangedColor = new Color(0.27f, 0.50f, 0.25f, 1f);
        public static readonly Color MagicColor = new Color(0.30f, 0.33f, 0.70f, 1f);
        public static readonly Color OtherColor = new Color(0.38f, 0.40f, 0.43f, 1f);
        public static readonly Color SweepColor = new Color(0f, 0f, 0f, 0.65f);
        public static readonly Color NoManaEdgeColor = new Color(0.27f, 0.55f, 1f, 1f);
        public static readonly Color FlashColor = new Color(1f, 0.95f, 0.75f, 0.6f);
        public const float DimmedAlpha = 0.4f;

        // The tenths below DecimalBelowSeconds, made once, so a running cooldown allocates no text.
        private static readonly string[] Tenths = BuildTenths();

        public static Color StyleColor(string combatStyle)
        {
            if (string.Equals(combatStyle, CombatStyleIds.Melee, StringComparison.Ordinal))
            {
                return MeleeColor;
            }

            if (string.Equals(combatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal))
            {
                return RangedColor;
            }

            return string.Equals(combatStyle, CombatStyleIds.Magic, StringComparison.Ordinal) ? MagicColor : OtherColor;
        }

        // The first letters of the name's first two words, or the first two letters of a name of
        // one word: Fire Bolt is FB, Mend is ME.
        public static string Initials(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            var words = name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                return (words[0].Substring(0, 1) + words[1].Substring(0, 1)).ToUpperInvariant();
            }

            var word = words[0];
            return word.Substring(0, Math.Min(2, word.Length)).ToUpperInvariant();
        }

        // The seconds a cooldown has left: with one decimal below DecimalBelowSeconds, from texts
        // made once, and in whole seconds, rounded up, above it, which makes a new text; a slot
        // keeps that text while its second lasts.
        public static string CooldownText(float remainingSeconds)
        {
            if (remainingSeconds <= 0f)
            {
                return string.Empty;
            }

            if (remainingSeconds < DecimalBelowSeconds)
            {
                var tenths = Mathf.Clamp(Mathf.CeilToInt(remainingSeconds * 10f), 1, Tenths.Length - 1);
                return Tenths[tenths];
            }

            return Mathf.CeilToInt(remainingSeconds).ToString(CultureInfo.InvariantCulture);
        }

        // The edge of a slot: red while it cannot reach a target, blue without the mana, and none
        // otherwise.
        public static Color EdgeColor(AbilitySlotStatus status, Color dangerColor)
        {
            switch (status)
            {
                case AbilitySlotStatus.OutOfRange:
                case AbilitySlotStatus.NoTarget:
                case AbilitySlotStatus.WrongTarget:
                    return dangerColor;
                case AbilitySlotStatus.NoMana:
                    return NoManaEdgeColor;
                default:
                    return Color.clear;
            }
        }

        public static bool IsDimmed(AbilitySlotStatus status)
        {
            return status == AbilitySlotStatus.Unavailable || status == AbilitySlotStatus.NoMana;
        }

        // The cooldown and the global cooldown both sweep; only the cooldown shows its seconds.
        public static bool Sweeps(AbilitySlotStatus status)
        {
            return status == AbilitySlotStatus.OnCooldown || status == AbilitySlotStatus.GlobalCooldown;
        }

        // The flash after a use fades over FlashSeconds.
        public static float FlashAlpha(float sinceUse)
        {
            return sinceUse < 0f || sinceUse >= FlashSeconds ? 0f : 1f - (sinceUse / FlashSeconds);
        }

        private static string[] BuildTenths()
        {
            var count = Mathf.RoundToInt(DecimalBelowSeconds * 10f);
            var texts = new string[count + 1];
            for (var index = 0; index <= count; index++)
            {
                texts[index] = (index / 10f).ToString("0.0", CultureInfo.InvariantCulture);
            }

            return texts;
        }
    }
}
