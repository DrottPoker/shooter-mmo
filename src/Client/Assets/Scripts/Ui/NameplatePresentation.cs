using System.Globalization;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The rules of the nameplates over Mobs: which Mobs show one, the color of the health bar,
    // and its texts. Everything here reads authoritative state only.
    public static class NameplatePresentation
    {
        // Every living Mob this near the local character shows its nameplate.
        public const float MobRangeMetres = 40f;

        // How long the bar and its numbers take to reach a new health value.
        public const float HealthSlideSeconds = 0.3f;

        // A nameplate is full size within this distance and grows toward it from FarScale at the
        // edge of the range, so a far Mob's nameplate is smaller.
        public const float FullSizeDistanceMetres = 10f;
        public const float FarScale = 0.55f;

        // Red for a Mob that attacks the players it detects, yellow for one that fights only once
        // it is damaged, green for a passive Mob, and grey for one another player tagged.
        public static readonly Color AggressiveColor = new Color(0.86f, 0.16f, 0.12f, 1f);
        public static readonly Color DefensiveColor = new Color(0.95f, 0.78f, 0.12f, 1f);
        public static readonly Color PassiveColor = new Color(0.35f, 0.83f, 0.48f, 1f);
        public static readonly Color TaggedColor = new Color(0.55f, 0.55f, 0.55f, 1f);

        // A Mob without a known aggression shows as aggressive, the safe assumption.
        public static Color MobHealthColor(RealtimeWorldActorAggression aggression, bool taggedByOther = false)
        {
            if (taggedByOther)
            {
                return TaggedColor;
            }

            if (aggression == RealtimeWorldActorAggression.Passive)
            {
                return PassiveColor;
            }

            return aggression == RealtimeWorldActorAggression.Defensive
                ? DefensiveColor
                : AggressiveColor;
        }

        // A Mob that a player other than the local one tagged.
        public static bool IsTaggedByOther(ulong taggedByEntityId, ulong localEntityId)
        {
            return taggedByEntityId != 0 && taggedByEntityId != localEntityId;
        }

        public static string HealthText(int health, int maximumHealth)
        {
            return health.ToString(CultureInfo.InvariantCulture)
                + "/" + maximumHealth.ToString(CultureInfo.InvariantCulture);
        }

        public static string LevelText(int level)
        {
            return level > 0 ? level.ToString(CultureInfo.InvariantCulture) : string.Empty;
        }

        // A Mob at or below the highest level that gives the character no experience, as the
        // worker's progression names it. Before the first progression no Mob counts, and at the
        // highest level, where the bound is the highest integer, every Mob does.
        public static bool GivesNoExperience(int mobLevel, RealtimeOwnerProgressionChanged progression)
        {
            return progression != null
                && mobLevel > 0
                && mobLevel <= progression.HighestMobLevelWithoutExperience;
        }

        // The size of a nameplate at a distance from the local character.
        public static float MobNameplateScale(float distance)
        {
            var nearness = Mathf.InverseLerp(MobRangeMetres, FullSizeDistanceMetres, distance);
            return Mathf.Lerp(FarScale, 1f, nearness);
        }

        // A living Mob within range of the local character shows its nameplate, whatever its health.
        public static bool ShowsMobNameplate(float sqrDistance, RealtimeCombatLifeState lifeState)
        {
            return lifeState != RealtimeCombatLifeState.Dead
                && sqrDistance <= MobRangeMetres * MobRangeMetres;
        }
    }
}
