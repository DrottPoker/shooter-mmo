using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Combat menu order, the Attack and Select rules, the PvP rule, dead-state blocking, pointer
    // candidates, target selection, and the approach to weapon range.
    public sealed class CombatTargetingTests
    {
        private const ulong MobId = 11;
        private const ulong NpcId = 12;
        private const ulong SecondMobId = 13;
        private const ulong PlayerId = 21;

        [Test]
        public void CombatAddsMenuOptionsBeforeWorldInteractionWhateverRegisteredFirst()
        {
            var calls = new List<string>();
            var menuObject = new GameObject("WorldMenu");
            try
            {
                var menu = menuObject.AddComponent<WorldMenuController>();
                var interaction = new RecordingProvider("interaction", calls);
                var combat = new RecordingProvider("combat", calls);
                var other = new RecordingProvider("other", calls);
                menu.AddProvider(interaction, WorldMenuOrder.WorldInteraction);
                menu.AddProvider(combat, WorldMenuOrder.Combat);
                menu.AddProvider(other, WorldMenuOrder.WorldInteraction);
                var builder = new WorldMenuBuilder();

                menu.BuildMenu(new Ray(new Vector3(0f, 1000f, 0f), Vector3.up), builder);
                Assert.That(calls, Is.EqualTo(new[] { "combat", "interaction", "other" }));

                // Adding a provider again moves it, and a removed provider sees nothing.
                calls.Clear();
                menu.AddProvider(combat, WorldMenuOrder.WorldInteraction + 1);
                menu.RemoveProvider(interaction);
                menu.BuildMenu(new Ray(new Vector3(0f, 1000f, 0f), Vector3.up), builder);
                Assert.That(calls, Is.EqualTo(new[] { "other", "combat" }));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(menuObject);
            }
        }

        [Test]
        public void DeadCharacterAttacksNothing()
        {
            var dead = Owner(2, RealtimeCombatLifeState.Dead);
            var targets = new[]
            {
                new CombatClickTarget(CombatClickTargetKind.None, 0),
                new CombatClickTarget(CombatClickTargetKind.Other, 0),
                new CombatClickTarget(CombatClickTargetKind.Mob, MobId),
                new CombatClickTarget(CombatClickTargetKind.Player, PlayerId)
            };

            foreach (var target in targets)
            {
                Assert.That(
                    CombatClickRules.CanAttack(target, dead, true, Combatant(target.EntityId)),
                    Is.False,
                    target.Kind.ToString());
            }

            Assert.That(CombatClickRules.IsDead(dead), Is.True);
            Assert.That(CombatClickRules.IsDead(Owner(3, RealtimeCombatLifeState.Alive)), Is.False);
            Assert.That(CombatClickRules.IsDead(null), Is.False);
        }

        [Test]
        public void OnlyALivingMobOffersAttack()
        {
            var owner = Owner(1, RealtimeCombatLifeState.Alive);
            var mob = new CombatClickTarget(CombatClickTargetKind.Mob, MobId);

            Assert.That(CombatClickRules.CanAttack(mob, owner, false, Combatant(MobId)), Is.True);
            Assert.That(CombatClickRules.CanAttack(mob, null, false, Combatant(MobId)), Is.True);
            Assert.That(
                CombatClickRules.CanAttack(mob, owner, false, Combatant(MobId, RealtimeCombatLifeState.Evading)),
                Is.False);
            Assert.That(
                CombatClickRules.CanAttack(mob, owner, false, Combatant(MobId, RealtimeCombatLifeState.Dead)),
                Is.False);
            Assert.That(CombatClickRules.CanAttack(mob, owner, false, null), Is.False);

            // The state of another combatant says nothing about this one.
            Assert.That(CombatClickRules.CanAttack(mob, owner, false, Combatant(MobId + 1)), Is.False);
        }

        [Test]
        public void PlayerOffersAttackOnlyWhenTheShardAllowsPlayerVersusPlayer()
        {
            var owner = Owner(1, RealtimeCombatLifeState.Alive);
            var player = new CombatClickTarget(CombatClickTargetKind.Player, PlayerId);

            Assert.That(CombatClickRules.CanAttack(player, owner, true, Combatant(PlayerId)), Is.True);
            Assert.That(CombatClickRules.CanAttack(player, owner, false, Combatant(PlayerId)), Is.False);
            Assert.That(
                CombatClickRules.CanAttack(player, owner, true, Combatant(PlayerId, RealtimeCombatLifeState.Dead)),
                Is.False);

            // A player without combat state, such as a development bot, is no target.
            Assert.That(CombatClickRules.CanAttack(player, owner, true, null), Is.False);
        }

        [Test]
        public void GroundAndOtherTargetsOfferNoAttack()
        {
            var owner = Owner(1, RealtimeCombatLifeState.Alive);

            Assert.That(
                CombatClickRules.CanAttack(new CombatClickTarget(CombatClickTargetKind.None, 0), owner, true, null),
                Is.False);
            Assert.That(
                CombatClickRules.CanAttack(new CombatClickTarget(CombatClickTargetKind.Other, NpcId), owner, true, Combatant(0)),
                Is.False);
            Assert.That(new CombatClickTarget(CombatClickTargetKind.Other, NpcId).EntityId, Is.Zero);
        }

        // The menu asks again when a stored Attack is chosen, because the target or the
        // character may have died, or the target left, while the menu stayed open.
        [Test]
        public void AttackTargetsOnlyWhatCanBeAttackedNow()
        {
            var actors = FixtureTexts.ActorState();
            Assert.That(actors.TryApplySpawn(Spawn(MobId, RealtimeWorldActorKind.Mob), out var error), Is.True, error);
            Assert.That(actors.TryGet(MobId, out var mobEntry), Is.True);
            var combat = new CombatClientState();
            Assert.That(combat.TryApplyOwner(Owner(1, RealtimeCombatLifeState.Alive), out error), Is.True, error);
            Assert.That(combat.TryApplyCombatant(Combatant(MobId), out error), Is.True, error);
            var mobObject = new GameObject("Mob");
            try
            {
                var mob = mobObject.AddComponent<MobView>();
                mob.Initialize(mobEntry);
                var candidate = new WorldPointerCandidate(mob, 4f);
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, combat, false), Is.EqualTo(MobId));
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, null, false), Is.Zero);

                combat.RemoveCombatant(MobId);
                Assert.That(combat.TryApplyCombatant(Combatant(MobId, RealtimeCombatLifeState.Dead), out error), Is.True, error);
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, combat, false), Is.Zero);

                combat.RemoveCombatant(MobId);
                Assert.That(combat.TryApplyCombatant(Combatant(MobId), out error), Is.True, error);
                Assert.That(combat.TryApplyOwner(Owner(2, RealtimeCombatLifeState.Dead), out error), Is.True, error);
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, combat, false), Is.Zero);

                Assert.That(combat.TryApplyOwner(Owner(3, RealtimeCombatLifeState.Alive), out error), Is.True, error);
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, combat, false), Is.EqualTo(MobId));
                UnityEngine.Object.DestroyImmediate(mobObject);
                Assert.That(CombatClickRules.AttackableTarget(candidate, actors, combat, false), Is.Zero);
            }
            finally
            {
                if (mobObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(mobObject);
                }
            }
        }

        // A combatant that cannot be attacked offers Select instead of Attack; a dead one, a
        // character without combat state, and what is no character offer neither.
        [Test]
        public void SelectTargetsALivingCombatantThatCannotBeAttacked()
        {
            var actors = FixtureTexts.ActorState();
            Assert.That(actors.TryApplySpawn(Spawn(MobId, RealtimeWorldActorKind.Mob), out var error), Is.True, error);
            Assert.That(actors.TryApplySpawn(Spawn(NpcId, RealtimeWorldActorKind.Npc), out error), Is.True, error);
            Assert.That(actors.TryGet(MobId, out var mobEntry), Is.True);
            Assert.That(actors.TryGet(NpcId, out var npcEntry), Is.True);
            var combat = new CombatClientState();
            Assert.That(combat.TryApplyOwner(Owner(1, RealtimeCombatLifeState.Alive), out error), Is.True, error);
            Assert.That(combat.TryApplyCombatant(Combatant(MobId), out error), Is.True, error);
            Assert.That(combat.TryApplyCombatant(Combatant(PlayerId), out error), Is.True, error);
            var mobObject = new GameObject("Mob");
            var npcObject = new GameObject("Npc");
            var playerObject = new GameObject("Player");
            try
            {
                var mob = mobObject.AddComponent<MobView>();
                mob.Initialize(mobEntry);
                var npc = npcObject.AddComponent<NpcView>();
                npc.Initialize(npcEntry);
                var player = playerObject.AddComponent<RemotePlayerView>();
                player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());
                var mobCandidate = new WorldPointerCandidate(mob, 4f);
                var npcCandidate = new WorldPointerCandidate(npc, 4f);
                var playerCandidate = new WorldPointerCandidate(player, 4f);

                // Without player versus player another player is selected, never attacked.
                Assert.That(CombatClickRules.SelectableTarget(playerCandidate, actors, combat, false), Is.EqualTo(PlayerId));
                Assert.That(CombatClickRules.AttackableTarget(playerCandidate, actors, combat, false), Is.Zero);
                Assert.That(CombatClickRules.SelectableTarget(playerCandidate, actors, combat, true), Is.Zero);
                Assert.That(CombatClickRules.AttackableTarget(playerCandidate, actors, combat, true), Is.EqualTo(PlayerId));

                // A living Mob is attacked, one walking home only selected.
                Assert.That(CombatClickRules.SelectableTarget(mobCandidate, actors, combat, false), Is.Zero);
                combat.RemoveCombatant(MobId);
                Assert.That(combat.TryApplyCombatant(Combatant(MobId, RealtimeCombatLifeState.Evading), out error), Is.True, error);
                Assert.That(CombatClickRules.SelectableTarget(mobCandidate, actors, combat, false), Is.EqualTo(MobId));
                Assert.That(CombatClickRules.AttackableTarget(mobCandidate, actors, combat, false), Is.Zero);

                // An NPC has no combat state, a dead player is nothing to select, and neither is
                // anything while the character is dead.
                Assert.That(CombatClickRules.SelectableTarget(npcCandidate, actors, combat, false), Is.Zero);
                Assert.That(CombatClickRules.SelectableTarget(playerCandidate, actors, null, false), Is.Zero);
                combat.RemoveCombatant(PlayerId);
                Assert.That(CombatClickRules.SelectableTarget(playerCandidate, actors, combat, false), Is.Zero);
                Assert.That(combat.TryApplyCombatant(Combatant(PlayerId, RealtimeCombatLifeState.Dead), out error), Is.True, error);
                Assert.That(CombatClickRules.SelectableTarget(playerCandidate, actors, combat, false), Is.Zero);
                Assert.That(combat.TryApplyOwner(Owner(2, RealtimeCombatLifeState.Dead), out error), Is.True, error);
                Assert.That(CombatClickRules.SelectableTarget(mobCandidate, actors, combat, false), Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mobObject);
                UnityEngine.Object.DestroyImmediate(npcObject);
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void MobsAreAlwaysHostileAndPlayersOnlyWithPlayerVersusPlayer()
        {
            Assert.That(CombatClickRules.IsHostile(CombatClickTargetKind.Mob, false), Is.True);
            Assert.That(CombatClickRules.IsHostile(CombatClickTargetKind.Player, false), Is.False);
            Assert.That(CombatClickRules.IsHostile(CombatClickTargetKind.Player, true), Is.True);
            Assert.That(CombatClickRules.IsHostile(CombatClickTargetKind.Other, true), Is.False);
            Assert.That(CombatClickRules.IsHostile(CombatClickTargetKind.None, true), Is.False);
        }

        // The world menu of combat: Attack on the Mob, Select on the other player, nothing on the
        // NPC. Attack selects and attacks; Select selects and ends the attack on the Mob; clearing
        // the target releases the selection.
        [Test]
        public void TheMenuSelectsOrAttacksAndKeepsTheSelectionAndTheAttackApart()
        {
            var harness = new RealtimeHubHarness();
            var root = new GameObject("Combat");
            var mobObject = new GameObject("Mob");
            var npcObject = new GameObject("Npc");
            var playerObject = new GameObject("Player");
            try
            {
                var combat = root.AddComponent<CombatClientController>();
                combat.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement, harness.Hub.Players, harness.Hub.WorldActors);
                var actors = root.AddComponent<WorldActorClientController>();
                actors.Initialize(harness.Hub.WorldActors, harness.Hub.Session, FixtureTexts.DevelopmentActors());
                harness.JoinSession();

                Assert.That(actors.State.TryApplySpawn(Spawn(MobId, RealtimeWorldActorKind.Mob), out var error), Is.True, error);
                Assert.That(actors.State.TryApplySpawn(Spawn(NpcId, RealtimeWorldActorKind.Npc), out error), Is.True, error);
                Assert.That(actors.State.TryGet(MobId, out var mobEntry), Is.True);
                Assert.That(actors.State.TryGet(NpcId, out var npcEntry), Is.True);
                Assert.That(combat.State.TryApplyOwner(Owner(1, RealtimeCombatLifeState.Alive), out error), Is.True, error);
                Assert.That(combat.State.TryApplyCombatant(Combatant(MobId), out error), Is.True, error);
                Assert.That(combat.State.TryApplyCombatant(Combatant(PlayerId), out error), Is.True, error);

                var targeting = root.AddComponent<CombatTargetingController>();
                targeting.Initialize(combat, harness.Hub.Session, harness.Hub.Movement, actors, null, null, null, null, FixtureTexts.Ui());
                var mob = mobObject.AddComponent<MobView>();
                mob.Initialize(mobEntry);
                var npc = npcObject.AddComponent<NpcView>();
                npc.Initialize(npcEntry);
                var player = playerObject.AddComponent<RemotePlayerView>();
                player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());

                var builder = new WorldMenuBuilder();
                builder.Begin(
                    new Ray(Vector3.zero, Vector3.forward),
                    new[]
                    {
                        new WorldPointerCandidate(mob, 3f),
                        new WorldPointerCandidate(npc, 4f),
                        new WorldPointerCandidate(player, 5f)
                    });
                targeting.AddWorldMenuOptions(builder);
                builder.Finish();
                Assert.That(
                    builder.Options.Select(option => option.Label),
                    Is.EqualTo(new[] { "Attack Feral Wolf", "Select Ada" }));
                Assert.That(builder.Options.Select(option => option.EntityId), Is.EqualTo(new[] { MobId, PlayerId }));
                var attack = builder.Options[0];
                var select = builder.Options[1];
                Assert.That(targeting.TargetEntityId, Is.Zero);

                Assert.That(targeting.ExecuteWorldMenuOption(attack), Is.True);
                Assert.That(targeting.TargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.IsAttacking, Is.True);
                Assert.That(targeting.IsHostile(MobId), Is.True);

                Assert.That(targeting.ExecuteWorldMenuOption(select), Is.True);
                Assert.That(targeting.TargetEntityId, Is.EqualTo(PlayerId));
                Assert.That(targeting.AttackTargetEntityId, Is.Zero);
                Assert.That(targeting.IsAttacking, Is.False);
                Assert.That(targeting.IsHostile(PlayerId), Is.False);
                Assert.That(combat.State.PendingIntentCount, Is.EqualTo(2), "The attack and the clear that ended it.");

                targeting.ClearTarget();
                Assert.That(targeting.TargetEntityId, Is.Zero);

                // A stored Select does nothing once its target died.
                Assert.That(combat.State.TryApplyCombatant(Combatant(PlayerId, RealtimeCombatLifeState.Dead, 2), out error), Is.True, error);
                Assert.That(targeting.ExecuteWorldMenuOption(select), Is.False);
                Assert.That(targeting.TargetEntityId, Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mobObject);
                UnityEngine.Object.DestroyImmediate(npcObject);
                UnityEngine.Object.DestroyImmediate(playerObject);
                harness.Dispose();
            }
        }

        [Test]
        public void AnAttackThatCannotBeSentLeavesTheTargetOnTheRunningAttack()
        {
            WithTwoMobs((harness, combat, targeting, attackFirst, attackSecond) =>
            {
                AttackAndConfirm(harness, combat, targeting, attackFirst);
                FillPendingIntents(combat.State);

                // The request for the second Mob is not sent, so the attack and the one target
                // stay on the first.
                Assert.That(targeting.ExecuteWorldMenuOption(attackSecond), Is.True);
                Assert.That(SentCombatIntents(harness), Has.Count.EqualTo(1));
                Assert.That(targeting.TargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.IsAttacking, Is.True);
            });
        }

        [Test]
        public void AnAttackThatCannotBeSentWithoutARunningAttackKeepsItsTargetSelected()
        {
            WithTwoMobs((harness, combat, targeting, _, attackSecond) =>
            {
                FillPendingIntents(combat.State);

                Assert.That(targeting.ExecuteWorldMenuOption(attackSecond), Is.True);
                Assert.That(SentCombatIntents(harness), Is.Empty);
                Assert.That(targeting.TargetEntityId, Is.EqualTo(SecondMobId));
                Assert.That(targeting.AttackTargetEntityId, Is.Zero);
                Assert.That(targeting.IsAttacking, Is.False);
            });
        }

        // The ability bar walks in through an attack on the selected target, and keeps its use
        // waiting only when that attack was sent or already runs.
        [Test]
        public void AttackingTheSelectedTargetSaysWhetherTheAttackWasSent()
        {
            WithTwoMobs((harness, combat, targeting, attackFirst, _) =>
            {
                Assert.That(targeting.AttackSelectedTarget(), Is.False, "Nothing is selected.");

                AttackAndConfirm(harness, combat, targeting, attackFirst);
                Assert.That(targeting.AttackSelectedTarget(), Is.True, "The attack already runs.");
                Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(MobId));
            });

            WithTwoMobs((harness, combat, targeting, _, attackSecond) =>
            {
                FillPendingIntents(combat.State);
                Assert.That(targeting.ExecuteWorldMenuOption(attackSecond), Is.True);
                Assert.That(targeting.TargetEntityId, Is.EqualTo(SecondMobId));
                Assert.That(targeting.AttackSelectedTarget(), Is.False, "The attack cannot be sent.");
                Assert.That(SentCombatIntents(harness), Is.Empty);
            });

            WithTwoMobs((harness, combat, targeting, _, attackSecond) =>
            {
                Assert.That(targeting.ExecuteWorldMenuOption(attackSecond), Is.True);
                harness.Transport.Sent.Clear();
                Assert.That(targeting.AttackSelectedTarget(), Is.True, "An attack that waits for its answer is sent again.");
                Assert.That(SentCombatIntents(harness).Single().TargetEntityId, Is.EqualTo(SecondMobId));
            });
        }

        // A Mob that walks home is hostile by its kind, which colours its ring, but cannot be
        // attacked now: the menu only selects it, and the ability bar's attack on the selected
        // target sends nothing and starts no approach, until it lives again.
        [Test]
        public void AnEvadingMobIsSelectedButNeverAttackedForTheBar()
        {
            WithTwoMobs((harness, combat, targeting, _, _) =>
            {
                Assert.That(combat.State.TryApplyCombatant(Combatant(MobId, RealtimeCombatLifeState.Evading, 2), out var error), Is.True, error);
                var mob = UnityEngine.Object.FindObjectsByType<MobView>()
                    .Single(view => view.TargetEntityId == MobId);
                var builder = new WorldMenuBuilder();
                builder.Begin(new Ray(Vector3.zero, Vector3.forward), new[] { new WorldPointerCandidate(mob, 3f) });
                targeting.AddWorldMenuOptions(builder);
                builder.Finish();
                Assert.That(builder.Options.Select(option => option.Label), Is.EqualTo(new[] { "Select Feral Wolf" }));
                Assert.That(targeting.ExecuteWorldMenuOption(builder.Options[0]), Is.True);
                harness.Transport.Sent.Clear();

                Assert.That(targeting.TargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.IsHostile(MobId), Is.True, "Hostile by its kind.");
                Assert.That(targeting.CanAttack(MobId), Is.False);
                Assert.That(targeting.AttackSelectedTarget(), Is.False);
                Assert.That(SentCombatIntents(harness), Is.Empty);
                Assert.That(targeting.IsAttacking, Is.False);

                Assert.That(combat.State.TryApplyCombatant(Combatant(MobId, RealtimeCombatLifeState.Alive, 3), out error), Is.True, error);
                Assert.That(targeting.CanAttack(MobId), Is.True, "Home and alive again.");
                Assert.That(targeting.AttackSelectedTarget(), Is.True);
                Assert.That(SentCombatIntents(harness).Single().TargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.CanAttack(0), Is.False);
            });
        }

        [Test]
        public void AnEndOfTheAttackThatCannotBeSentLeavesTheTargetOnTheRunningAttack()
        {
            WithTwoMobs((harness, combat, targeting, attackFirst, _) =>
            {
                AttackAndConfirm(harness, combat, targeting, attackFirst);
                FillPendingIntents(combat.State);

                // Escape with nothing open: the clear is not sent, so the attack goes on and keeps
                // its target selected.
                targeting.ClearTarget();
                Assert.That(SentCombatIntents(harness), Has.Count.EqualTo(1));
                Assert.That(targeting.TargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(MobId));
                Assert.That(targeting.IsAttacking, Is.True);
            });
        }

        [Test]
        public void ASelectWhoseEndOfTheAttackCannotBeSentLeavesTheTargetOnTheRunningAttack()
        {
            WithTwoMobs((harness, combat, targeting, attackFirst, _) =>
            {
                var playerObject = new GameObject("Player");
                try
                {
                    AttackAndConfirm(harness, combat, targeting, attackFirst);
                    Assert.That(combat.State.TryApplyCombatant(Combatant(PlayerId), out var error), Is.True, error);
                    var player = playerObject.AddComponent<RemotePlayerView>();
                    player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());
                    var builder = new WorldMenuBuilder();
                    builder.Begin(new Ray(Vector3.zero, Vector3.forward), new[] { new WorldPointerCandidate(player, 5f) });
                    targeting.AddWorldMenuOptions(builder);
                    builder.Finish();
                    Assert.That(builder.Options.Select(option => option.Label), Is.EqualTo(new[] { "Select Ada" }));
                    FillPendingIntents(combat.State);

                    // The clear that would end the attack is not sent, so the attack goes on and
                    // keeps its target selected.
                    Assert.That(targeting.ExecuteWorldMenuOption(builder.Options[0]), Is.True);
                    Assert.That(SentCombatIntents(harness), Has.Count.EqualTo(1));
                    Assert.That(targeting.TargetEntityId, Is.EqualTo(MobId));
                    Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(MobId));
                    Assert.That(targeting.IsAttacking, Is.True);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(playerObject);
                }
            });
        }

        // Attacks through the menu and confirms it with a result and an owner state that names
        // the target, so the attack runs and takes no intent slot.
        private static void AttackAndConfirm(
            RealtimeHubHarness harness,
            CombatClientController combat,
            CombatTargetingController targeting,
            WorldMenuOption attackOption)
        {
            Assert.That(targeting.ExecuteWorldMenuOption(attackOption), Is.True);
            var attack = SentCombatIntents(harness).Single();
            Assert.That(attack.TargetEntityId, Is.EqualTo(attackOption.EntityId));
            Assert.That(
                combat.State.TryCompleteIntent(
                    new RealtimeCombatIntentResult(
                        attack.OperationId,
                        RealtimeCombatIntentKind.AttackTarget,
                        true,
                        attackOption.EntityId,
                        null),
                    out var error),
                Is.True,
                error);
            Assert.That(
                combat.State.TryApplyOwner(Owner(2, RealtimeCombatLifeState.Alive, attackOption.EntityId), out error),
                Is.True,
                error);
            Assert.That(targeting.TargetEntityId, Is.EqualTo(attackOption.EntityId));
            Assert.That(targeting.AttackTargetEntityId, Is.EqualTo(attackOption.EntityId));
        }

        // Two living Mobs in a joined session, with their Attack options from the menu.
        private static void WithTwoMobs(
            Action<RealtimeHubHarness, CombatClientController, CombatTargetingController, WorldMenuOption, WorldMenuOption> test)
        {
            var harness = new RealtimeHubHarness();
            var root = new GameObject("Combat");
            var firstObject = new GameObject("FirstMob");
            var secondObject = new GameObject("SecondMob");
            try
            {
                var combat = root.AddComponent<CombatClientController>();
                combat.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement, harness.Hub.Players, harness.Hub.WorldActors);
                var actors = root.AddComponent<WorldActorClientController>();
                actors.Initialize(harness.Hub.WorldActors, harness.Hub.Session, FixtureTexts.DevelopmentActors());
                harness.JoinSession();

                Assert.That(actors.State.TryApplySpawn(Spawn(MobId, RealtimeWorldActorKind.Mob), out var error), Is.True, error);
                Assert.That(actors.State.TryApplySpawn(Spawn(SecondMobId, RealtimeWorldActorKind.Mob), out error), Is.True, error);
                Assert.That(actors.State.TryGet(MobId, out var firstEntry), Is.True);
                Assert.That(actors.State.TryGet(SecondMobId, out var secondEntry), Is.True);
                Assert.That(combat.State.TryApplyOwner(Owner(1, RealtimeCombatLifeState.Alive), out error), Is.True, error);
                Assert.That(combat.State.TryApplyCombatant(Combatant(MobId), out error), Is.True, error);
                Assert.That(combat.State.TryApplyCombatant(Combatant(SecondMobId), out error), Is.True, error);

                var targeting = root.AddComponent<CombatTargetingController>();
                targeting.Initialize(combat, harness.Hub.Session, harness.Hub.Movement, actors, null, null, null, null, FixtureTexts.Ui());
                var first = firstObject.AddComponent<MobView>();
                first.Initialize(firstEntry);
                var second = secondObject.AddComponent<MobView>();
                second.Initialize(secondEntry);

                var builder = new WorldMenuBuilder();
                builder.Begin(
                    new Ray(Vector3.zero, Vector3.forward),
                    new[] { new WorldPointerCandidate(first, 3f), new WorldPointerCandidate(second, 4f) });
                targeting.AddWorldMenuOptions(builder);
                builder.Finish();
                Assert.That(builder.Options.Select(option => option.EntityId), Is.EqualTo(new[] { MobId, SecondMobId }));
                harness.Transport.Sent.Clear();

                test(harness, combat, targeting, builder.Options[0], builder.Options[1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(firstObject);
                UnityEngine.Object.DestroyImmediate(secondObject);
                harness.Dispose();
            }
        }

        // Fills the free intent slots, as requests that wait for their results do.
        private static void FillPendingIntents(CombatClientState state)
        {
            while (state.PendingIntentCount < CombatClientState.MaximumPendingIntents)
            {
                Assert.That(
                    state.TryBeginIntent(RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()), out var error),
                    Is.True,
                    error);
            }
        }

        private static List<RealtimeCombatIntent> SentCombatIntents(RealtimeHubHarness harness)
        {
            var intents = new List<RealtimeCombatIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.CombatIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeCombatIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
        }

        [Test]
        public void ClickTargetsAreDescribedByTheirAuthoritativeKind()
        {
            var actors = FixtureTexts.ActorState();
            Assert.That(actors.TryApplySpawn(Spawn(MobId, RealtimeWorldActorKind.Mob), out var error), Is.True, error);
            Assert.That(actors.TryApplySpawn(Spawn(NpcId, RealtimeWorldActorKind.Npc), out error), Is.True, error);
            Assert.That(actors.TryGet(MobId, out var mobEntry), Is.True);
            Assert.That(actors.TryGet(NpcId, out var npcEntry), Is.True);

            var mobObject = new GameObject("Mob");
            var npcObject = new GameObject("Npc");
            var corpseObject = new GameObject("Corpse");
            var playerObject = new GameObject("Player");
            try
            {
                var mob = mobObject.AddComponent<MobView>();
                mob.Initialize(mobEntry);
                var npc = npcObject.AddComponent<NpcView>();
                npc.Initialize(npcEntry);
                var corpse = corpseObject.AddComponent<CorpseInteractionTarget>();
                corpse.Apply(new Mmorpg.Client.Items.CorpsePresenceEntry(new RealtimeCorpsePresence(
                    Guid.NewGuid(),
                    1f,
                    0f,
                    2f,
                    90f,
                    2_000_000_000_000L,
                    false,
                    true,
                    RealtimeCorpseSource.Actor("mob.feral_wolf"),
                    "corpse.remains",
                    null),
                    FixtureTexts.DevelopmentActors()));
                var player = playerObject.AddComponent<RemotePlayerView>();
                player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());

                AssertDescribed(new WorldPointerCandidate(mob, 4f), actors, CombatClickTargetKind.Mob, MobId);
                AssertDescribed(new WorldPointerCandidate(npc, 4f), actors, CombatClickTargetKind.Other, 0);
                AssertDescribed(new WorldPointerCandidate(corpse, 4f), actors, CombatClickTargetKind.Other, 0);
                AssertDescribed(new WorldPointerCandidate(player, 4f), actors, CombatClickTargetKind.Player, PlayerId);
                AssertDescribed(default(WorldPointerCandidate), actors, CombatClickTargetKind.None, 0);

                // Without the authoritative actor kind a view is no Mob.
                AssertDescribed(new WorldPointerCandidate(mob, 4f), null, CombatClickTargetKind.Other, 0);

                // An inactive Mob, such as a dead one, and a hidden player are nothing to click.
                Assert.That(
                    actors.TryApplyState(
                        new RealtimeWorldActorState(
                            MobId,
                            2,
                            1,
                            false,
                            2.5f,
                            0f,
                            -1f,
                            270f,
                            RealtimeWorldActorActivityTier.EventDriven),
                        out error),
                    Is.True,
                    error);
                mob.Apply(mobEntry);
                AssertDescribed(new WorldPointerCandidate(mob, 4f), actors, CombatClickTargetKind.None, 0);
                playerObject.SetActive(false);
                AssertDescribed(new WorldPointerCandidate(player, 4f), actors, CombatClickTargetKind.None, 0);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mobObject);
                UnityEngine.Object.DestroyImmediate(npcObject);
                UnityEngine.Object.DestroyImmediate(corpseObject);
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void RemotePlayersGetATriggerPickedAsThePlayer()
        {
            var playerObject = new GameObject("Player");
            try
            {
                var player = playerObject.AddComponent<RemotePlayerView>();
                player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());

                var capsule = playerObject.GetComponentInChildren<CapsuleCollider>();
                Assert.That(capsule, Is.Not.Null);
                Assert.That(capsule.isTrigger, Is.True);
                Assert.That(capsule.height, Is.EqualTo(1.8f));
                Assert.That(capsule.radius, Is.EqualTo(0.4f));
                Assert.That(player.TargetHeight, Is.EqualTo(1.8f));
                var candidate = WorldPointerPicker.FindCandidate(capsule, 3f);
                Assert.That(candidate.Player, Is.SameAs(player));
                Assert.That(candidate.Target, Is.Null);
                Assert.That(candidate.Distance, Is.EqualTo(3f));

                // Initializing again keeps one trigger.
                player.Initialize(PlayerId, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, CollisionSettings());
                Assert.That(playerObject.GetComponentsInChildren<Collider>().Length, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void PointerCandidatesAreListedNearestFirstOnceWhateverTheirKind()
        {
            var playerObject = new GameObject("Player");
            try
            {
                var player = playerObject.AddComponent<RemotePlayerView>();
                var npc = new FakeTarget(true);
                var inactive = new FakeTarget(false);
                var results = new List<WorldPointerCandidate>();

                // A target hit by two colliders appears once, at its nearest distance, and an
                // inactive target never appears.
                WorldPointerPicker.SelectCandidates(
                    new[]
                    {
                        new WorldPointerCandidate(npc, 6f),
                        new WorldPointerCandidate(player, 5f),
                        new WorldPointerCandidate(inactive, 1f),
                        new WorldPointerCandidate(npc, 4.5f)
                    },
                    Array.Empty<WorldPointerCandidate>(),
                    results);
                Assert.That(results.Count, Is.EqualTo(2));
                Assert.That(results[0].Target, Is.SameAs(npc));
                Assert.That(results[0].Distance, Is.EqualTo(4.5f));
                Assert.That(results[1].Player, Is.SameAs(player));

                // Only inactive direct hits fall back to the spherecast.
                WorldPointerPicker.SelectCandidates(
                    new[] { new WorldPointerCandidate(inactive, 1f) },
                    new[] { new WorldPointerCandidate(npc, 2f) },
                    results);
                Assert.That(results.Count, Is.EqualTo(1));
                Assert.That(results[0].Target, Is.SameAs(npc));

                WorldPointerPicker.SelectCandidates(
                    Array.Empty<WorldPointerCandidate>(),
                    Array.Empty<WorldPointerCandidate>(),
                    results);
                Assert.That(results, Is.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void WorldInteractionNoLongerTreatsMobsAsInteractionTargets()
        {
            Assert.That(
                WorldInteractionTargetingController.OffersInteraction(
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    RealtimeWorldActorKind.Mob),
                Is.False);
            Assert.That(
                WorldInteractionTargetingController.OffersInteraction(
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    RealtimeWorldActorKind.Npc),
                Is.True);
            Assert.That(
                WorldInteractionTargetingController.OffersInteraction(
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    RealtimeWorldActorKind.ResourceNode),
                Is.True);
            Assert.That(
                WorldInteractionTargetingController.OffersInteraction(
                    RealtimeWorldInteractionTargetKind.WorldActor,
                    null),
                Is.False);
            Assert.That(
                WorldInteractionTargetingController.OffersInteraction(
                    RealtimeWorldInteractionTargetKind.Corpse,
                    null),
                Is.True);
        }

        [Test]
        public void SelectionShowsTheRequestThenFollowsTheOwnerState()
        {
            var selection = new CombatTargetSelection();
            var idle = Owner(4, RealtimeCombatLifeState.Alive);
            Assert.That(selection.EffectiveTarget(idle), Is.Zero);
            Assert.That(selection.EffectiveTarget(null), Is.Zero);

            var attack = Guid.NewGuid();
            selection.BeginAttack(attack, MobId);
            Assert.That(selection.PendingOperationId, Is.EqualTo(attack));
            Assert.That(selection.EffectiveTarget(idle), Is.EqualTo(MobId));

            // The result can arrive before the owner state that shows the target.
            Assert.That(selection.ApplyResult(Result(attack, RealtimeCombatIntentKind.AttackTarget, true, MobId), idle), Is.True);
            Assert.That(selection.PendingOperationId, Is.EqualTo(Guid.Empty));
            Assert.That(selection.EffectiveTarget(idle), Is.EqualTo(MobId));
            Assert.That(selection.EffectiveTarget(Owner(5, RealtimeCombatLifeState.Alive, MobId)), Is.EqualTo(MobId));

            // A newer owner state is authoritative, such as after the Mob died.
            Assert.That(selection.EffectiveTarget(Owner(6, RealtimeCombatLifeState.Alive)), Is.Zero);
        }

        [Test]
        public void RejectedRequestFallsBackToTheOwnerTargetAndKeepsTheError()
        {
            var selection = new CombatTargetSelection();
            var attacking = Owner(7, RealtimeCombatLifeState.Alive, MobId);
            var request = Guid.NewGuid();
            selection.BeginAttack(request, PlayerId);
            Assert.That(selection.EffectiveTarget(attacking), Is.EqualTo(PlayerId));

            var error = new RealtimeError(
                RealtimeCombatErrorCodes.PlayerVersusPlayerDisabled,
                "This Shard does not allow attacking other characters.");
            Assert.That(
                selection.ApplyResult(
                    Result(request, RealtimeCombatIntentKind.AttackTarget, false, MobId, error),
                    attacking),
                Is.True);
            Assert.That(selection.EffectiveTarget(attacking), Is.EqualTo(MobId));
            Assert.That(selection.LastRejection, Is.SameAs(error));

            // A clear shows no target at once, and a stale result changes nothing.
            var clear = Guid.NewGuid();
            selection.BeginClear(clear);
            Assert.That(selection.LastRejection, Is.Null);
            Assert.That(selection.EffectiveTarget(attacking), Is.Zero);
            Assert.That(
                selection.ApplyResult(Result(request, RealtimeCombatIntentKind.AttackTarget, true, MobId), attacking),
                Is.False);
            Assert.That(selection.EffectiveTarget(attacking), Is.Zero);
            Assert.That(
                selection.ApplyResult(Result(clear, RealtimeCombatIntentKind.ClearTarget, true, 0), attacking),
                Is.True);
            Assert.That(selection.EffectiveTarget(attacking), Is.Zero);
            Assert.That(selection.EffectiveTarget(Owner(8, RealtimeCombatLifeState.Alive)), Is.Zero);

            selection.BeginAttack(Guid.NewGuid(), MobId);
            selection.Reset();
            Assert.That(selection.PendingOperationId, Is.EqualTo(Guid.Empty));
            Assert.That(selection.EffectiveTarget(Owner(9, RealtimeCombatLifeState.Alive)), Is.Zero);
        }

        [Test]
        public void ApproachStopsAMarginInsideTheWeaponRange()
        {
            Assert.That(CombatApproachPlanner.ApproachRange(10f), Is.EqualTo(9.25f).Within(0.0001f));
            Assert.That(CombatApproachPlanner.ApproachRange(1.5f), Is.EqualTo(0.75f).Within(0.0001f));
            Assert.That(CombatApproachPlanner.ApproachRange(0.4f), Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(CombatApproachPlanner.ApproachRange(1f), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(
                CombatApproachPlanner.PlanarDistance(new Vector3(0f, 5f, 0f), new Vector3(3f, -2f, 4f)),
                Is.EqualTo(5f).Within(0.0001f));
        }

        [Test]
        public void NoWeaponMeansNoApproach()
        {
            var planner = new CombatApproachPlanner();

            var decision = planner.Update(Input(MobId, null, 20f, false, false, null, 0f));

            Assert.That(decision.Action, Is.EqualTo(CombatApproachAction.None));
            Assert.That(planner.TargetEntityId, Is.EqualTo(MobId));

            // Once the bow is known, the approach starts.
            decision = planner.Update(Input(MobId, 10f, 20f, false, false, null, 0.1f));
            Assert.That(decision.Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(decision.Range, Is.EqualTo(9.25f).Within(0.0001f));
        }

        [Test]
        public void ApproachWalksAgainWhenTheTargetMovesOrTheWorkerReportsOutOfRange()
        {
            var planner = new CombatApproachPlanner();
            Assert.That(
                planner.Update(Input(MobId, 10f, 20f, false, false, null, 0f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));

            // While walking, a target close to the planned goal changes nothing.
            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, true, true, RealtimeCombatAttackStatus.Moving, 2f, targetX: 21f)).Action,
                Is.EqualTo(CombatApproachAction.None));

            // A target that moved away from the goal gets a new route.
            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, true, true, RealtimeCombatAttackStatus.Moving, 2.5f, targetX: 23f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));

            // Standing and attacking never walks, even beyond the planar range.
            Assert.That(
                planner.Update(Input(MobId, 10f, 10.4f, false, true, RealtimeCombatAttackStatus.Attacking, 9f)).Action,
                Is.EqualTo(CombatApproachAction.None));

            // A target out of range walks again, but not more than once per retry interval.
            var decision = planner.Update(Input(MobId, 10f, 12f, false, true, RealtimeCombatAttackStatus.OutOfRange, 10f));
            Assert.That(decision.Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(decision.Range, Is.EqualTo(9.25f).Within(0.0001f));
            Assert.That(
                planner.Update(Input(MobId, 10f, 12f, false, true, RealtimeCombatAttackStatus.OutOfRange, 10.5f)).Action,
                Is.EqualTo(CombatApproachAction.None));

            // Within the planar range the worker still measures out of range: walk a margin closer.
            decision = planner.Update(Input(MobId, 10f, 9.5f, false, true, RealtimeCombatAttackStatus.OutOfRange, 12f));
            Assert.That(decision.Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(decision.Range, Is.EqualTo(8.75f).Within(0.0001f));
        }

        // An ability made the target the attack target, and the worker already attacks it from
        // where the character stands: it takes no step, which would cancel a cast. It walks once
        // the target is out of range, and an order to attack while it walks still approaches.
        [Test]
        public void ACharacterThatAlreadyAttacksStartsNoFirstApproach()
        {
            var planner = new CombatApproachPlanner();
            Assert.That(
                planner.Update(Input(MobId, 10f, 9.9f, false, false, RealtimeCombatAttackStatus.Attacking, 0f)).Action,
                Is.EqualTo(CombatApproachAction.None));

            var decision = planner.Update(Input(MobId, 10f, 12f, false, false, RealtimeCombatAttackStatus.OutOfRange, 2f, targetX: 22f));
            Assert.That(decision.Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(decision.Range, Is.EqualTo(9.25f).Within(0.0001f));

            Assert.That(
                new CombatApproachPlanner().Update(Input(MobId, 10f, 9.9f, true, false, RealtimeCombatAttackStatus.Attacking, 0f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));
        }

        [Test]
        public void BlockedLineOfSightWalksCloserEachTime()
        {
            var planner = new CombatApproachPlanner();
            planner.Update(Input(MobId, 10f, 20f, false, false, null, 0f));

            var first = planner.Update(Input(MobId, 10f, 9f, false, true, RealtimeCombatAttackStatus.LineOfSightBlocked, 5f));
            Assert.That(first.Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(first.Range, Is.EqualTo(7f).Within(0.0001f));

            var second = planner.Update(Input(MobId, 10f, 7f, false, true, RealtimeCombatAttackStatus.LineOfSightBlocked, 7f));
            Assert.That(second.Range, Is.EqualTo(5f).Within(0.0001f));

            var closest = planner.Update(Input(MobId, 10f, 1f, false, true, RealtimeCombatAttackStatus.LineOfSightBlocked, 9f));
            Assert.That(closest.Range, Is.EqualTo(CombatApproachPlanner.MinimumRange));

            // A clear line of sight restores the weapon range for the next approach.
            planner.Update(Input(MobId, 10f, 1f, false, true, RealtimeCombatAttackStatus.Attacking, 11f));
            Assert.That(planner.RequestedRange, Is.EqualTo(9.25f).Within(0.0001f));
        }

        [Test]
        public void LosingTheTargetStopsOnlyTheApproachItself()
        {
            var planner = new CombatApproachPlanner();
            planner.Update(Input(MobId, 10f, 20f, false, false, null, 0f));

            Assert.That(
                planner.Update(Input(0, 10f, 20f, true, true, null, 1f)).Action,
                Is.EqualTo(CombatApproachAction.Stop));

            // A walk that a newer click started is not the approach's to stop.
            planner.Update(Input(MobId, 10f, 20f, false, false, null, 2f));
            Assert.That(
                planner.Update(Input(0, 10f, 20f, true, false, null, 3f)).Action,
                Is.EqualTo(CombatApproachAction.None));

            // A new target, or a reset of the same one, starts a fresh approach.
            planner.Update(Input(MobId, 10f, 20f, false, false, null, 4f));
            Assert.That(
                planner.Update(Input(PlayerId, 10f, 20f, false, false, null, 4.1f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));
            planner.Reset();
            Assert.That(
                planner.Update(Input(PlayerId, 10f, 20f, true, true, null, 4.2f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));
        }

        // A step cancels a cast, so while the character casts the approach starts no walk and
        // stops its own; a walk the player ordered is not the approach's and goes on. After the
        // cast the approach walks again when the target is out of reach.
        [Test]
        public void ACastHoldsTheApproach()
        {
            var planner = new CombatApproachPlanner();
            Assert.That(
                planner.Update(Input(MobId, 10f, 20f, false, false, null, 0f, isCasting: true)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "No first approach during a cast.");

            Assert.That(
                planner.Update(Input(MobId, 10f, 20f, false, false, null, 0.1f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, true, true, RealtimeCombatAttackStatus.Moving, 3f, targetX: 30f, isCasting: true)).Action,
                Is.EqualTo(CombatApproachAction.Stop),
                "The approach's own walk stops, even toward a target that moved away.");
            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, true, false, RealtimeCombatAttackStatus.Moving, 3.1f, isCasting: true)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "A walk the player ordered goes on.");
            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, false, true, RealtimeCombatAttackStatus.OutOfRange, 6f, isCasting: true)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "Out of range during the cast, no walk.");

            Assert.That(
                planner.Update(Input(MobId, 10f, 15f, false, true, RealtimeCombatAttackStatus.OutOfRange, 6.1f)).Action,
                Is.EqualTo(CombatApproachAction.Approach),
                "After the cast the approach goes on.");
        }

        [Test]
        public void ApproachWaitsForTheTargetPresentation()
        {
            var planner = new CombatApproachPlanner();
            var input = new CombatApproachInput(MobId, 10f, Vector3.zero, null, false, false, null, 0f);

            Assert.That(planner.Update(input).Action, Is.EqualTo(CombatApproachAction.None));
            Assert.That(
                planner.Update(Input(MobId, 10f, 20f, false, false, null, 0.1f)).Action,
                Is.EqualTo(CombatApproachAction.Approach));
        }

        // The walk toward a friend follows the friend: while it walks, a friend that moved more
        // than the attack approach's ReplanDistance from the goal gets a new route, and after the
        // character arrived a friend that walked out of range is walked to again, at most once per
        // RetrySeconds. It stays out of the way of every other walk.
        [Test]
        public void TheWalkTowardAFriendFollowsTheFriend()
        {
            const int Walk = 7;
            var planner = new FriendWalkPlanner();
            Assert.That(planner.Update(FriendInput(Walk, 20f, true, 0f)).Action, Is.EqualTo(CombatApproachAction.None), "No walk, nothing to plan.");

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.FriendEntityId, Is.EqualTo(FriendId));
            Assert.That(
                planner.Update(FriendInput(Walk, 20f + CombatApproachPlanner.ReplanDistance + 0.5f, true, 0.5f)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "Not again within the retry time.");
            Assert.That(
                planner.Update(FriendInput(Walk, 20f + CombatApproachPlanner.ReplanDistance - 0.1f, true, 2f)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "A friend that stays near the goal keeps the route.");
            var replan = planner.Update(FriendInput(Walk, 20f + CombatApproachPlanner.ReplanDistance + 0.1f, true, 2f));
            Assert.That((replan.Action, replan.Range), Is.EqualTo((CombatApproachAction.Approach, 9.25f)));
            planner.Replanned(new Vector3(21.6f, 0f, 0f), Walk + 1, 2f);

            // Arrived and still: only a friend beyond the ability's range is walked to again.
            Assert.That(planner.Update(FriendInput(Walk + 1, 9.9f, false, 4f)).Action, Is.EqualTo(CombatApproachAction.None));
            Assert.That(planner.Update(FriendInput(Walk + 1, 10.1f, false, 4f)).Action, Is.EqualTo(CombatApproachAction.Approach));
            Assert.That(planner.Update(FriendInput(Walk + 1, null, false, 6f)).Action, Is.EqualTo(CombatApproachAction.None), "No view, no walk.");
        }

        // A move the player orders, or any other navigation request, takes the walk over: the
        // planner lets go of it and never stops it. Ending the walk stops only its own walk that
        // still runs, and a cast stops it, since a step would cancel the cast.
        [Test]
        public void TheWalkTowardAFriendStopsOnlyItself()
        {
            const int Walk = 7;
            var planner = new FriendWalkPlanner();

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.Update(FriendInput(Walk + 1, 30f, true, 2f)).Action, Is.EqualTo(CombatApproachAction.None), "The player's move goes on.");
            Assert.That(planner.FriendEntityId, Is.Zero);
            Assert.That(planner.End(Walk + 1, true).Action, Is.EqualTo(CombatApproachAction.None));

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.End(Walk + 1, true).Action, Is.EqualTo(CombatApproachAction.None), "Ending leaves the player's move alone.");

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.End(Walk, false).Action, Is.EqualTo(CombatApproachAction.None), "A walk that arrived has nothing to stop.");

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.End(Walk, true).Action, Is.EqualTo(CombatApproachAction.Stop));
            Assert.That(planner.FriendEntityId, Is.Zero);
            Assert.That(planner.End(Walk, true).Action, Is.EqualTo(CombatApproachAction.None), "Ended once.");

            planner.Started(FriendId, 10f, new Vector3(20f, 0f, 0f), Walk, 0f);
            Assert.That(planner.Update(FriendInput(Walk, 20f, true, 0.5f, isCasting: true)).Action, Is.EqualTo(CombatApproachAction.Stop));
            Assert.That(planner.FriendEntityId, Is.Zero);
        }

        // The walk measures as the slot does, to the friend's bounds in three dimensions: a friend
        // 5 m above the character at a ground distance inside the range is out of the slot's range,
        // so the walk goes to the ground distance at which the slot's measure equals the range,
        // less the margin, and walks closer again from where it stood. A friend that no ground
        // distance brings into range, because its height alone exceeds the range, is no walk.
        [Test]
        public void TheWalkTowardAFriendAboveTheCharacterMeasuresLikeTheSlot()
        {
            const int Walk = 7;
            const float Range = 10f;
            const float Radius = 0.4f;
            const float Height = 1.8f;
            var friend = new Vector3(9.5f, 5f, 0f);
            Assert.That(
                AbilityTargetDistance.To(Vector3.zero, friend, Radius, Height),
                Is.GreaterThan(Range),
                "The slot shows the friend out of range.");
            Assert.That(CombatApproachPlanner.PlanarDistance(Vector3.zero, friend), Is.LessThan(Range));

            // At the ground distance it reaches, the slot's measure is the range.
            var reach = AbilityTargetDistance.GroundReach(Range, 0f, friend, Radius, Height);
            Assert.That(reach.HasValue, Is.True);
            var atReach = new Vector3(friend.x - reach.Value, 0f, 0f);
            Assert.That(AbilityTargetDistance.To(atReach, friend, Radius, Height), Is.EqualTo(Range).Within(0.001f));

            var walkRange = FriendWalkPlanner.WalkRange(Range, Vector3.zero, friend, Radius, Height);
            Assert.That(walkRange, Is.EqualTo(CombatApproachPlanner.ApproachRange(reach.Value)).Within(0.0001f));
            Assert.That(walkRange, Is.LessThan(CombatApproachPlanner.PlanarDistance(Vector3.zero, friend)), "It walks closer.");
            var arrived = new Vector3(friend.x - walkRange.Value, 0f, 0f);
            Assert.That(AbilityTargetDistance.To(arrived, friend, Radius, Height), Is.LessThan(Range), "In the slot's range there.");

            var planner = new FriendWalkPlanner();
            planner.Started(FriendId, Range, friend, Walk, 0f);
            Assert.That(planner.Range, Is.EqualTo(Range));
            var again = planner.Update(FriendInput(Walk, friend.x, false, 2f, friendY: friend.y, radius: Radius, height: Height));
            Assert.That(again.Action, Is.EqualTo(CombatApproachAction.Approach), "Standing where the slot measures out of range.");
            Assert.That(again.Range, Is.EqualTo(walkRange.Value).Within(0.0001f));
            Assert.That(
                planner.Update(FriendInput(Walk, reach.Value - 0.1f, false, 4f, friendY: friend.y, radius: Radius, height: Height)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "Within the reach the slot measures it in range.");

            // Its height alone exceeds the range: no ground distance reaches it.
            var high = new Vector3(2f, 11f, 0f);
            Assert.That(AbilityTargetDistance.GroundReach(Range, 0f, high, Radius, Height), Is.Null);
            Assert.That(FriendWalkPlanner.WalkRange(Range, Vector3.zero, high, Radius, Height), Is.Null);
            Assert.That(
                FriendWalkPlanner.WalkRange(Range, new Vector3(0f, 15f, 0f), Vector3.zero, Radius, Height),
                Is.Null,
                "A friend far below the character as well.");
            planner.Started(FriendId, Range, high, Walk, 0f);
            Assert.That(
                planner.Update(FriendInput(Walk, high.x, false, 2f, friendY: high.y, radius: Radius, height: Height)).Action,
                Is.EqualTo(CombatApproachAction.None),
                "A friend that climbed out of reach is not walked to.");
        }

        private const ulong FriendId = 77;

        // The character stands at the origin and the friend at (friendX, friendY, 0), or has no
        // view; a friend at the character's height has bounds of no size unless named.
        private static FriendWalkInput FriendInput(
            int navigationIntentId,
            float? friendX,
            bool isMoving,
            float time,
            bool isCasting = false,
            float friendY = 0f,
            float radius = 0f,
            float height = 0f)
        {
            return new FriendWalkInput(
                navigationIntentId,
                Vector3.zero,
                friendX.HasValue ? new Vector3(friendX.Value, friendY, 0f) : (Vector3?)null,
                radius,
                height,
                isMoving,
                isCasting,
                time);
        }

        private static void AssertDescribed(
            WorldPointerCandidate candidate,
            WorldActorClientState actors,
            CombatClickTargetKind kind,
            ulong entityId)
        {
            var described = CombatClickRules.Describe(candidate, actors);
            Assert.That(described.Kind, Is.EqualTo(kind));
            Assert.That(described.EntityId, Is.EqualTo(entityId));
        }

        // The character stands at the origin and the target at (distance, 0, 0) unless
        // targetX moves it.
        private static CombatApproachInput Input(
            ulong target,
            float? weaponRange,
            float distance,
            bool isMoving,
            bool ownsNavigation,
            RealtimeCombatAttackStatus? status,
            float time,
            float? targetX = null,
            bool isCasting = false)
        {
            return new CombatApproachInput(
                target,
                weaponRange,
                Vector3.zero,
                new Vector3(targetX ?? distance, 0f, 0f),
                isMoving,
                ownsNavigation,
                status,
                time,
                isCasting);
        }

        private static CharacterCollisionSettings CollisionSettings()
        {
            return new CharacterCollisionSettings(0.4f, 1.8f, 0.35f, 45f, 0.2f, 0.25f, 4);
        }

        private static RealtimeCombatIntentResult Result(
            Guid operationId,
            RealtimeCombatIntentKind kind,
            bool succeeded,
            ulong target,
            RealtimeError error = null)
        {
            return new RealtimeCombatIntentResult(operationId, kind, succeeded, target, error);
        }

        private static RealtimeCombatantState Combatant(
            ulong entityId,
            RealtimeCombatLifeState lifeState = RealtimeCombatLifeState.Alive,
            long revision = 1)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            return new RealtimeCombatantState(entityId, revision, dead ? 0 : 40, 50, lifeState, false, 0, 0, 0, 0, false, fallsForward: false);
        }

        private static RealtimeOwnerCombatState Owner(
            long revision,
            RealtimeCombatLifeState lifeState,
            ulong target = 0)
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
                dead ? 0 : target,
                dead
                    ? RealtimeCombatAttackStatus.Dead
                    : target == 0 ? RealtimeCombatAttackStatus.Idle : RealtimeCombatAttackStatus.Attacking,
                0,
                0,
                Guid.Empty,
                0,
                fallsForward: false);
        }

        private static RealtimeWorldActorSpawn Spawn(ulong entityId, RealtimeWorldActorKind kind)
        {
            var mob = kind == RealtimeWorldActorKind.Mob;
            return new RealtimeWorldActorSpawn(
                entityId,
                Guid.NewGuid(),
                mob ? "mob.feral_wolf" : "npc.city_services",
                mob ? "local.feral_wolf" : "local.city_services",
                kind,
                mob ? "wild" : "city",
                mob ? RealtimeWorldActorDisposition.Hostile : RealtimeWorldActorDisposition.Friendly,
                (ushort)(mob ? 2 : 0),
                mob ? RealtimeWorldActorAggression.Aggressive : RealtimeWorldActorAggression.None,
                mob ? "mob.feral_wolf" : "npc.city_services",
                1,
                1,
                true,
                2.5f,
                0f,
                -1f,
                270f,
                RealtimeWorldActorActivityTier.EventDriven,
                0,
                false,
                0f,
                0.5f,
                0f,
                0.8f,
                1f,
                1.4f,
                mob
                    ? new RealtimeWorldActorMenuOption[0]
                    : new[] { new RealtimeWorldActorMenuOption("services.dialogue", RealtimeWorldActorCapabilityKind.Dialogue) });
        }

        private sealed class RecordingProvider : IWorldMenuProvider
        {
            private readonly string name;
            private readonly List<string> calls;

            public RecordingProvider(string name, List<string> calls)
            {
                this.name = name;
                this.calls = calls;
            }

            public void AddWorldMenuOptions(WorldMenuBuilder menu)
            {
                calls.Add(name);
            }

            public bool ExecuteWorldMenuOption(WorldMenuOption option)
            {
                return false;
            }
        }

        private sealed class FakeTarget : IWorldInteractionTarget
        {
            public FakeTarget(bool active)
            {
                IsTargetActive = active;
                TargetRuntimeId = Guid.NewGuid();
            }

            public RealtimeWorldInteractionTargetKind TargetKind =>
                RealtimeWorldInteractionTargetKind.WorldActor;
            public ulong TargetEntityId => NpcId;
            public Guid TargetRuntimeId { get; }
            public long TargetRevision => 1;
            public bool IsTargetActive { get; }
            public string TargetDisplayName => "Npc";
            public Vector3 TargetPosition => Vector3.zero;
        }
    }
}
