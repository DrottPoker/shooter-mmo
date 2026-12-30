using System.Reflection;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.JoinedCombatWorld;

namespace Mmorpg.Client.Tests.EditMode
{
    // The hit that the integrated benchmark reads from the screen, and the hits on targets that left.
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

        // The number of the killing blow stays above the nameplate's place when the Mob is gone.
        [Test]
        public void TheNumberOfAKillingBlowKeepsItsPlaceWhenTheMobIsGone()
        {
            var numbers = new FloatingDamageNumbers((RectTransform)layer.transform, world.Texts);
            var now = Time.unscaledTime;
            numbers.OnEventsReceived(Hit(20, 0), world.Views);
            numbers.Update(world.Views, now);
            var text = layer.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            var place = text.rectTransform.anchoredPosition;

            world.RemoveMob();
            Assert.That(world.Views.IsMob(MobId), Is.False);
            numbers.Update(world.Views, now);

            Assert.That(numbers.Count, Is.EqualTo(1));
            Assert.That(Vector2.Distance(text.rectTransform.anchoredPosition, place), Is.LessThan(0.01f));
        }

        // An arrow flies on when its target goes through an opening, and its hit shows where the
        // target was last seen.
        [Test]
        public void AProjectilesHitOnATargetThatLeftTheViewShowsWhereItWasLastSeen()
        {
            var numbers = new FloatingDamageNumbers((RectTransform)layer.transform, world.Texts);
            numbers.OnEventsReceived(HitOnFriend(), world.Views);
            Assert.That(numbers.Count, Is.EqualTo(1), "A target in view needs no projectile.");

            numbers.OnEventsReceived(ArrowAtFriend(), world.Views);
            world.PlaceFriend(new Vector3(0f, 0f, 12f));
            numbers.Update(world.Views, Time.unscaledTime);
            world.Friend.gameObject.SetActive(false);
            numbers.OnEventsReceived(HitOnFriend(), world.Views);
            Assert.That(numbers.Count, Is.EqualTo(2));
        }

        [Test]
        public void AHitOnATargetThatIsGoneShowsNothingWithoutAProjectileOrFarAwayOrLongAfterIt()
        {
            var numbers = new FloatingDamageNumbers((RectTransform)layer.transform, world.Texts);
            world.Friend.gameObject.SetActive(false);
            numbers.OnEventsReceived(HitOnFriend(), world.Views);
            Assert.That(numbers.Count, Is.Zero, "Nothing flew at it.");

            // The player went through the opening itself, so the place of the target is far away.
            world.Friend.gameObject.SetActive(true);
            numbers.OnEventsReceived(ArrowAtFriend(), world.Views);
            world.Friend.gameObject.SetActive(false);
            var here = world.Player.transform.position;
            world.Player.transform.position = here + new Vector3(0f, 0f, 900f);
            numbers.OnEventsReceived(HitOnFriend(), world.Views);
            Assert.That(numbers.Count, Is.Zero, "The player is in another place.");

            world.Player.transform.position = here;
            numbers.Update(world.Views, Time.unscaledTime + 6f);
            numbers.OnEventsReceived(HitOnFriend(), world.Views);
            Assert.That(numbers.Count, Is.Zero, "Every flight is over by then.");
        }

        private static RealtimeCombatEventBatch ArrowAtFriend()
        {
            return Batch(RealtimeCombatEventKind.AttackReleased, 1330, 0, 0);
        }

        private static RealtimeCombatEventBatch HitOnFriend()
        {
            return Batch(RealtimeCombatEventKind.Hit, 0, 7, 33);
        }

        private static RealtimeCombatEventBatch Batch(RealtimeCombatEventKind kind, uint tick, int damage, int health)
        {
            return new RealtimeCombatEventBatch(1300, new[]
            {
                new RealtimeCombatEvent(
                    kind, Fighter, FriendId, tick, damage, RealtimeCombatDamageType.Normal, health,
                    RealtimeCombatAttackStyle.Ranged, RealtimeCombatAttackHand.MainHand, false, false, false, "")
            });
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
