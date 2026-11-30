using System;
using System.Collections.Generic;

namespace Mmorpg.WorldData.Combat
{
    public static class CombatRulesFormat
    {
        public const int Version = 5;
        public const string FileName = "combat-rules.json";
        public const string DirectoryName = "combat";

        public const int MinimumPowerPerDamagePerSecond = 1;
        public const int MaximumPowerPerDamagePerSecond = 1000;
        public const int MaximumCriticalDamageBonusPercent = 1000;
        public const int MaximumBlockReductionPercent = 100;
        public const int MinimumArmorHitFactor = 1;
        public const int MaximumArmorHitFactor = 100;

        public const float MaximumRespawnDelaySeconds = 300f;
        public const float MaximumCombatTimeoutSeconds = 600f;
        public const float MaximumEquipmentLockoutSeconds = 30f;
        public const float MinimumAmmunitionBatchIntervalSeconds = 0.5f;
        public const float MaximumAmmunitionBatchIntervalSeconds = 60f;
        public const float MinimumKillCreditRangeMeters = 1f;
        public const float MaximumKillCreditRangeMeters = 1000f;
        public const int MaximumRuleSets = 64;
        public const int MaximumRuleSetIdLength = 128;
    }

    // The worker-side combat rules that are not item or actor data: the character's death
    // timing, regeneration, the equipment lockout, ammunition batching, the range of a Mob's
    // kill credit, how the stats count in a hit, and what each Shard rule set allows. A
    // character's health and mana are stats of the item catalog's stat catalog. The worker reads
    // this file next to world.json. Every number defaults to -1, which the validator refuses, so a
    // field that the file leaves out is refused instead of read as 0.
    [Serializable]
    public sealed class CombatRulesDocument
    {
        public int formatVersion = -1;
        public PlayerCombatRulesDocument player = new PlayerCombatRulesDocument();
        public AmmunitionRulesDocument ammunition = new AmmunitionRulesDocument();
        public MobRulesDocument mobs = new MobRulesDocument();
        public CombatStatRulesDocument stats;
        public List<ShardRuleSetDocument> ruleSets = new List<ShardRuleSetDocument>();
    }

    [Serializable]
    public sealed class PlayerCombatRulesDocument
    {
        // A dead character respawns at the World spawn this long after it died.
        public float respawnDelaySeconds = -1f;

        // A combatant stays in combat this long after its last attack or hit.
        public float combatTimeoutSeconds = -1f;

        // Out of combat a character regains this much health and mana every second.
        public int healthRegenerationPerSecond = -1;
        public int manaRegenerationPerSecond = -1;

        // Attacks wait this long after the item in an equipment slot changed.
        public float equipmentLockoutSeconds = -1f;
    }

    [Serializable]
    public sealed class AmmunitionRulesDocument
    {
        // Spent arrows commit at most this long after the first uncommitted shot.
        public float batchIntervalSeconds = -1f;
    }

    [Serializable]
    public sealed class MobRulesDocument
    {
        // A dying Mob credits its tagger or contributors only within this distance of it.
        public float killCreditRangeMeters = -1f;
    }

    [Serializable]
    public sealed class CombatStatRulesDocument
    {
        // This much Power of an attack's combat style adds 1 damage per second.
        public int powerPerDamagePerSecond = -1;

        // A critical hit deals this much more damage, in percent.
        public int criticalDamageBonusPercent = -1;

        // A blocked hit loses this share of its damage, in percent.
        public int blockReductionPercent = -1;

        // Armor and Magic Defense take the share defense / (defense + this x the hit) off a hit.
        public int armorHitFactor = -1;
    }

    [Serializable]
    public sealed class ShardRuleSetDocument
    {
        public string id = string.Empty;
        public bool playerVersusPlayer;
    }

    public sealed class CombatRulesValidationException : Exception
    {
        public CombatRulesValidationException(string message)
            : base(message)
        {
        }
    }

    public static class CombatRulesValidator
    {
        public static void Validate(CombatRulesDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            if (document.formatVersion != CombatRulesFormat.Version)
            {
                throw new CombatRulesValidationException("Combat rules format version is unsupported.");
            }

            var player = document.player
                ?? throw new CombatRulesValidationException("Player combat rules are required.");
            ValidateSeconds(player.respawnDelaySeconds, 0f, CombatRulesFormat.MaximumRespawnDelaySeconds, "Player.RespawnDelaySeconds");
            ValidateSeconds(player.combatTimeoutSeconds, 0f, CombatRulesFormat.MaximumCombatTimeoutSeconds, "Player.CombatTimeoutSeconds");

            // The maximums follow the gear, so a step is bounded by the largest maximum content allows.
            ValidateAmount(player.healthRegenerationPerSecond, CombatContentRules.MaximumHealth, "Player.HealthRegenerationPerSecond");
            ValidateAmount(player.manaRegenerationPerSecond, CombatContentRules.MaximumMana, "Player.ManaRegenerationPerSecond");

            ValidateSeconds(
                player.equipmentLockoutSeconds,
                0f,
                CombatRulesFormat.MaximumEquipmentLockoutSeconds,
                "Player.EquipmentLockoutSeconds");
            var ammunition = document.ammunition
                ?? throw new CombatRulesValidationException("Ammunition rules are required.");
            ValidateSeconds(
                ammunition.batchIntervalSeconds,
                CombatRulesFormat.MinimumAmmunitionBatchIntervalSeconds,
                CombatRulesFormat.MaximumAmmunitionBatchIntervalSeconds,
                "Ammunition.BatchIntervalSeconds");
            var mobs = document.mobs
                ?? throw new CombatRulesValidationException("Mob rules are required.");
            if (!CombatContentRules.IsFinite(mobs.killCreditRangeMeters)
                || mobs.killCreditRangeMeters < CombatRulesFormat.MinimumKillCreditRangeMeters
                || mobs.killCreditRangeMeters > CombatRulesFormat.MaximumKillCreditRangeMeters)
            {
                throw new CombatRulesValidationException(
                    "Mobs.KillCreditRangeMeters must be between "
                    + CombatRulesFormat.MinimumKillCreditRangeMeters
                    + " and "
                    + CombatRulesFormat.MaximumKillCreditRangeMeters
                    + " meters.");
            }

            var stats = document.stats
                ?? throw new CombatRulesValidationException("Stat rules are required.");
            ValidateRange(
                stats.powerPerDamagePerSecond,
                CombatRulesFormat.MinimumPowerPerDamagePerSecond,
                CombatRulesFormat.MaximumPowerPerDamagePerSecond,
                "Stats.PowerPerDamagePerSecond");
            ValidateRange(
                stats.criticalDamageBonusPercent,
                0,
                CombatRulesFormat.MaximumCriticalDamageBonusPercent,
                "Stats.CriticalDamageBonusPercent");
            ValidateRange(
                stats.blockReductionPercent,
                0,
                CombatRulesFormat.MaximumBlockReductionPercent,
                "Stats.BlockReductionPercent");
            ValidateRange(
                stats.armorHitFactor,
                CombatRulesFormat.MinimumArmorHitFactor,
                CombatRulesFormat.MaximumArmorHitFactor,
                "Stats.ArmorHitFactor");
            ValidateRuleSets(document.ruleSets);
        }

        private static void ValidateRuleSets(List<ShardRuleSetDocument> ruleSets)
        {
            if (ruleSets == null || ruleSets.Count == 0 || ruleSets.Count > CombatRulesFormat.MaximumRuleSets)
            {
                throw new CombatRulesValidationException(
                    "RuleSets must hold between 1 and " + CombatRulesFormat.MaximumRuleSets + " rule sets.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            string previous = null;
            foreach (var ruleSet in ruleSets)
            {
                if (ruleSet == null || !IsRuleSetId(ruleSet.id))
                {
                    throw new CombatRulesValidationException(
                        "Every rule set needs a lowercase id of letters, digits, dots, hyphens, and underscores.");
                }

                if (!ids.Add(ruleSet.id))
                {
                    throw new CombatRulesValidationException("Rule set " + ruleSet.id + " is defined more than once.");
                }

                if (previous != null && string.CompareOrdinal(previous, ruleSet.id) > 0)
                {
                    throw new CombatRulesValidationException("Rule sets must be sorted by id.");
                }

                previous = ruleSet.id;
            }
        }

        private static void ValidateAmount(int value, int maximum, string name)
        {
            ValidateRange(value, 0, maximum, name);
        }

        private static void ValidateRange(int value, int minimum, int maximum, string name)
        {
            if (value < minimum || value > maximum)
            {
                throw new CombatRulesValidationException(name + " must be between " + minimum + " and " + maximum + ".");
            }
        }

        private static void ValidateSeconds(float value, float minimum, float maximum, string name)
        {
            if (!CombatContentRules.IsFinite(value) || value < minimum || value > maximum)
            {
                throw new CombatRulesValidationException(
                    name + " must be between " + minimum + " and " + maximum + " seconds.");
            }
        }

        private static bool IsRuleSetId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > CombatRulesFormat.MaximumRuleSetIdLength)
            {
                return false;
            }

            foreach (var character in value)
            {
                var valid = (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '.'
                    || character == '-'
                    || character == '_';
                if (!valid)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
