using System;
using System.Globalization;
using Mmorpg.Client.Combat;
using Mmorpg.WorldData.Combat;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // How a slot of the ability bar or the action bar looks: the placeholder icon of an ability, a
    // flat tile in its combat style's color with the initials of its name, and the texts and
    // colors of the states that both bars share. Only a Ready slot draws its tile at full
    // brightness: a slot that cannot reach a target or lacks the mana dims its tile behind a
    // bright edge, a cooldown darkens it under the sweep and its seconds in place of the
    // initials, and an unavailable ability, or an item the character does not carry, turns grey
    // and dark. The slot whose ability the character casts wears a gold border over every state.
    public static class AbilityBarPresentation
    {
        public const float FlashSeconds = 0.3f;
        public const float DecimalBelowSeconds = 3f;

        public static readonly Color MeleeColor = new Color(0.58f, 0.27f, 0.18f, 1f);
        public static readonly Color RangedColor = new Color(0.27f, 0.50f, 0.25f, 1f);
        public static readonly Color MagicColor = new Color(0.30f, 0.33f, 0.70f, 1f);
        public static readonly Color OtherColor = new Color(0.38f, 0.40f, 0.43f, 1f);
        public static readonly Color SweepColor = new Color(0f, 0f, 0f, 0.6f);
        public static readonly Color DangerEdgeColor = new Color(1f, 0.22f, 0.16f, 1f);
        public static readonly Color NoManaEdgeColor = new Color(0.40f, 0.70f, 1f, 1f);
        public static readonly Color FlashColor = new Color(1f, 0.95f, 0.75f, 0.6f);
        public static readonly Color CastingEdgeColor = new Color(1f, 0.80f, 0.25f, 1f);

        // The share of its brightness a tile keeps behind an edge, under a running cooldown, and
        // when its ability is unavailable, which also drains its color.
        public const float EdgeBrightness = 0.55f;
        public const float CooldownBrightness = 0.4f;
        public const float UnavailableBrightness = 0.3f;

        // The counts an action bar slot shows most, made once.
        private const int CachedCounts = 100;

        // The tenths below DecimalBelowSeconds, made once, so a running cooldown allocates no text.
        private static readonly string[] Tenths = BuildTenths();

        private static readonly string[] Counts = BuildCounts();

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

        // The carried count of an action bar slot, from texts made once below CachedCounts.
        public static string CountText(int count)
        {
            var shown = Math.Max(0, count);
            return shown < CachedCounts ? Counts[shown] : shown.ToString(CultureInfo.InvariantCulture);
        }

        // The edge of a slot: a bright red while it cannot reach a target, a bright blue without
        // the mana, and none otherwise.
        public static Color EdgeColor(AbilitySlotStatus status)
        {
            switch (status)
            {
                case AbilitySlotStatus.OutOfRange:
                case AbilitySlotStatus.NoTarget:
                case AbilitySlotStatus.WrongTarget:
                    return DangerEdgeColor;
                case AbilitySlotStatus.NoMana:
                    return NoManaEdgeColor;
                default:
                    return Color.clear;
            }
        }

        // The tile of an ability in its combat style's color for the slot's state.
        public static Color TileColor(AbilitySlotStatus status, Color styleColor)
        {
            switch (status)
            {
                case AbilitySlotStatus.Empty:
                    return Color.clear;
                case AbilitySlotStatus.Ready:
                case AbilitySlotStatus.GlobalCooldown:
                    return styleColor;
                case AbilitySlotStatus.OnCooldown:
                    return Darker(styleColor, CooldownBrightness);
                case AbilitySlotStatus.Unavailable:
                    var grey = styleColor.grayscale;
                    return Darker(new Color(grey, grey, grey, 1f), UnavailableBrightness);
                default:
                    return Darker(styleColor, EdgeBrightness);
            }
        }

        // The initials give way to the seconds of a running cooldown.
        public static bool ShowsInitials(AbilitySlotStatus status)
        {
            return status != AbilitySlotStatus.Empty && status != AbilitySlotStatus.OnCooldown;
        }

        // The initials keep the tile's share of brightness.
        public static Color InitialsColor(AbilitySlotStatus status, Color textColor)
        {
            switch (status)
            {
                case AbilitySlotStatus.Ready:
                case AbilitySlotStatus.GlobalCooldown:
                    return textColor;
                case AbilitySlotStatus.Unavailable:
                    return Darker(textColor, 0.45f);
                default:
                    return Darker(textColor, 0.75f);
            }
        }

        // Every state but Ready and the global cooldown draws its tile darker than full.
        public static bool IsDimmed(AbilitySlotStatus status)
        {
            return status != AbilitySlotStatus.Ready
                && status != AbilitySlotStatus.GlobalCooldown
                && status != AbilitySlotStatus.Empty;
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

        private static Color Darker(Color color, float brightness)
        {
            return new Color(color.r * brightness, color.g * brightness, color.b * brightness, color.a);
        }

        private static string[] BuildCounts()
        {
            var texts = new string[CachedCounts];
            for (var index = 0; index < CachedCounts; index++)
            {
                texts[index] = index.ToString(CultureInfo.InvariantCulture);
            }

            return texts;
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
