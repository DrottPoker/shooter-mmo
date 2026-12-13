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
    // selected target, and an attack target that drops from the selected entity releases it,
    // unless the client ended that attack itself to keep a selection without attack. The
    // selection is also released when its entity leaves the view or dies, and when the
    // character dies.
    public sealed class CombatTargetModel
    {
        private ulong observedAttackTarget;
        private bool keepThroughAttackEnd;

        // The selected target, or 0 without one.
        public ulong Selected { get; private set; }

        // The player made the entity the target, by an attack or a selection while not
        // attacking.
        public void Select(ulong entityId)
        {
            Selected = entityId;
            keepThroughAttackEnd = false;
        }

        // The player selected the entity without attacking it while the character attacks
        // another; the client ends that attack itself, so the selection stays when the attack
        // target drops next.
        public void SelectWithoutAttack(ulong entityId)
        {
            Selected = entityId;
            keepThroughAttackEnd = observedAttackTarget != 0;
        }

        // The player released the target, such as with Escape or an option that ends the attack.
        public void Release()
        {
            Selected = 0;
            keepThroughAttackEnd = false;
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
            keepThroughAttackEnd = false;
        }

        private void ObserveAttackTarget(ulong attackTarget)
        {
            if (attackTarget == observedAttackTarget)
            {
                return;
            }

            var previous = observedAttackTarget;
            observedAttackTarget = attackTarget;
            if (attackTarget != 0)
            {
                Selected = attackTarget;
                keepThroughAttackEnd = false;
                return;
            }

            if (keepThroughAttackEnd)
            {
                keepThroughAttackEnd = false;
                return;
            }

            if (previous == Selected)
            {
                Selected = 0;
            }
        }
    }
}
