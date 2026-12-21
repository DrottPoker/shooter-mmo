using System.Reflection;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.JoinedCombatWorld;

namespace Mmorpg.Client.Tests.EditMode
{
    // The hit that the integrated benchmark reads from the screen.
    [Category("BenchmarkInputs")]
    public sealed class FloatingDamageNumbersTests
    {
        private const ulong Fighter = RealtimeHubMessages.ControlledEntityId;

        private JoinedCombatWorld world;
        private GameObject eye;
        private GameObject layer;

        [SetUp]
        public void SetUp()
        {
            world = new JoinedCombatWorld();
            eye = new GameObject("Eye", typeof(Camera), typeof(OrbitCameraController));
            eye.transform.position = new Vector3(0f, 1f, 0f);
            typeof(LocalPlayerController).GetField("playerCamera", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(world.Player, eye.GetComponent<OrbitCameraController>());
            layer = new GameObject("Layer", typeof(RectTransform));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(layer);
            Object.DestroyImmediate(eye);
            world.Dispose();
        }

        // A resent packet can arrive together with the next hit, and both then show at once.
        [Test]
        public void TheFirstOfTwoHitsInOneFrameIsTheVisibleHit()
        {
            Assert.That(world.Views.PlayerCamera, Is.Not.Null);
            var numbers = new FloatingDamageNumbers((RectTransform)layer.transform, world.Texts) { TrackedSource = Fighter };
            numbers.OnEventsReceived(Hit(20, 30), world.Views);
            numbers.OnEventsReceived(Hit(16, 14), world.Views);
            Assert.That(numbers.VisibleHit, Is.Null);

            numbers.Update(world.Views, Time.unscaledTime);

            Assert.That(numbers.Count, Is.EqualTo(2));
            Assert.That(numbers.VisibleHit, Is.EqualTo($"{Fighter}/{MobId}/0/20/30/"));
        }

        private static RealtimeCombatEventBatch Hit(int damage, int health)
        {
            return new RealtimeCombatEventBatch(1300, new[]
            {
                new RealtimeCombatEvent(
                    RealtimeCombatEventKind.Hit, Fighter, MobId, 0, damage, RealtimeCombatDamageType.Normal, health,
                    RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, "")
            });
        }
    }
}
