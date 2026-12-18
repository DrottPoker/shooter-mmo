using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    // The selected target and how it follows the attack target that the worker owns: an attack
    // target the worker sets becomes the selection, an attack that ends leaves the selection as
    // it is, and the selection goes when its entity leaves the view or dies, and when the
    // character dies.
    public sealed class CombatTargetModelTests
    {
        private const ulong MobId = 11;
        private const ulong OtherMobId = 13;
        private const ulong PlayerId = 21;

        [Test]
        public void AnAttackSelectsItsTargetAndFollowsTheAttackTargetOfTheWorker()
        {
            var combat = Combat(MobId, OtherMobId);
            var model = new CombatTargetModel();
            Assert.That(model.Selected, Is.Zero);

            model.Select(MobId);
            model.Update(MobId, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId));

            // The worker attacks another target, such as after a rejection of a newer request.
            model.Update(OtherMobId, combat);
            Assert.That(model.Selected, Is.EqualTo(OtherMobId));
        }

        // An attack on the selection ends when the character walks away, and when the worker drops
        // it, such as on a Mob that turns home: the selection stays through both, attack after
        // attack, until the player releases it.
        [Test]
        public void AnEndedAttackKeepsTheSelectionUntilThePlayerReleasesIt()
        {
            var combat = Combat(MobId);
            var model = new CombatTargetModel();
            model.Select(MobId);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId), "A selection without attack stays.");

            model.Update(MobId, combat);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId));

            Assert.That(combat.TryApplyCombatant(Combatant(MobId, 2, RealtimeCombatLifeState.Evading), out var error), Is.True, error);
            model.Update(MobId, combat);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId));

            model.Release();
            model.Update(0, combat);
            Assert.That(model.Selected, Is.Zero);
        }

        [Test]
        public void AnEndedAttackOnAnotherEntityKeepsTheSelection()
        {
            var combat = Combat(MobId, PlayerId);
            var model = new CombatTargetModel();
            model.Select(MobId);
            model.Update(MobId, combat);

            // Selecting the player without attack ends the attack on the Mob.
            model.Select(PlayerId);
            model.Update(MobId, combat);
            Assert.That(model.Selected, Is.EqualTo(PlayerId));
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(PlayerId));
        }

        [Test]
        public void TheSelectionGoesWhenItsEntityDiesOrLeavesTheView()
        {
            var combat = Combat(MobId, OtherMobId);
            var model = new CombatTargetModel();
            model.Select(MobId);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId));

            Assert.That(combat.TryApplyCombatant(Combatant(MobId, 2, RealtimeCombatLifeState.Dead), out var error), Is.True, error);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.Zero);

            model.Select(OtherMobId);
            model.Update(0, combat);
            combat.RemoveCombatant(OtherMobId);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.Zero);

            // A Mob walking home stays selected.
            Assert.That(combat.TryApplyCombatant(Combatant(OtherMobId, 3, RealtimeCombatLifeState.Evading), out error), Is.True, error);
            model.Select(OtherMobId);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.EqualTo(OtherMobId));
        }

        [Test]
        public void TheSelectionGoesWhenTheCharacterDies()
        {
            var combat = Combat(MobId);
            var model = new CombatTargetModel();
            model.Select(MobId);
            model.Update(MobId, combat);

            Assert.That(combat.TryApplyOwner(Owner(2, RealtimeCombatLifeState.Dead), out var error), Is.True, error);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.Zero);

            model.Select(MobId);
            model.Update(0, combat);
            Assert.That(model.Selected, Is.Zero, "A dead character selects nothing.");
        }

        [Test]
        public void ReleaseAndResetForgetTheSelection()
        {
            var combat = Combat(MobId);
            var model = new CombatTargetModel();
            model.Select(MobId);
            model.Update(MobId, combat);
            model.Release();
            Assert.That(model.Selected, Is.Zero);

            // The attack target still known does not select again until it changes.
            model.Update(MobId, combat);
            Assert.That(model.Selected, Is.Zero);

            // A new session starts with nothing: the first attack target selects again.
            model.Reset();
            model.Update(MobId, combat);
            Assert.That(model.Selected, Is.EqualTo(MobId));

            model.Reset();
            Assert.That(model.Selected, Is.Zero);
            model.Select(MobId);
            model.Update(0, null);
            Assert.That(model.Selected, Is.Zero, "Without combat state nothing is in view.");
        }

        private static CombatClientState Combat(params ulong[] combatants)
        {
            var combat = new CombatClientState();
            Assert.That(combat.TryApplyOwner(Owner(1, RealtimeCombatLifeState.Alive), out var error), Is.True, error);
            foreach (var entityId in combatants)
            {
                Assert.That(combat.TryApplyCombatant(Combatant(entityId, 1, RealtimeCombatLifeState.Alive), out error), Is.True, error);
            }

            return combat;
        }

        private static RealtimeCombatantState Combatant(
            ulong entityId,
            long revision,
            RealtimeCombatLifeState lifeState)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            return new RealtimeCombatantState(entityId, revision, dead ? 0 : 40, 50, lifeState, false, 0, 0, 0, 0, false, fallsForward: false);
        }

        private static RealtimeOwnerCombatState Owner(long revision, RealtimeCombatLifeState lifeState)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            return new RealtimeOwnerCombatState(
                revision,
                100,
                dead ? 0 : 100,
                100,
                100,
                100,
                lifeState,
                1,
                dead ? 250u : 0u,
                false,
                0,
                dead ? RealtimeCombatAttackStatus.Dead : RealtimeCombatAttackStatus.Idle,
                0,
                0,
                System.Guid.Empty,
                0,
                fallsForward: false);
        }
    }
}
