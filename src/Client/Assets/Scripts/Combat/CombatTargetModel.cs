using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Combat
{
    // Whatever reads the character's selected target, such as the abilities.
    public interface ICombatTargetSource
    {
        // The selected target, or 0 without one.
        ulong TargetEntityId { get; }
    }

    // The character's one selected target and how it follows the attack target. The selected
    // target lives in the client only; the worker owns the attack target, and the character
    // attacks exactly while the attack target is set. The player selects by an attack, a
    // selection without attack, or Tab. An attack target that the worker sets becomes the
    // selected target, and an attack that ends, such as when the character walks away, leaves
    // the selection as it is. Only the player releases it, or its entity when it leaves the view
    // or dies, or the character when it dies.
    public sealed class CombatTargetModel
    {
        private ulong observedAttackTarget;

        // The selected target, or 0 without one.
        public ulong Selected { get; private set; }

        // The player made the entity the target, with or without an attack.
        public void Select(ulong entityId)
        {
            Selected = entityId;
        }

        // The player released the target with Escape.
        public void Release()
        {
            Selected = 0;
        }

        // Follows the newest attack target and the combat state; called once per frame and
        // after every change of the attack target.
        public void Update(ulong attackTarget, CombatClientState combat)
        {
            ObserveAttackTarget(attackTarget);
            if (Selected == 0)
            {
                return;
            }

            var owner = combat != null ? combat.Owner : null;
            if (CombatClickRules.IsDead(owner)
                || combat == null
                || !combat.TryGetCombatant(Selected, out var state)
                || state.LifeState == RealtimeCombatLifeState.Dead)
            {
                Release();
            }
        }

        // Forgets everything, such as when the session ends or starts again.
        public void Reset()
        {
            Selected = 0;
            observedAttackTarget = 0;
        }

        private void ObserveAttackTarget(ulong attackTarget)
        {
            if (attackTarget == observedAttackTarget)
            {
                return;
            }

            observedAttackTarget = attackTarget;
            if (attackTarget != 0)
            {
                Selected = attackTarget;
            }
        }
    }
}
