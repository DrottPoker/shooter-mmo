using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// Which abilities of the ability catalog the worker can run. This slice runs an ability, instant
// or with a cast time, on a hostile target whose every effect damages that target, or on a
// friendly target with the caster as the fallback whose every effect heals that target. Later
// slices widen this until every catalog ability is supported.
internal static class SupportedAbilities
{
    public static bool IsSupported(AbilityDefinition ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        string effectKind;
        if (IsHostile(ability))
        {
            effectKind = AbilityEffectKindIds.Damage;
        }
        else if (string.Equals(ability.TargetRule, AbilityTargetRuleIds.FriendlyOrSelf, StringComparison.Ordinal))
        {
            effectKind = AbilityEffectKindIds.Heal;
        }
        else
        {
            return false;
        }

        if (ability.Effects is not { Length: > 0 })
        {
            return false;
        }

        foreach (var effect in ability.Effects)
        {
            if (!string.Equals(effect.Kind, effectKind, StringComparison.Ordinal)
                || !string.Equals(effect.Recipient, AbilityEffectRecipientIds.Target, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // Whether the ability is used on a hostile target, which it engages; every other supported
    // ability is used on a friend or the caster.
    public static bool IsHostile(AbilityDefinition ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal);
    }
}
