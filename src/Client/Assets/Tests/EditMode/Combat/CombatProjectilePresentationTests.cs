using System.Linq;
using System.Reflection;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.JoinedCombatWorld;

namespace Mmorpg.Client.Tests.EditMode
{
    // Where an arrow in flight goes when its target changes place. Edit Mode's clock stands still
    // within a test, so the arrow stays where it started.
    public sealed class CombatProjectilePresentationTests
    {
        private JoinedCombatWorld world;
        private GameObject owner;
        private GameObject arrow;
        private CombatProjectilePresentation presentation;

        [SetUp]
        public void SetUp()
        {
            world = new JoinedCombatWorld();
            arrow = new GameObject("ArrowModel");
            owner = new GameObject("Projectiles");
            presentation = owner.AddComponent<CombatProjectilePresentation>();
            presentation.Initialize(world.Combat, world.Harness.Hub.Movement, null, world.Views, null, arrow);
            Invoke("OnEnable");
        }

        [TearDown]
        public void TearDown()
        {
            Invoke("OnDisable");
            Object.DestroyImmediate(owner);
            Object.DestroyImmediate(arrow);
            world.Dispose();
        }

        [Test]
        public void AnArrowFollowsItsTargetThroughAnOpeningOnTheSideItCameFrom()
        {
            var flying = LaunchAtFriend();
            var before = world.Friend.transform.InverseTransformPoint(flying.position);
            Assert.That(before.z, Is.LessThan(-10f), "The archer stands behind the friend.");

            // The friend comes out far away, facing another way.
            world.Friend.transform.SetPositionAndRotation(new Vector3(300f, 4f, 1065f), Quaternion.Euler(0f, 90f, 0f));
            Invoke("LateUpdate");

            var after = world.Friend.transform.InverseTransformPoint(flying.position);
            Assert.That(Vector3.Distance(after, before), Is.LessThan(0.01f));
            Assert.That(Vector3.Angle(flying.forward, Vector3.right), Is.LessThan(5f));
        }

        [Test]
        public void AnArrowKeepsItsStartWhenItsTargetWalksAndFliesOnWhenItLeavesTheView()
        {
            var flying = LaunchAtFriend();
            var start = flying.position;

            world.PlaceFriend(new Vector3(4f, 0f, 19f));
            Invoke("LateUpdate");
            Assert.That(Vector3.Distance(flying.position, start), Is.LessThan(0.01f));
            var direction = flying.forward;

            world.Friend.gameObject.SetActive(false);
            Invoke("LateUpdate");
            Assert.That(presentation.ActiveFlightCount, Is.EqualTo(1));
            Assert.That(Vector3.Angle(flying.forward, direction), Is.LessThan(0.1f));
        }

        private Transform LaunchAtFriend()
        {
            world.Harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(1300, new[]
            {
                new RealtimeCombatEvent(
                    RealtimeCombatEventKind.AttackReleased, RealtimeHubMessages.ControlledEntityId, FriendId, 1360, 0,
                    RealtimeCombatDamageType.Normal, 0, RealtimeCombatAttackStyle.Ranged,
                    RealtimeCombatAttackHand.MainHand, false, false, false, "")
            })));
            Assert.That(presentation.ActiveFlightCount, Is.EqualTo(1));
            return owner.transform.Cast<Transform>().Single();
        }

        private void Invoke(string method)
        {
            typeof(CombatProjectilePresentation).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(presentation, null);
        }
    }
}
