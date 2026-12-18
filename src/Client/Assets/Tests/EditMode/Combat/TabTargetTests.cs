using System;
using System.Collections.Generic;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Tab: which combatants it may pick, the line of sight it measures on the client's World
    // collision, and the cycle through the candidates, nearest first.
    public sealed class TabTargetTests
    {
        private const ulong MobId = 11;
        private const ulong PlayerId = 21;
        private static readonly Vector3 InView = new Vector3(0.5f, 0.5f, 10f);
        private static readonly Func<Vector3, Vector3, bool> ClearSight = (eye, target) => true;
        private static readonly Func<Vector3, Vector3, bool> BlockedSight = (eye, target) => false;

        [Test]
        public void TheCycleGoesNearestFirstAndStartsAgain()
        {
            var cycle = new TabTargetCycle();
            var candidates = Candidates((3, 30f), (1, 10f), (2, 20f));

            Assert.That(cycle.Next(candidates, 0), Is.EqualTo(1));
            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(2));
            Assert.That(cycle.Next(candidates, 2), Is.EqualTo(3));

            // Every candidate was visited: the cycle starts again from the nearest.
            Assert.That(cycle.Next(candidates, 3), Is.EqualTo(1));
            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(2));
        }

        [Test]
        public void EqualDistancesGoByEntityId()
        {
            var cycle = new TabTargetCycle();
            var candidates = Candidates((7, 10f), (5, 10f), (9, 4f));

            Assert.That(cycle.Next(candidates, 0), Is.EqualTo(9));
            Assert.That(cycle.Next(candidates, 9), Is.EqualTo(5));
            Assert.That(cycle.Next(candidates, 5), Is.EqualTo(7));
        }

        // A target chosen by a click counts as visited, so the cycle goes on past it.
        [Test]
        public void TheCurrentTargetIsSkippedAndAForeignChangeStartsANewCycle()
        {
            var cycle = new TabTargetCycle();
            var candidates = Candidates((1, 10f), (2, 20f), (3, 30f));

            Assert.That(cycle.Next(candidates, 2), Is.EqualTo(1));
            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(3));
            Assert.That(cycle.Next(candidates, 3), Is.EqualTo(1), "The restart skips the current target.");

            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(2));

            // The target changed by a click: the visited ones count no more, except the clicked one.
            Assert.That(cycle.Next(candidates, 3), Is.EqualTo(1));
            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(2));

            // A released target starts again from the nearest.
            Assert.That(cycle.Next(candidates, 0), Is.EqualTo(1));

            cycle.Reset();
            Assert.That(cycle.Next(candidates, 1), Is.EqualTo(2));
        }

        [Test]
        public void OneCandidateThatIsTheTargetAndNoCandidateChangeNothing()
        {
            var cycle = new TabTargetCycle();
            var single = Candidates((4, 10f));

            Assert.That(cycle.Next(single, 0), Is.EqualTo(4));
            Assert.That(cycle.Next(single, 4), Is.Zero);
            Assert.That(cycle.Next(single, 4), Is.Zero);
            Assert.That(cycle.Next(Candidates(), 4), Is.Zero);
            Assert.That(cycle.Next(Candidates(), 0), Is.Zero);
            Assert.That(cycle.Next(null, 0), Is.Zero);
        }

        [Test]
        public void CandidatesThatAppearOrGoBetweenPressesAreTakenAsTheyAre()
        {
            var cycle = new TabTargetCycle();
            Assert.That(cycle.Next(Candidates((1, 10f), (2, 20f)), 0), Is.EqualTo(1));

            // A nearer hostile came into view and the second went.
            Assert.That(cycle.Next(Candidates((1, 10f), (5, 5f)), 1), Is.EqualTo(5));

            // The current target left the candidates, such as behind a wall.
            Assert.That(cycle.Next(Candidates((2, 20f)), 5), Is.EqualTo(2));
            Assert.That(cycle.Next(Candidates((2, 20f), (1, 10f)), 2), Is.EqualTo(1));
        }

        [Test]
        public void ALivingHostileInFrontOfTheCameraWithinReachAndInSightIsACandidate()
        {
            var owner = Owner(RealtimeCombatLifeState.Alive);
            var mob = new CombatClickTarget(CombatClickTargetKind.Mob, MobId);

            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, InView, ClearSight), Is.True);

            // Dead, walking home, or without combat state.
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId, RealtimeCombatLifeState.Dead), 10f, InView, ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId, RealtimeCombatLifeState.Evading), 10f, InView, ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, null, 10f, InView, ClearSight), Is.False);

            // Too far, behind the camera, outside the picture, or out of sight.
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), TabTargetRules.MaximumDistance, InView, ClearSight), Is.True);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), TabTargetRules.MaximumDistance + 0.1f, InView, ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, new Vector3(0.5f, 0.5f, -10f), ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, new Vector3(1.2f, 0.5f, 10f), ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, new Vector3(0.5f, -0.1f, 10f), ClearSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, InView, BlockedSight), Is.False);
            Assert.That(IsCandidate(mob, owner, false, Combatant(MobId), 10f, InView, null), Is.False);

            // A dead character picks nothing.
            Assert.That(IsCandidate(mob, Owner(RealtimeCombatLifeState.Dead), false, Combatant(MobId), 10f, InView, ClearSight), Is.False);
        }

        [Test]
        public void AnotherPlayerIsACandidateOnlyWhenTheShardAllowsPlayerVersusPlayer()
        {
            var owner = Owner(RealtimeCombatLifeState.Alive);
            var player = new CombatClickTarget(CombatClickTargetKind.Player, PlayerId);
            var other = new CombatClickTarget(CombatClickTargetKind.Other, PlayerId);

            Assert.That(IsCandidate(player, owner, false, Combatant(PlayerId), 10f, InView, ClearSight), Is.False);
            Assert.That(IsCandidate(player, owner, true, Combatant(PlayerId), 10f, InView, ClearSight), Is.True);
            Assert.That(IsCandidate(other, owner, true, Combatant(PlayerId), 10f, InView, ClearSight), Is.False);
        }

        // The line of sight is measured from the character's eye, the worker's eye height above
        // its root, to the target's center.
        [Test]
        public void TheLineOfSightIsMeasuredFromTheEye()
        {
            var seen = new List<(Vector3 Eye, Vector3 Target)>();
            Func<Vector3, Vector3, bool> recording = (eye, target) =>
            {
                seen.Add((eye, target));
                return true;
            };

            Assert.That(
                TabTargetRules.IsCandidate(
                    new CombatClickTarget(CombatClickTargetKind.Mob, MobId),
                    Owner(RealtimeCombatLifeState.Alive),
                    false,
                    Combatant(MobId),
                    new Vector3(1f, 2f, 3f),
                    new Vector3(1f, 2f, 8f),
                    new Vector3(1f, 2.7f, 8f),
                    InView,
                    recording),
                Is.True);
            Assert.That(seen.Count, Is.EqualTo(1));
            Assert.That(Vector3.Distance(seen[0].Eye, new Vector3(1f, 3.6f, 3f)), Is.LessThan(0.0001f));
            Assert.That(seen[0].Target, Is.EqualTo(new Vector3(1f, 2.7f, 8f)));
        }

        // The fixture World has a wall from x -4 to 4 at z 4, three metres high, on open ground.
        [Test]
        public void TheWorldCollisionBlocksTheLineOfSight()
        {
            var world = FixtureCollisionWorld.Create();
            var buffer = new CollisionQueryBuffer();
            var eye = TabTargetRules.EyeOf(Vector3.zero);

            Assert.That(TabTargetRules.HasLineOfSight(world, buffer, eye, new Vector3(0f, 1f, 8f)), Is.False);
            Assert.That(TabTargetRules.HasLineOfSight(world, buffer, eye, new Vector3(10f, 1f, -4f)), Is.True);
            Assert.That(TabTargetRules.HasLineOfSight(world, buffer, eye, eye), Is.True);
            Assert.That(TabTargetRules.HasLineOfSight(null, buffer, eye, new Vector3(10f, 1f, -4f)), Is.False);
        }

        private static bool IsCandidate(
            CombatClickTarget target,
            RealtimeOwnerCombatState owner,
            bool playerVersusPlayer,
            RealtimeCombatantState state,
            float distance,
            Vector3 viewport,
            Func<Vector3, Vector3, bool> lineOfSight)
        {
            var targetPosition = new Vector3(0f, 0f, distance);
            return TabTargetRules.IsCandidate(
                target,
                owner,
                playerVersusPlayer,
                state,
                Vector3.zero,
                targetPosition,
                targetPosition + Vector3.up,
                viewport,
                lineOfSight);
        }

        private static List<TabTargetCandidate> Candidates(params (ulong EntityId, float Distance)[] entries)
        {
            var candidates = new List<TabTargetCandidate>();
            foreach (var entry in entries)
            {
                candidates.Add(new TabTargetCandidate(entry.EntityId, entry.Distance));
            }

            return candidates;
        }

        private static RealtimeCombatantState Combatant(
            ulong entityId,
            RealtimeCombatLifeState lifeState = RealtimeCombatLifeState.Alive)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            return new RealtimeCombatantState(entityId, 1, dead ? 0 : 40, 50, lifeState, false, 0, 0, 0, 0, false, fallsForward: false);
        }

        private static RealtimeOwnerCombatState Owner(RealtimeCombatLifeState lifeState)
        {
            var dead = lifeState == RealtimeCombatLifeState.Dead;
            return new RealtimeOwnerCombatState(
                1,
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
                Guid.Empty,
                0,
                fallsForward: false);
        }
    }
}
