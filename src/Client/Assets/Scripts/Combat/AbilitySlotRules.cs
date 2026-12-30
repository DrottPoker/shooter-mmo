using System;
using Mmorpg.WorldData.Abilities;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // What a slot of the ability bar shows, in the order of its priority: the first that holds
    // wins. The worker checks every rule itself; the bar only shows what the client can already
    // tell, and a press always sends the intent.
    public enum AbilitySlotStatus
    {
        Empty,

        // The weapon requirement is not met, the character is dead, or the worker answered the
        // ability as not available earlier in this session.
        Unavailable,

        OnCooldown,
        NoMana,

        // A hostile ability without a selected target. A friendly ability never has no target,
        // since it lands on the character itself without a friend.
        NoTarget,

        // A hostile ability whose selected target cannot be attacked now, such as a friend or a
        // Mob that walks home.
        WrongTarget,

        OutOfRange,

        // Only the global cooldown is in the way. It comes last, as the worker checks it, so a
        // press out of range right after an attack still walks the character in.
        GlobalCooldown,
        Ready
    }

    public readonly struct AbilitySlotState
    {
        public AbilitySlotState(AbilitySlotStatus status, float remainingSeconds, float fraction)
        {
            Status = status;
            RemainingSeconds = remainingSeconds;
            Fraction = fraction;
        }

        public AbilitySlotStatus Status { get; }

        // The seconds left of the ability's own cooldown, and 0 in every other status.
        public float RemainingSeconds { get; }

        // The share of the cooldown or global cooldown that is left, from 1 down to 0.
        public float Fraction { get; }

        public static AbilitySlotState Of(AbilitySlotStatus status)
        {
            return new AbilitySlotState(status, 0f, 0f);
        }
    }

    // What every slot of the bar reads in one frame.
    public readonly struct AbilitySlotContext
    {
        public AbilitySlotContext(
            bool isDead,
            int mana,
            bool hasWeapon,
            MainHandWeapon weapon,
            float globalCooldownRemaining,
            float globalCooldownSeconds,
            ulong targetEntityId,
            bool targetIsHostile,
            float targetDistance,
            bool targetIsFriend = false)
        {
            IsDead = isDead;
            Mana = mana;
            HasWeapon = hasWeapon;
            Weapon = weapon;
            GlobalCooldownRemaining = globalCooldownRemaining;
            GlobalCooldownSeconds = globalCooldownSeconds;
            TargetEntityId = targetEntityId;
            TargetIsHostile = targetIsHostile;
            TargetDistance = targetDistance;
            TargetIsFriend = targetIsFriend;
        }

        public bool IsDead { get; }

        public int Mana { get; }

        public bool HasWeapon { get; }

        public MainHandWeapon Weapon { get; }

        public float GlobalCooldownRemaining { get; }

        public float GlobalCooldownSeconds { get; }

        // The selected target, or 0 without one.
        public ulong TargetEntityId { get; }

        // Whether a hostile ability can take the target now: a hostile kind that lives, by the
        // rule of the Attack option, so a Mob that walks home is the wrong target.
        public bool TargetIsHostile { get; }

        // Whether the target is another living character that cannot be attacked, whom a friendly
        // ability lands on; a friendly ability lands on the character itself otherwise.
        public bool TargetIsFriend { get; }

        // The distance from the character to the target's bounds, or a negative value when the
        // target has no presentation to measure.
        public float TargetDistance { get; }
    }

    public static class AbilitySlotRules
    {
        // knownNotAvailable is the worker's own earlier answer for the ability, never a guess.
        public static AbilitySlotState Evaluate(
            AbilityDefinition ability,
            in AbilitySlotContext context,
            float cooldownRemaining,
            bool knownNotAvailable)
        {
            if (ability == null)
            {
                return AbilitySlotState.Of(AbilitySlotStatus.Empty);
            }

            if (context.IsDead || knownNotAvailable || !MeetsWeaponRequirement(ability, context))
            {
                return AbilitySlotState.Of(AbilitySlotStatus.Unavailable);
            }

            if (cooldownRemaining > 0f)
            {
                return new AbilitySlotState(
                    AbilitySlotStatus.OnCooldown,
                    cooldownRemaining,
                    Share(cooldownRemaining, ability.CooldownSeconds));
            }

            if (context.Mana < ability.ManaCost)
            {
                return AbilitySlotState.Of(AbilitySlotStatus.NoMana);
            }

            var hostile = string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal);
            if (hostile && context.TargetEntityId == 0)
            {
                return AbilitySlotState.Of(AbilitySlotStatus.NoTarget);
            }

            if (hostile && !context.TargetIsHostile)
            {
                return AbilitySlotState.Of(AbilitySlotStatus.WrongTarget);
            }

            if (IsOutOfRange(ability, context))
            {
                return AbilitySlotState.Of(AbilitySlotStatus.OutOfRange);
            }

            return ability.GlobalCooldown && context.GlobalCooldownRemaining > 0f
                ? new AbilitySlotState(
                    AbilitySlotStatus.GlobalCooldown,
                    0f,
                    Share(context.GlobalCooldownRemaining, context.GlobalCooldownSeconds))
                : AbilitySlotState.Of(AbilitySlotStatus.Ready);
        }

        // The range of the ability: the loadout's for a weapon range, the definition's for a
        // fixed one, or null when it has none or the client cannot tell it.
        public static float? RangeOf(AbilityDefinition ability, bool hasWeapon, MainHandWeapon weapon)
        {
            var kind = ability?.Range?.Kind;
            if (string.Equals(kind, AbilityRangeKindIds.Fixed, StringComparison.Ordinal))
            {
                return ability.Range.Distance;
            }

            if (string.Equals(kind, AbilityRangeKindIds.Weapon, StringComparison.Ordinal) && hasWeapon)
            {
                return weapon.Range;
            }

            return null;
        }

        // A requirement names a combat style or weapon families, which the main hand must match,
        // as the worker's rule does.
        public static bool MeetsWeaponRequirement(AbilityDefinition ability, in AbilitySlotContext context)
        {
            return MeetsWeaponRequirement(ability, context.HasWeapon, context.Weapon);
        }

        public static bool MeetsWeaponRequirement(AbilityDefinition ability, bool hasWeapon, MainHandWeapon weapon)
        {
            var requirement = ability.WeaponRequirement;
            var style = requirement?.CombatStyle ?? string.Empty;
            var families = requirement?.WeaponFamilies ?? Array.Empty<string>();
            if (style.Length == 0 && families.Length == 0)
            {
                return true;
            }

            if (!hasWeapon)
            {
                return false;
            }

            return style.Length > 0
                ? string.Equals(weapon.CombatStyle, style, StringComparison.Ordinal)
                : Array.IndexOf(families, weapon.Family) >= 0;
        }

        // Only a target that the ability can take is measured: a hostile one for a hostile
        // ability, and a friend for a friendly ability. An ability on the caster alone, a friendly
        // ability that lands on the caster, a target without a presentation, or a range the
        // client cannot tell is never out of range here.
        private static bool IsOutOfRange(AbilityDefinition ability, in AbilitySlotContext context)
        {
            if (AbilityTargetRuleIds.UsesCasterOnly(ability.TargetRule)
                || context.TargetEntityId == 0
                || context.TargetDistance < 0f)
            {
                return false;
            }

            var hostile = string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal);
            if (hostile ? !context.TargetIsHostile : !context.TargetIsFriend)
            {
                return false;
            }

            var range = RangeOf(ability, context.HasWeapon, context.Weapon);
            return range.HasValue && context.TargetDistance > range.Value;
        }

        private static float Share(float remaining, float total)
        {
            return total > 0f ? Mathf.Clamp01(remaining / total) : 1f;
        }
    }

    // Who an ability lands on, as the worker resolves it. A hostile ability takes the selected
    // target. A friendly ability takes the selected target when it is a friend, another living
    // character that cannot be attacked, and the character itself in every other case; its intent
    // names the friend, or 0 for the character itself. An ability of the caster alone names 0.
    public static class AbilityRecipientRules
    {
        // The entity id the intent of the ability names.
        public static ulong IntentTarget(AbilityDefinition ability, ulong targetEntityId, bool targetIsFriend)
        {
            if (ability == null
                || string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal))
            {
                return targetEntityId;
            }

            return LandsOnFriend(ability, targetEntityId, targetIsFriend) ? targetEntityId : 0;
        }

        // Whether a friendly ability lands on another character, whom it may have to walk to.
        public static bool LandsOnFriend(AbilityDefinition ability, ulong targetEntityId, bool targetIsFriend)
        {
            return ability != null
                && targetEntityId != 0
                && targetIsFriend
                && string.Equals(ability.TargetRule, AbilityTargetRuleIds.FriendlyOrSelf, StringComparison.Ordinal);
        }
    }

    // The client's measure of the distance from a point to a combatant's bounds, as close to the
    // worker's rule as its presentation allows. The worker measures to a player's collision
    // capsule and to a Mob's interaction box; the client has only the view's root, height, and
    // ground radius, so it measures to an upright cylinder of that radius and height. The worker
    // decides, so a target at the edge may show in range and still be refused, or the reverse.
    public static class AbilityTargetDistance
    {
        public static float To(Vector3 point, Vector3 root, float radius, float height)
        {
            var deltaX = point.x - root.x;
            var deltaZ = point.z - root.z;
            var ground = Mathf.Max(0f, Mathf.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ)) - Mathf.Max(0f, radius));
            var vertical = VerticalGap(point.y, root.y, height);
            return Mathf.Sqrt((ground * ground) + (vertical * vertical));
        }

        // The reverse of To for a walk: the ground distance from the root within which the
        // measure from a point at the height pointY comes to at most the range, or null when no
        // ground distance does, because the bounds lie farther above or below than the range.
        public static float? GroundReach(float range, float pointY, Vector3 root, float radius, float height)
        {
            var vertical = VerticalGap(pointY, root.y, height);
            if (range < 0f || vertical > range)
            {
                return null;
            }

            return Mathf.Max(0f, radius) + Mathf.Sqrt((range * range) - (vertical * vertical));
        }

        // How far a height lies below or above the upright span from the root up its height.
        private static float VerticalGap(float y, float rootY, float height)
        {
            var top = rootY + Mathf.Max(0f, height);
            return y < rootY ? rootY - y : y > top ? y - top : 0f;
        }
    }
}
