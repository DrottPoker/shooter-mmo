using System.Globalization;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Labels and values for the combat HUD and the health bars over the world. Everything here
    // reads authoritative combat state only.
    public static class CombatHudPresentation
    {
        public const string UnknownStatusKey = "ui/combat/unknown-status";
        public static readonly Color NormalDamageColor = Color.white;
        public static readonly Color ManaColor = new Color(0.27f, 0.55f, 1f, 1f);

        // A dodge shows its word in a neutral light grey, and a critical hit's number is larger.
        public static readonly Color DodgedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
        public const float NormalDamageScale = 1f;
        public const float CriticalDamageScale = 1.4f;

        // A heal's number rises in green, as health does.
        public static readonly Color HealColor = new Color(0.35f, 0.9f, 0.4f, 1f);

        // A short label for every attack status the worker reports. An idle character shows
        // none: it does nothing worth a word, whether a target is selected or not.
        public static string AttackStatusLabel(RealtimeCombatAttackStatus status, TextCatalog texts)
        {
            return status == RealtimeCombatAttackStatus.Idle ? string.Empty : texts.Get(AttackStatusKey(status));
        }

        // The relation colors of the theme are translucent for the ring on the ground; an edge
        // of the HUD draws them opaque.
        public static Color Opaque(Color color)
        {
            color.a = 1f;
            return color;
        }

        private static string AttackStatusKey(RealtimeCombatAttackStatus status)
        {
            switch (status)
            {
                case RealtimeCombatAttackStatus.Attacking:
                    return "ui/combat/status-attacking";
                case RealtimeCombatAttackStatus.Moving:
                    return "ui/combat/status-moving";
                case RealtimeCombatAttackStatus.OutOfRange:
                    return "ui/combat/status-out-of-range";
                case RealtimeCombatAttackStatus.LineOfSightBlocked:
                    return "ui/combat/status-no-line-of-sight";
                case RealtimeCombatAttackStatus.EquipmentLockout:
                    return "ui/combat/status-equipment-changed";
                case RealtimeCombatAttackStatus.WeaponMissing:
                    return "ui/combat/status-no-weapon";
                case RealtimeCombatAttackStatus.AmmunitionMissing:
                    return "ui/combat/status-no-ammunition";
                case RealtimeCombatAttackStatus.AmmunitionIncompatible:
                    return "ui/combat/status-wrong-ammunition";
                case RealtimeCombatAttackStatus.NotEnoughMana:
                    return "ui/combat/status-not-enough-mana";
                case RealtimeCombatAttackStatus.Dead:
                    return "ui/combat/status-dead";
                default:
                    return UnknownStatusKey;
            }
        }

        public static string HealthText(int health, int maximumHealth)
        {
            return health.ToString(CultureInfo.InvariantCulture)
                + " / " + maximumHealth.ToString(CultureInfo.InvariantCulture);
        }

        public static float HealthFraction(int health, int maximumHealth)
        {
            return maximumHealth <= 0 ? 0f : Mathf.Clamp01(health / (float)maximumHealth);
        }

        // Mana uses the health format; a character without mana shows none.
        public static string ManaText(int mana, int maximumMana, TextCatalog texts)
        {
            return maximumMana > 0
                ? texts.Format(
                    "ui/combat/mana",
                    MessageArgument.Text("mana", mana.ToString(CultureInfo.InvariantCulture)),
                    MessageArgument.Text("maximum", maximumMana.ToString(CultureInfo.InvariantCulture)))
                : texts.Get("ui/combat/no-mana");
        }

        // Green while healthy, amber below half, red below a quarter.
        public static Color HealthColor(float fraction)
        {
            if (fraction <= 0.25f)
            {
                return UiPanelStyle.Default.DangerColor;
            }

            return fraction <= 0.5f ? UiPanelStyle.Default.WarningColor : UiPanelStyle.Default.SuccessColor;
        }

        // A health bar shows over a living combatant that has lost health.
        public static bool ShowsHealthBar(int health, int maximumHealth, RealtimeCombatLifeState lifeState)
        {
            return lifeState != RealtimeCombatLifeState.Dead
                && maximumHealth > 0
                && health < maximumHealth;
        }

        public static string ArrowCountText(bool hasAmmunition, int quantity, TextCatalog texts)
        {
            return hasAmmunition
                ? texts.Format("ui/combat/arrows", MessageArgument.Text("count", quantity.ToString(CultureInfo.InvariantCulture)))
                : texts.Get("ui/combat/no-arrows");
        }

        // The whole seconds left, rounded up, so the countdown reaches 0 when the respawn is due.
        public static string RespawnCountdownText(bool clockKnown, float secondsRemaining, TextCatalog texts)
        {
            if (!clockKnown)
            {
                return texts.Get("ui/combat/respawning-soon");
            }

            var seconds = Mathf.CeilToInt(Mathf.Max(0f, secondsRemaining));
            return seconds > 0
                ? texts.Format("ui/combat/respawning-in", MessageArgument.Text("seconds", seconds.ToString(CultureInfo.InvariantCulture)))
                : texts.Get("ui/combat/respawning");
        }

        // How the damage number of a hit reads: a dodge shows its word in grey instead of a number;
        // a critical hit shows the number with an exclamation mark and larger; a blocked hit adds
        // the word for blocked; a critical and blocked hit shows both. Otherwise the plain number in
        // the damage type's color.
        public static DamageNumberLook DamageNumber(RealtimeCombatEvent hit, TextCatalog texts)
        {
            if (hit == null)
            {
                return new DamageNumberLook(string.Empty, NormalDamageColor, NormalDamageScale);
            }

            if (hit.Dodged)
            {
                return new DamageNumberLook(texts.Get("ui/combat/hit-dodged"), DodgedColor, NormalDamageScale);
            }

            var number = hit.Damage.ToString(CultureInfo.InvariantCulture) + (hit.Critical ? "!" : string.Empty);
            var text = hit.Blocked
                ? texts.Format("ui/combat/hit-blocked", MessageArgument.Text("damage", number))
                : number;
            return new DamageNumberLook(
                text,
                DamageColor(hit.DamageType),
                hit.Critical ? CriticalDamageScale : NormalDamageScale);
        }

        // Normal damage is white; the elements have their own tint until final art.
        // The number that rises over an event's target: a hit's damage, a heal's restored
        // health, or none for every other event and for a heal that restored nothing.
        public static DamageNumberLook? RisingNumber(RealtimeCombatEvent combatEvent, TextCatalog texts)
        {
            if (combatEvent == null)
            {
                return null;
            }

            switch (combatEvent.Kind)
            {
                case RealtimeCombatEventKind.Hit:
                    return DamageNumber(combatEvent, texts);
                case RealtimeCombatEventKind.Healed:
                    return HealNumber(combatEvent, texts);
                default:
                    return null;
            }
        }

        // How the number of a heal reads: the health restored with a plus sign, in green. A heal
        // that restored nothing, as on full health, shows no number, so the look is null.
        public static DamageNumberLook? HealNumber(RealtimeCombatEvent heal, TextCatalog texts)
        {
            if (heal == null || heal.Kind != RealtimeCombatEventKind.Healed || heal.Damage <= 0)
            {
                return null;
            }

            return new DamageNumberLook(
                texts.Format("ui/combat/healed", MessageArgument.Text("amount", heal.Damage.ToString(CultureInfo.InvariantCulture))),
                HealColor,
                NormalDamageScale);
        }

        public static Color DamageColor(RealtimeCombatDamageType damageType)
        {
            switch (damageType)
            {
                case RealtimeCombatDamageType.Fire:
                    return new Color(1f, 0.55f, 0.25f, 1f);
                case RealtimeCombatDamageType.Cold:
                    return new Color(0.55f, 0.85f, 1f, 1f);
                case RealtimeCombatDamageType.Nature:
                    return new Color(0.55f, 0.95f, 0.45f, 1f);
                case RealtimeCombatDamageType.Shadow:
                    return new Color(0.75f, 0.55f, 1f, 1f);
                default:
                    return NormalDamageColor;
            }
        }
    }

    // The text, color, and size of one damage number; the scale multiplies the number's font size.
    public readonly struct DamageNumberLook
    {
        public DamageNumberLook(string text, Color color, float scale)
        {
            Text = text;
            Color = color;
            Scale = scale;
        }

        public string Text { get; }

        public Color Color { get; }

        public float Scale { get; }
    }
}
