using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // What a slot of the action bar shows, in the order of its priority: an empty slot, a dead
    // character, the running cooldown of the item's group with its seconds, an item the
    // character carries none of, and otherwise Ready. The worker decides every use itself; the
    // bar only shows what the client can already tell.
    public static class ActionSlotRules
    {
        public static AbilitySlotState Evaluate(
            string definitionId,
            bool isDead,
            int carried,
            float cooldownSecondsLeft,
            float cooldownSeconds)
        {
            if (string.IsNullOrEmpty(definitionId))
            {
                return AbilitySlotState.Of(AbilitySlotStatus.Empty);
            }

            if (isDead)
            {
                return AbilitySlotState.Of(AbilitySlotStatus.Unavailable);
            }

            if (cooldownSecondsLeft > 0f)
            {
                var fraction = cooldownSeconds > 0f ? Mathf.Clamp01(cooldownSecondsLeft / cooldownSeconds) : 1f;
                return new AbilitySlotState(AbilitySlotStatus.OnCooldown, cooldownSecondsLeft, fraction);
            }

            return AbilitySlotState.Of(carried > 0 ? AbilitySlotStatus.Ready : AbilitySlotStatus.Unavailable);
        }
    }
}
