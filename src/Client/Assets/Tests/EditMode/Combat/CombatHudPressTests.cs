using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.JoinedCombatWorld;

namespace Mmorpg.Client.Tests.EditMode
{
    // A press of an ability slot in a joined World, through the HUD, the targeting controller,
    // the character's navigator, and the transport: a Mob that walks home is the wrong target and
    // a press neither attacks nor walks; a cast that the worker accepted holds the approach to a
    // new attack target until the cast is known; a press decides on the target of its own frame;
    // a waiting use is not sent while its walk is still planned; a click on the ground keeps the
    // target but ends the attack and drops a waiting use; a friend that no ground distance brings
    // into range is not walked to; and a click while a part of a stack rides the pointer uses
    // nothing.
    public sealed class CombatHudPressTests
    {
        private const int HeavyStrikeSlot = 0;
        private const int MendSlot = 2;

        private JoinedCombatWorld world;

        [SetUp]
        public void SetUp()
        {
            world = new JoinedCombatWorld();
        }

        [TearDown]
        public void TearDown()
        {
            world.Dispose();
        }

        // A Mob that walks home stays selected, and Heavy Strike shows the wrong target: a press
        // sends the use, which the worker answers, but no attack and no walk. Home again, the same
        // press attacks it, whose approach walks the character in.
        [Test]
        public void AnEvadingMobIsTheWrongTargetAndAPressNeitherAttacksNorWalks()
        {
            world.ApplyCombatant(MobId, RealtimeCombatLifeState.Evading);
            Assert.That(world.RunMenuOption(world.Mob, "Select Feral Wolf"), Is.True);
            world.Harness.Clear();
            world.UpdateHud();
            Assert.That(world.Targeting.TargetEntityId, Is.EqualTo(MobId));
            Assert.That(world.Hud.SlotState(HeavyStrikeSlot).Status, Is.EqualTo(AbilitySlotStatus.WrongTarget));

            var navigation = world.Player.NavigationIntentId;
            world.Hud.PressSlot(HeavyStrikeSlot);
            world.UpdateTargeting();
            world.UpdateHud();
            Assert.That(world.SentCombatIntents(), Is.Empty, "No attack.");
            Assert.That(world.Targeting.IsAttacking, Is.False);
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(navigation), "No walk.");
            var use = world.SentAbilityIntents().Single();
            Assert.That((use.AbilityId, use.TargetEntityId), Is.EqualTo((HeavyStrike, MobId)), "The worker answers the use.");

            world.ApplyCombatant(MobId, RealtimeCombatLifeState.Alive);
            world.Harness.Clear();
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(HeavyStrikeSlot).Status, Is.EqualTo(AbilitySlotStatus.OutOfRange));
            world.Hud.PressSlot(HeavyStrikeSlot);
            world.UpdateTargeting();
            var attack = world.SentCombatIntents().Single();
            Assert.That((attack.Kind, attack.TargetEntityId), Is.EqualTo((RealtimeCombatIntentKind.AttackTarget, MobId)));
            Assert.That(world.SentAbilityIntents(), Is.Empty, "The use waits to walk into range.");
            Assert.That(world.Player.NavigationIntentId, Is.Not.EqualTo(navigation), "The approach walks in.");
        }

        // The worker answers a use before the owner state that names the attack target and before
        // the cast starts. A step in between would cancel the cast, so neither the approach to the
        // new attack target nor a walk toward a friend starts until the cast is over.
        [Test]
        public void AnAcceptedCastHoldsTheApproachUntilTheCastIsKnown()
        {
            var navigation = world.Player.NavigationIntentId;
            world.Accept(FireBolt);
            Assert.That((world.Abilities.IsCastPending, world.Abilities.IsCasting), Is.EqualTo((true, false)));

            world.ApplyOwner(RealtimeCombatLifeState.Alive, MobId, RealtimeCombatAttackStatus.OutOfRange);
            world.UpdateTargeting();
            Assert.That(world.Targeting.AttackTargetEntityId, Is.EqualTo(MobId));
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(navigation), "No approach before the cast is known.");
            Assert.That(world.Targeting.WalkTowardFriend(FriendId, 10f), Is.False, "No walk toward a friend either.");

            world.DeliverOwnEvent(RealtimeCombatEventKind.AbilityStarted, FireBolt, 1300);
            world.UpdateTargeting();
            Assert.That((world.Abilities.IsCastPending, world.Abilities.IsCasting), Is.EqualTo((false, true)));
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(navigation), "Nor while it runs.");

            world.DeliverOwnEvent(RealtimeCombatEventKind.AbilityReleased, FireBolt, 1360);
            world.UpdateTargeting();
            Assert.That(world.Abilities.HoldsWalk, Is.False);
            Assert.That(world.Player.NavigationIntentId, Is.Not.EqualTo(navigation), "The approach starts once the cast is over.");
        }

        // The worker may hold a hostile use until the short global cooldown of an attack ends. The
        // attack that it would begin ends with Escape before it began, so the worker is told so,
        // and nothing is said when it answers the use as replaced.
        [Test]
        public void EscapeEndsAHostileUseThatTheWorkerHolds()
        {
            world.PlaceMob(new Vector3(0f, 0f, 0f));
            Assert.That(world.Abilities.TryUseAbility(Mend, 0, out _, out var error), Is.True, error);
            Assert.That(world.Abilities.HasUnansweredHostileUse, Is.False, "A friendly use begins no attack.");
            world.Targeting.ClearTarget();
            Assert.That(world.SentCombatIntents(), Is.Empty);

            Assert.That(world.Abilities.TryUseAbility(HeavyStrike, MobId, out _, out error), Is.True, error);
            Assert.That(world.Abilities.HasUnansweredHostileUse, Is.True);
            world.Targeting.ClearTarget();
            Assert.That(world.SentCombatIntents().Single().Kind, Is.EqualTo(RealtimeCombatIntentKind.ClearTarget));

            world.UpdateHud();
            var use = world.SentAbilityIntents().Last();
            world.Refuse(use, RealtimeAbilityErrorCodes.Replaced);
            Assert.That(world.Abilities.HasUnansweredHostileUse, Is.False);
            Assert.That(world.Hud.MessageText, Is.Empty);
            world.Refuse(use, RealtimeAbilityErrorCodes.Moving);
            Assert.That(world.Hud.MessageText, Is.Not.Empty, "Every other refusal is said.");
        }

        // The bar showed Mend ready on the character itself; the friend is selected and the slot
        // pressed in one frame, before the bar is evaluated again. The press decides on the friend,
        // who is out of range, so it walks toward the friend and sends nothing yet.
        [Test]
        public void APressDecidesOnTheTargetOfItsOwnFrame()
        {
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(MendSlot).Status, Is.EqualTo(AbilitySlotStatus.Ready), "Mend lands on the character itself.");

            var navigation = world.Player.NavigationIntentId;
            Assert.That(world.RunMenuOption(world.Friend, "Select " + FriendName), Is.True);
            world.Hud.PressSlot(MendSlot);

            Assert.That(world.SentAbilityIntents(), Is.Empty, "Sent neither on the character nor on the friend out of range.");
            Assert.That(world.Player.NavigationIntentId, Is.Not.EqualTo(navigation), "It walks toward the friend.");
            Assert.That(world.Hud.MessageText, Is.Empty);
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(MendSlot).Status, Is.EqualTo(AbilitySlotStatus.OutOfRange));
        }

        // A walk whose route is still planned counts as moving, so the waiting use is not sent
        // although the friend came into range; once the walk ends and the character stood still,
        // it lands on the friend.
        [Test]
        public void AWaitingUseIsNotSentWhileItsWalkIsPlanned()
        {
            Assert.That(world.RunMenuOption(world.Friend, "Select " + FriendName), Is.True);
            world.UpdateHud();
            world.Hud.PressSlot(MendSlot);
            Assert.That(world.Player.LatestNavigationResult, Is.EqualTo(NavigationResult.Planning));
            Assert.That((world.Player.IsFollowingPath, world.Targeting.IsWalking), Is.EqualTo((false, true)));

            world.PlaceFriend(new Vector3(0f, 0f, 3f));
            for (var step = 0; step < 4; step++)
            {
                world.Harness.Now += 0.25f;
                world.UpdateHud();
            }

            Assert.That(world.Hud.SlotState(MendSlot).Status, Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(world.SentAbilityIntents(), Is.Empty, "A planned walk counts as moving.");

            world.Player.StopMoving();
            Assert.That(world.Targeting.IsWalking, Is.False);
            world.Harness.Now += 0.05f;
            world.UpdateHud();
            Assert.That(world.SentAbilityIntents(), Is.Empty, "The character settles first.");
            world.Harness.Now += QueuedAbilityUse.SettleSeconds + 0.01f;
            world.UpdateHud();
            var use = world.SentAbilityIntents().Single();
            Assert.That((use.AbilityId, use.TargetEntityId), Is.EqualTo((Mend, FriendId)));
        }

        // A click on the ground walks there and ends the attack, so no approach turns the character
        // back, while the target stays, also once the worker confirmed the end of the attack. A
        // press attacks it again, and only Escape, which runs ClearTarget, releases it.
        [Test]
        public void AClickOnTheGroundEndsTheAttackAndKeepsTheTarget()
        {
            Assert.That(world.RunMenuOption(world.Mob, "Attack Feral Wolf"), Is.True);
            world.UpdateTargeting();
            Assert.That(
                (world.Targeting.TargetEntityId, world.Targeting.AttackTargetEntityId, world.Targeting.PursuedTargetEntityId),
                Is.EqualTo((MobId, MobId, MobId)));
            world.Harness.Clear();

            var walk = world.ClickGround();
            world.UpdateTargeting();
            Assert.That(world.SentCombatIntents().Select(intent => intent.Kind), Is.EqualTo(new[] { RealtimeCombatIntentKind.ClearTarget }));
            Assert.That(
                (world.Targeting.TargetEntityId, world.Targeting.AttackTargetEntityId, world.Targeting.PursuedTargetEntityId),
                Is.EqualTo((MobId, 0ul, 0ul)));
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(walk), "The walk goes on.");

            var end = world.SentCombatIntents().Single();
            Assert.That(
                world.Combat.State.TryCompleteIntent(
                    new RealtimeCombatIntentResult(end.OperationId, RealtimeCombatIntentKind.ClearTarget, true, 0, null),
                    out var error),
                Is.True,
                error);
            world.ApplyOwner(RealtimeCombatLifeState.Alive);
            world.UpdateTargeting();
            Assert.That((world.Targeting.TargetEntityId, world.Targeting.IsAttacking), Is.EqualTo((MobId, false)));
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(walk), "The walk goes on.");

            world.UpdateHud();
            world.Hud.PressSlot(HeavyStrikeSlot);
            Assert.That(world.Targeting.AttackTargetEntityId, Is.EqualTo(MobId), "The kept target is attacked again.");

            world.Targeting.ClearTarget();
            Assert.That((world.Targeting.TargetEntityId, world.Targeting.IsAttacking), Is.EqualTo((0ul, false)));
        }

        // The use that waits to walk into range drops with the click, although its target stays:
        // once the character stands still in range later, only a new press uses the ability.
        [TestCase(HeavyStrikeSlot)]
        [TestCase(MendSlot)]
        public void AClickOnTheGroundDropsAWaitingUseAndKeepsTheTarget(int slot)
        {
            var friendly = slot == MendSlot;
            var target = friendly ? FriendId : MobId;
            Assert.That(
                friendly
                    ? world.RunMenuOption(world.Friend, "Select " + FriendName)
                    : world.RunMenuOption(world.Mob, "Attack Feral Wolf"),
                Is.True);
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(slot).Status, Is.EqualTo(AbilitySlotStatus.OutOfRange));
            world.Hud.PressSlot(slot);
            world.UpdateTargeting();
            world.UpdateHud();
            Assert.That(world.Targeting.PursuedTargetEntityId, Is.EqualTo(target), "The use waits for its walk.");

            var walk = world.ClickGround();
            world.UpdateTargeting();
            world.UpdateHud();
            Assert.That((world.Targeting.TargetEntityId, world.Targeting.PursuedTargetEntityId), Is.EqualTo((target, 0ul)));
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(walk), "Dropping the use does not halt the player's walk.");

            world.Player.StopMoving();
            if (friendly)
            {
                world.PlaceFriend(new Vector3(0f, 0f, 1f));
            }
            else
            {
                world.PlaceMob(new Vector3(0f, 0f, 1f));
            }

            for (var step = 0; step < 4; step++)
            {
                world.Harness.Now += 0.25f;
                world.UpdateTargeting();
                world.UpdateHud();
            }

            Assert.That(world.Hud.SlotState(slot).Status, Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(world.SentAbilityIntents(), Is.Empty, "The waiting use is gone.");
            Assert.That(world.Hud.MessageText, Is.Empty);

            world.Hud.PressSlot(slot);
            Assert.That(world.SentAbilityIntents().Single().TargetEntityId, Is.EqualTo(target));
        }

        // The walk toward a friend measures like the slot: a friend 12 m above the character is
        // out of Mend's 10 m at every ground distance, so a press walks nowhere and says it was
        // not sent; 5 m above and 9.5 m along the ground, a walk closer brings it into range.
        [Test]
        public void AFriendThatNoGroundDistanceBringsIntoRangeIsNotWalkedTo()
        {
            world.PlaceFriend(new Vector3(0f, 12f, -1f));
            Assert.That(world.RunMenuOption(world.Friend, "Select " + FriendName), Is.True);
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(MendSlot).Status, Is.EqualTo(AbilitySlotStatus.OutOfRange));

            var navigation = world.Player.NavigationIntentId;
            world.Hud.PressSlot(MendSlot);
            Assert.That(world.Player.NavigationIntentId, Is.EqualTo(navigation), "No walk.");
            Assert.That(world.Hud.MessageText, Is.EqualTo(world.Texts.Get("ui/abilities/not-sent")));
            Assert.That(world.SentAbilityIntents(), Is.Empty);

            world.PlaceFriend(new Vector3(0f, 5f, 8.5f));
            world.UpdateHud();
            Assert.That(world.Hud.SlotState(MendSlot).Status, Is.EqualTo(AbilitySlotStatus.OutOfRange));
            world.Hud.PressSlot(MendSlot);
            Assert.That(world.Player.NavigationIntentId, Is.Not.EqualTo(navigation), "It walks closer.");
            Assert.That(world.SentAbilityIntents(), Is.Empty);
        }

        // A part of a stack that rides the pointer is meant for a slot that takes it, which an
        // ability slot does not, so a click on one uses nothing and the part stays carried.
        [Test]
        public void AClickWhileAPartIsCarriedUsesNoAbility()
        {
            world.UpdateHud();
            var drag = world.Windows.DragCoordinator;
            Assert.That(drag.BeginCarry(InventoryDragPayload.ForItem(world.HealingId).WithQuantity(1), "Healing", null, "1", Vector2.zero), Is.True);

            world.Hud.Bar[MendSlot].OnPointerClick(world.Pointer());
            Assert.That(world.SentAbilityIntents(), Is.Empty);
            Assert.That(drag.IsCarrying, Is.True, "The part still rides the pointer.");

            drag.Cancel();
            world.Hud.Bar[MendSlot].OnPointerClick(world.Pointer());
            Assert.That(world.SentAbilityIntents().Single().AbilityId, Is.EqualTo(Mend));
        }
    }
}
