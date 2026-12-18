using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The pure rules behind the combat presentation: weapon range, the live arrow count,
    // the server clock and respawn countdown, projectile timing, the hand a started attack strikes
    // with, status labels, and the size of the target ring.
    public sealed class CombatPresentationTests
    {
        private ClientItemCatalog catalog;

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            ItemPresentationCatalogLoader.ResetCache();
            catalog = FixtureItemCatalog.Load();
        }

        [OneTimeTearDown]
        public void ResetCatalog()
        {
            ItemPresentationCatalogLoader.ResetCache();
        }

        [Test]
        public void WeaponRangeComesFromTheMainHandItemInTheBundledCatalog()
        {
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(catalog, Snapshot(Item("fixture.bow", 1)), out var range),
                Is.True);
            Assert.That(range, Is.EqualTo(10f));
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(catalog, Snapshot(Item("fixture.sword", 1)), out range),
                Is.True);
            Assert.That(range, Is.EqualTo(1.5f));

            // No weapon, a non-weapon item, or nothing loaded yet means no range.
            Assert.That(CombatLoadoutRules.TryGetWeaponRange(catalog, Snapshot(null), out range), Is.False);
            Assert.That(range, Is.Zero);
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(catalog, Snapshot(Item("fixture.arrow", 1)), out _),
                Is.False);
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(catalog, Snapshot(Item("fixture.unknown", 1)), out _),
                Is.False);
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(null, Snapshot(Item("fixture.bow", 1)), out _),
                Is.False);
            Assert.That(CombatLoadoutRules.TryGetWeaponRange(catalog, null, out _), Is.False);
            Assert.That(CombatLoadoutRules.TryGetWeaponRange((ItemDefinition)null, out _), Is.False);
        }

        // The ability bar reads the main hand's family, combat style, damage range, and the
        // loadout's range from the bundled catalog.
        [Test]
        public void TheMainHandWeaponNamesItsStyleDamageAndRange()
        {
            Assert.That(
                CombatLoadoutRules.TryGetMainHandWeapon(catalog, Snapshot(Item("fixture.sword", 1)), out var sword),
                Is.True);
            Assert.That(
                (sword.Family, sword.CombatStyle, sword.MinimumDamage, sword.MaximumDamage, sword.Range),
                Is.EqualTo(("blade", "melee", 6, 12, 1.5f)));
            Assert.That(
                CombatLoadoutRules.TryGetMainHandWeapon(catalog, Snapshot(Item("fixture.bow", 1)), out var bow),
                Is.True);
            Assert.That(
                (bow.Family, bow.CombatStyle, bow.MinimumDamage, bow.MaximumDamage, bow.Range),
                Is.EqualTo(("bow", "ranged", 10, 18, 10f)));

            Assert.That(CombatLoadoutRules.TryGetMainHandWeapon(catalog, Snapshot(null), out _), Is.False);
            Assert.That(CombatLoadoutRules.TryGetMainHandWeapon(catalog, Snapshot(Item("fixture.arrow", 1)), out _), Is.False);
            Assert.That(CombatLoadoutRules.TryGetMainHandWeapon(null, Snapshot(Item("fixture.bow", 1)), out _), Is.False);
            Assert.That(CombatLoadoutRules.TryGetMainHandWeapon(catalog, null, out _), Is.False);
        }

        // A Melee weapon in each hand reaches only as far as the shorter one, as the worker
        // resolves it; a shield or a bow beside a sword changes nothing.
        [Test]
        public void ADualWieldersRangeIsTheShorterWeapons()
        {
            var gameplay = FixtureItemCatalog.Gameplay();
            var sword = gameplay.Definitions.Single(definition => definition.Id == "fixture.sword");
            gameplay.Definitions = gameplay.Definitions
                .Concat(new[]
                {
                    new ItemDefinition
                    {
                        Id = "fixture.dagger",
                        Category = sword.Category,
                        EquipmentSlots = sword.EquipmentSlots,
                        Weapon = new ItemWeaponEntry
                        {
                            WeaponFamily = sword.Weapon.WeaponFamily,
                            DamageType = sword.Weapon.DamageType,
                            MinimumDamage = 1,
                            MaximumDamage = 2,
                            AttackIntervalSeconds = sword.Weapon.AttackIntervalSeconds,
                            Range = 1f,
                            ManaCost = 0
                        }
                    }
                })
                .ToArray();
            var withDagger = FixtureItemCatalog.Create(gameplay);

            float Range(string mainHand, string offHand)
            {
                Assert.That(
                    CombatLoadoutRules.TryGetWeaponRange(
                        withDagger,
                        Snapshot(withDagger, Item(mainHand, 1), offHand == null ? null : Item(offHand, 1)),
                        out var range),
                    Is.True);
                return range;
            }

            Assert.That(Range("fixture.sword", "fixture.sword"), Is.EqualTo(1.5f));
            Assert.That(Range("fixture.sword", "fixture.dagger"), Is.EqualTo(1f));
            Assert.That(Range("fixture.dagger", "fixture.sword"), Is.EqualTo(1f));
            Assert.That(Range("fixture.sword", "fixture.shield"), Is.EqualTo(1.5f));
            Assert.That(Range("fixture.sword", "fixture.bow"), Is.EqualTo(1.5f));
            Assert.That(Range("fixture.bow", "fixture.dagger"), Is.EqualTo(10f));
            Assert.That(
                CombatLoadoutRules.TryGetWeaponRange(withDagger, Snapshot(withDagger, null, Item("fixture.sword", 1)), out _),
                Is.False);
        }

        [Test]
        public void ArrowSlotShowsTheLiveCountOnlyForTheStackTheWorkerNames()
        {
            var equipped = Guid.NewGuid();

            Assert.That(
                CombatLoadoutRules.DisplayedAmmunitionQuantity(equipped, 500, Owner(equipped, 482)),
                Is.EqualTo(482));
            Assert.That(
                CombatLoadoutRules.DisplayedAmmunitionQuantity(equipped, 500, Owner(Guid.NewGuid(), 482)),
                Is.EqualTo(500));
            Assert.That(
                CombatLoadoutRules.DisplayedAmmunitionQuantity(equipped, 500, Owner(Guid.Empty, 0)),
                Is.EqualTo(500));
            Assert.That(
                CombatLoadoutRules.DisplayedAmmunitionQuantity(equipped, 500, null),
                Is.EqualTo(500));
            Assert.That(
                CombatLoadoutRules.DisplayedAmmunitionQuantity(equipped, 3, Owner(equipped, 0)),
                Is.Zero);

            // A live count that differs from the committed stack always shows, even 0 or 1.
            Assert.That(InventorySlotPresentation.LiveQuantityText(500, 482), Is.EqualTo("482"));
            Assert.That(InventorySlotPresentation.LiveQuantityText(3, 1), Is.EqualTo("1"));
            Assert.That(InventorySlotPresentation.LiveQuantityText(3, 0), Is.EqualTo("0"));
            Assert.That(InventorySlotPresentation.LiveQuantityText(500, 500), Is.EqualTo("500"));
            Assert.That(InventorySlotPresentation.LiveQuantityText(1, 1), Is.Empty);
            var texts = FixtureTexts.Ui();
            Assert.That(
                InventorySlotPresentation.LiveQuantityDescription(texts, "Equipped in Ammunition", 500, 482),
                Is.EqualTo("Equipped in Ammunition\n"
                    + texts.Format("ui/inventory/arrows-left", MessageArgument.Text("count", "482"))));
            Assert.That(
                InventorySlotPresentation.LiveQuantityDescription(texts, "Equipped in Ammunition", 500, 500),
                Is.EqualTo("Equipped in Ammunition"));
        }

        [Test]
        public void ServerClockAddsTheTimeSinceTheNewestOwnerSnapshot()
        {
            Assert.That(default(CombatServerClock).IsKnown, Is.False);
            Assert.That(default(CombatServerClock).SecondsUntil(500), Is.Zero);
            Assert.That(new CombatServerClock(0, 1f, 30).IsKnown, Is.False);
            Assert.That(new CombatServerClock(100, 1f, 0).IsKnown, Is.False);

            var clock = new CombatServerClock(1_000, 0.5f, 30);
            Assert.That(clock.IsKnown, Is.True);
            Assert.That(clock.SecondsUntil(1_150), Is.EqualTo(4.5f).Within(0.0001f));
            Assert.That(clock.SecondsUntil(1_000), Is.EqualTo(-0.5f).Within(0.0001f));
            Assert.That(clock.SecondsUntil(970), Is.EqualTo(-1.5f).Within(0.0001f));
            Assert.That(new CombatServerClock(1_000, -3f, 30).SecondsSinceLatestTick, Is.Zero);

            // Ticks wrap, so a respawn tick past the wrap is still ahead.
            var wrapping = new CombatServerClock(uint.MaxValue - 9, 0f, 30);
            Assert.That(wrapping.SecondsUntil(20), Is.EqualTo(1f).Within(0.0001f));
        }

        // The estimate of the worker's tick now counts the whole ticks since the newest owner
        // snapshot and wraps like the worker's tick.
        [Test]
        public void ServerClockEstimatesTheWorkersTickNow()
        {
            Assert.That(default(CombatServerClock).EstimatedTick, Is.Zero);
            Assert.That(new CombatServerClock(100, 1f, 0).EstimatedTick, Is.Zero);
            Assert.That(new CombatServerClock(1_000, 0f, 30).EstimatedTick, Is.EqualTo(1_000u));
            Assert.That(new CombatServerClock(1_000, 0.5f, 30).EstimatedTick, Is.EqualTo(1_015u));
            Assert.That(new CombatServerClock(1_000, 0.99f, 30).EstimatedTick, Is.EqualTo(1_029u));
            Assert.That(new CombatServerClock(uint.MaxValue - 9, 1f, 30).EstimatedTick, Is.EqualTo(20u));
        }

        // The ring stands a margin outside the target's bounds and never gets smaller than the
        // minimum, so a small target still shows one that reads from the camera.
        [Test]
        public void TheTargetRingFitsAroundTheTargetsBounds()
        {
            Assert.That(TargetRingPresentation.RingRadius(0f), Is.EqualTo(TargetRingPresentation.MinimumRadius));
            Assert.That(TargetRingPresentation.RingRadius(0.2f), Is.EqualTo(TargetRingPresentation.MinimumRadius));
            Assert.That(TargetRingPresentation.RingRadius(0.8f), Is.EqualTo(0.8f + TargetRingPresentation.Margin).Within(0.0001f));
            Assert.That(TargetRingPresentation.BandWidth, Is.LessThan(TargetRingPresentation.MinimumRadius));
        }

        [Test]
        public void ActorAndPlayerViewsKnowHowFarTheirBoundsReach()
        {
            var actors = FixtureTexts.ActorState();
            var spawn = new RealtimeWorldActorSpawn(
                31,
                Guid.NewGuid(),
                "mob.feral_wolf",
                "local.feral_wolf",
                RealtimeWorldActorKind.Mob,
                "wild",
                RealtimeWorldActorDisposition.Hostile,
                2,
                RealtimeWorldActorAggression.Aggressive,
                "mob.feral_wolf",
                1,
                1,
                true,
                0f,
                0f,
                0f,
                0f,
                RealtimeWorldActorActivityTier.EventDriven,
                0,
                false,
                0.2f,
                0.5f,
                0f,
                0.8f,
                1f,
                1.4f,
                new RealtimeWorldActorMenuOption[0]);
            Assert.That(actors.TryApplySpawn(spawn, out var error), Is.True, error);
            Assert.That(actors.TryGet(31, out var entry), Is.True);
            var mobObject = new GameObject("Mob");
            var playerObject = new GameObject("Player");
            try
            {
                var mob = mobObject.AddComponent<MobView>();
                mob.Initialize(entry);
                Assert.That(mob.TargetRadius, Is.EqualTo(0.7f).Within(0.0001f), "Half the depth, 1.4 m.");

                var player = playerObject.AddComponent<RemotePlayerView>();
                player.Initialize(41, "character", "Ada", RealtimePlayerArchetypeIds.Player, 30, 15, null, new CharacterCollisionSettings(0.4f, 1.8f, 0.35f, 45f, 0.2f, 0.25f, 4));
                Assert.That(player.TargetRadius, Is.EqualTo(0.4f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mobObject);
                UnityEngine.Object.DestroyImmediate(playerObject);
            }
        }

        [Test]
        public void RespawnCountdownRoundsUpToWholeSeconds()
        {
            var texts = FixtureTexts.Ui();
            Assert.That(
                CombatHudPresentation.RespawnCountdownText(false, 3f, texts),
                Is.EqualTo(texts.Get("ui/combat/respawning-soon")));
            Assert.That(CombatHudPresentation.RespawnCountdownText(true, 4.2f, texts), Is.EqualTo(RespawningIn(texts, "5")));
            Assert.That(CombatHudPresentation.RespawnCountdownText(true, 5f, texts), Is.EqualTo(RespawningIn(texts, "5")));
            Assert.That(CombatHudPresentation.RespawnCountdownText(true, 0.01f, texts), Is.EqualTo(RespawningIn(texts, "1")));
            Assert.That(
                CombatHudPresentation.RespawnCountdownText(true, 0f, texts),
                Is.EqualTo(texts.Get("ui/combat/respawning")));
            Assert.That(
                CombatHudPresentation.RespawnCountdownText(true, -2f, texts),
                Is.EqualTo(texts.Get("ui/combat/respawning")));

            var clock = new CombatServerClock(1_000, 0.25f, 30);
            Assert.That(
                CombatHudPresentation.RespawnCountdownText(clock.IsKnown, clock.SecondsUntil(1_150), texts),
                Is.EqualTo(RespawningIn(texts, "5")));
        }

        [Test]
        public void EveryAttackStatusButIdleHasItsOwnShortLabel()
        {
            var texts = FixtureTexts.Ui();
            var unknown = texts.Get(CombatHudPresentation.UnknownStatusKey);
            var labels = new Dictionary<RealtimeCombatAttackStatus, string>();
            Assert.That(CombatHudPresentation.AttackStatusLabel(RealtimeCombatAttackStatus.Idle, texts), Is.Empty, "An idle character shows no status.");
            foreach (RealtimeCombatAttackStatus status in Enum.GetValues(typeof(RealtimeCombatAttackStatus)))
            {
                if (status == RealtimeCombatAttackStatus.Idle)
                {
                    continue;
                }

                var label = CombatHudPresentation.AttackStatusLabel(status, texts);
                Assert.That(label, Is.Not.Empty, status.ToString());
                Assert.That(label, Does.Not.StartWith("["), status + " has no text.");
                Assert.That(label, Is.Not.EqualTo(unknown), status.ToString());
                Assert.That(label.Length, Is.LessThanOrEqualTo(24), status.ToString());
                labels.Add(status, label);
            }

            Assert.That(labels.Values.Distinct().Count(), Is.EqualTo(labels.Count));
            Assert.That(labels[RealtimeCombatAttackStatus.OutOfRange], Is.EqualTo(texts.Get("ui/combat/status-out-of-range")));
            Assert.That(labels[RealtimeCombatAttackStatus.WeaponMissing], Is.EqualTo(texts.Get("ui/combat/status-no-weapon")));
            Assert.That(labels[RealtimeCombatAttackStatus.NotEnoughMana], Is.EqualTo(texts.Get("ui/combat/status-not-enough-mana")));
            Assert.That(
                CombatHudPresentation.AttackStatusLabel((RealtimeCombatAttackStatus)200, texts),
                Is.EqualTo(unknown));
        }

        [Test]
        public void HealthBarsShowOnlyOverDamagedLivingCombatants()
        {
            Assert.That(CombatHudPresentation.ShowsHealthBar(40, 50, RealtimeCombatLifeState.Alive), Is.True);
            Assert.That(CombatHudPresentation.ShowsHealthBar(40, 50, RealtimeCombatLifeState.Evading), Is.True);
            Assert.That(CombatHudPresentation.ShowsHealthBar(50, 50, RealtimeCombatLifeState.Alive), Is.False);
            Assert.That(CombatHudPresentation.ShowsHealthBar(0, 50, RealtimeCombatLifeState.Dead), Is.False);
            Assert.That(CombatHudPresentation.ShowsHealthBar(0, 0, RealtimeCombatLifeState.Alive), Is.False);

            Assert.That(CombatHudPresentation.HealthFraction(25, 50), Is.EqualTo(0.5f));
            Assert.That(CombatHudPresentation.HealthFraction(80, 50), Is.EqualTo(1f));
            Assert.That(CombatHudPresentation.HealthFraction(10, 0), Is.Zero);
            Assert.That(CombatHudPresentation.HealthText(87, 100), Is.EqualTo("87 / 100"));
            var texts = FixtureTexts.Ui();
            Assert.That(
                CombatHudPresentation.ArrowCountText(true, 482, texts),
                Is.EqualTo(texts.Format("ui/combat/arrows", MessageArgument.Text("count", "482"))));
            Assert.That(
                CombatHudPresentation.ArrowCountText(false, 0, texts),
                Is.EqualTo(texts.Get("ui/combat/no-arrows")));
            Assert.That(
                CombatHudPresentation.ManaText(95, 100, texts),
                Is.EqualTo(texts.Format(
                    "ui/combat/mana",
                    MessageArgument.Text("mana", "95"),
                    MessageArgument.Text("maximum", "100"))));
            Assert.That(CombatHudPresentation.ManaText(0, 0, texts), Is.EqualTo(texts.Get("ui/combat/no-mana")));
            Assert.That(
                CombatHudPresentation.DamageColor(RealtimeCombatDamageType.Normal),
                Is.EqualTo(Color.white));
        }

        private static string RespawningIn(TextCatalog texts, string seconds)
        {
            return texts.Format("ui/combat/respawning-in", MessageArgument.Text("seconds", seconds));
        }

        // A plain hit shows its number in the damage type's color; a critical hit adds an
        // exclamation mark and is larger; a block adds its word; a dodge shows its word in grey.
        [Test]
        public void TheDamageNumberShowsHowTheHitWent()
        {
            var texts = FixtureTexts.Ui();

            var plain = CombatHudPresentation.DamageNumber(Hit(12, critical: false, blocked: false, dodged: false), texts);
            Assert.That(plain.Text, Is.EqualTo("12"));
            Assert.That(plain.Color, Is.EqualTo(CombatHudPresentation.DamageColor(RealtimeCombatDamageType.Fire)));
            Assert.That(plain.Scale, Is.EqualTo(CombatHudPresentation.NormalDamageScale));

            var critical = CombatHudPresentation.DamageNumber(Hit(30, critical: true, blocked: false, dodged: false), texts);
            Assert.That(critical.Text, Is.EqualTo("30!"));
            Assert.That(critical.Scale, Is.EqualTo(CombatHudPresentation.CriticalDamageScale));
            Assert.That(CombatHudPresentation.CriticalDamageScale, Is.GreaterThan(CombatHudPresentation.NormalDamageScale));

            var blocked = CombatHudPresentation.DamageNumber(Hit(25, critical: false, blocked: true, dodged: false), texts);
            Assert.That(blocked.Text, Is.EqualTo(Blocked(texts, "25")));
            Assert.That(blocked.Text, Does.Contain("25"));
            Assert.That(blocked.Scale, Is.EqualTo(CombatHudPresentation.NormalDamageScale));

            var both = CombatHudPresentation.DamageNumber(Hit(50, critical: true, blocked: true, dodged: false), texts);
            Assert.That(both.Text, Is.EqualTo(Blocked(texts, "50!")));
            Assert.That(both.Scale, Is.EqualTo(CombatHudPresentation.CriticalDamageScale));

            var dodged = CombatHudPresentation.DamageNumber(Hit(0, critical: false, blocked: false, dodged: true), texts);
            Assert.That(dodged.Text, Is.EqualTo(texts.Get("ui/combat/hit-dodged")));
            Assert.That(dodged.Text, Does.Not.Contain("0"));
            Assert.That(dodged.Color, Is.EqualTo(CombatHudPresentation.DodgedColor));
            Assert.That(dodged.Scale, Is.EqualTo(CombatHudPresentation.NormalDamageScale));

            Assert.That(CombatHudPresentation.DamageNumber(null, texts).Text, Is.Empty);
        }

        // A heal that restored health rises as a green number with a plus sign, as large as a
        // plain hit; a heal on full health shows nothing, and neither does any event but a hit or
        // a heal.
        [Test]
        public void AHealRisesAsAGreenNumberOnlyWhenItRestoredHealth()
        {
            var texts = FixtureTexts.Ui();

            var heal = CombatHudPresentation.RisingNumber(Healed(25), texts);
            Assert.That(heal.HasValue, Is.True);
            Assert.That(heal.Value.Text, Is.EqualTo("+25"));
            Assert.That(heal.Value.Color, Is.EqualTo(CombatHudPresentation.HealColor));
            Assert.That(heal.Value.Scale, Is.EqualTo(CombatHudPresentation.NormalDamageScale));
            Assert.That(CombatHudPresentation.HealColor.g, Is.GreaterThan(CombatHudPresentation.HealColor.r));

            Assert.That(CombatHudPresentation.RisingNumber(Healed(0), texts).HasValue, Is.False);
            Assert.That(CombatHudPresentation.RisingNumber(Hit(12, false, false, false), texts).Value.Text, Is.EqualTo("12"));
            Assert.That(CombatHudPresentation.RisingNumber(Released(RealtimeCombatAttackStyle.Melee, 1), texts).HasValue, Is.False);
            Assert.That(CombatHudPresentation.RisingNumber(null, texts).HasValue, Is.False);
        }

        private static RealtimeCombatEvent Healed(int restored)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.Healed,
                5,
                7,
                0,
                restored,
                RealtimeCombatDamageType.Normal,
                60,
                RealtimeCombatAttackStyle.Melee,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                string.Empty);
        }

        private static RealtimeCombatEvent Hit(int damage, bool critical, bool blocked, bool dodged)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.Hit,
                5,
                7,
                0,
                damage,
                RealtimeCombatDamageType.Fire,
                40,
                RealtimeCombatAttackStyle.Melee,
                RealtimeCombatAttackHand.MainHand,
                critical,
                blocked,
                dodged,
                string.Empty);
        }

        private static string Blocked(TextCatalog texts, string damage)
        {
            return texts.Format("ui/combat/hit-blocked", MessageArgument.Text("damage", damage));
        }

        [Test]
        public void OnlyReleasedAttacksThatLandLaterShowAProjectile()
        {
            Assert.That(CombatProjectileRules.IsProjectile(Released(110), 100), Is.True);
            Assert.That(CombatProjectileRules.IsProjectile(Released(100), 100), Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(Released(5), uint.MaxValue - 2), Is.True);
            Assert.That(
                CombatProjectileRules.IsProjectile(
                    new RealtimeCombatEvent(RealtimeCombatEventKind.Hit, 5, 7, 0, 12, RealtimeCombatDamageType.Normal, 38, RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, string.Empty),
                    100),
                Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(null, 100), Is.False);

            // An arrow lands at its impact tick by the server clock, or by the batch tick
            // before the first owner snapshot.
            Assert.That(
                CombatProjectileRules.RemainingFlightSeconds(new CombatServerClock(100, 0.1f, 30), 109, 100, 30),
                Is.EqualTo(0.2f).Within(0.0001f));
            Assert.That(
                CombatProjectileRules.RemainingFlightSeconds(default(CombatServerClock), 109, 100, 30),
                Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(
                CombatProjectileRules.RemainingFlightSeconds(default(CombatServerClock), 109, 100, 0),
                Is.Zero);

        }

        // A released Magic or Ranged ability whose impact tick lies after its batch, the release,
        // flies the projectile of an attack of its weapon until that tick; one that lands with the
        // release, a Melee ability, and the start or cancel of a cast fly nothing.
        [Test]
        public void OnlyReleasedMagicOrRangedAbilitiesThatLandLaterShowAProjectile()
        {
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Magic, 110), 100), Is.True);
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Ranged, 101), 100), Is.True);
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Magic, 5), uint.MaxValue - 2), Is.True);
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Magic, 100), 100), Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Ranged, 100), 100), Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(Released(RealtimeCombatAttackStyle.Melee, 110), 100), Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(Ability(RealtimeCombatEventKind.AbilityStarted, "ability.fire_bolt"), 100), Is.False);
            Assert.That(CombatProjectileRules.IsProjectile(Ability(RealtimeCombatEventKind.AbilityCancelled, "ability.fire_bolt"), 0), Is.False);

            // Fire Bolt's flight from the batch of its release to its impact tick.
            Assert.That(
                CombatProjectileRules.RemainingFlightSeconds(default(CombatServerClock), 115, 100, 30),
                Is.EqualTo(0.5f).Within(0.0001f));
        }

        // A started attack releases at its release tick, counted from its own batch, so its clip
        // strikes or looses as the batch of the release arrives.
        [Test]
        public void AStartedAttackReleasesAfterItsWindupFromItsBatch()
        {
            Assert.That(CombatProjectileRules.SecondsUntilRelease(124, 100, 30), Is.EqualTo(0.8f).Within(0.0001f));
            Assert.That(CombatProjectileRules.SecondsUntilRelease(100, 100, 30), Is.Zero);
            Assert.That(CombatProjectileRules.SecondsUntilRelease(9, uint.MaxValue - 20, 30), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(CombatProjectileRules.SecondsUntilRelease(124, 100, 0), Is.Zero);
        }

        // A started attack of the off hand reaches the body as one: it strikes with the off hand's
        // sword, mirrored, and one of the main hand with the main hand's, unmirrored.
        [Test]
        public void AnOffHandAttackStartsTheOffHandsStrikeOnTheBody()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                using (var content = TestBodyContent.Loaded())
                using (var meshes = new PlayerBodyMeshes(false, content))
                using (var materials = new PlayerBodyMaterials(content))
                {
                    var body = WeaponClipTests.AttackingBody(scene, meshes, out var locomotion, out _);
                    body.ApplyLook(BodyLook.Default.WithAttachment("IronSword", true).WithAttachment("IronSwordOffHand", true), materials);
                    var release = body.Weapon.AttackRelease;

                    Assert.That(CombatProjectileRules.PlayAttack(body, Started(RealtimeCombatAttackHand.OffHand), release, null), Is.True);
                    Assert.That(locomotion.ActionClip, Is.EqualTo("SwordSlash"));
                    Assert.That(locomotion.ActionMirrored, Is.True);

                    Assert.That(CombatProjectileRules.PlayAttack(body, Started(RealtimeCombatAttackHand.MainHand), release, null), Is.True);
                    Assert.That(locomotion.ActionMirrored, Is.False);

                    Assert.That(CombatProjectileRules.PlayAttack(null, Started(RealtimeCombatAttackHand.OffHand), release, null), Is.False);
                    Assert.That(CombatProjectileRules.PlayAttack(body, null, release, null), Is.False);
                }
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        // A released ability strikes with the main hand's sword, unmirrored also after a strike of
        // the off hand, whatever ability it names; the start or the cancel of an ability plays
        // nothing yet.
        [Test]
        public void AReleasedAbilityStrikesWithTheMainHandOnTheBody()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                using (var content = TestBodyContent.Loaded())
                using (var meshes = new PlayerBodyMeshes(false, content))
                using (var materials = new PlayerBodyMaterials(content))
                {
                    var body = WeaponClipTests.AttackingBody(scene, meshes, out var locomotion, out _);
                    body.ApplyLook(BodyLook.Default.WithAttachment("IronSword", true).WithAttachment("IronSwordOffHand", true), materials);
                    Assert.That(CombatProjectileRules.PlayAttack(body, Started(RealtimeCombatAttackHand.OffHand), body.Weapon.AttackRelease, null), Is.True);
                    Assert.That(locomotion.ActionMirrored, Is.True);

                    Assert.That(CombatProjectileRules.PlayAbility(body, Ability(RealtimeCombatEventKind.AbilityReleased, "ability.not_in_any_catalog"), null), Is.True);
                    Assert.That(locomotion.ActionClip, Is.EqualTo("SwordSlash"));
                    Assert.That(locomotion.ActionMirrored, Is.False);

                    Assert.That(CombatProjectileRules.PlayAbility(body, Ability(RealtimeCombatEventKind.AbilityStarted, "ability.heavy_strike"), null), Is.False);
                    Assert.That(CombatProjectileRules.PlayAbility(body, Ability(RealtimeCombatEventKind.AbilityCancelled, "ability.heavy_strike"), null), Is.False);
                    Assert.That(CombatProjectileRules.PlayAbility(null, Ability(RealtimeCombatEventKind.AbilityReleased, "ability.heavy_strike"), null), Is.False);
                    Assert.That(CombatProjectileRules.PlayAbility(body, null, null), Is.False);
                }
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static RealtimeCombatEvent Ability(RealtimeCombatEventKind kind, string abilityId)
        {
            return new RealtimeCombatEvent(
                kind,
                5,
                7,
                kind == RealtimeCombatEventKind.AbilityCancelled ? 0u : 110u,
                0,
                RealtimeCombatDamageType.Normal,
                0,
                RealtimeCombatAttackStyle.Melee,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                abilityId);
        }

        private static RealtimeCombatEvent Released(RealtimeCombatAttackStyle style, uint impactTick)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.AbilityReleased,
                5,
                7,
                impactTick,
                0,
                RealtimeCombatDamageType.Normal,
                0,
                style,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                "ability.fire_bolt");
        }

        private static RealtimeCombatEvent Started(RealtimeCombatAttackHand hand)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.AttackStarted,
                5,
                7,
                110,
                0,
                RealtimeCombatDamageType.Normal,
                0,
                RealtimeCombatAttackStyle.Melee,
                hand,
                false,
                false,
                false,
                string.Empty);
        }

        // CombatDeathPresentation tells every Mob's creature its life state every frame: it walks
        // the world actors without allocating, also without an actor presentation, and a Mob
        // finds its creature once instead of each frame.
        [Test]
        public void TheWorldActorsAreWalkedWithoutAllocatingAndAMobKnowsItsCreature()
        {
            var host = new GameObject("WorldActorPresentations");
            var creatureObject = new GameObject("Wolf");
            var plainObject = new GameObject("Capsule");
            try
            {
                var presentation = host.AddComponent<WorldActorPresentationController>();
                var located = new CombatantViewLocator(null, null, presentation);
                var unlocated = new CombatantViewLocator(null, null, null);
                var walked = 0;
                Assert.That(
                    ManagedAllocations.Of(() =>
                    {
                        foreach (var actor in located.WorldActors)
                        {
                            walked += actor != null ? 1 : 0;
                        }

                        foreach (var actor in unlocated.WorldActors)
                        {
                            walked += actor != null ? 1 : 0;
                        }
                    }),
                    Is.Zero);
                Assert.That(walked, Is.Zero);

                var actors = FixtureTexts.ActorState();
                Assert.That(actors.TryApplySpawn(MobSpawn(41), out var error), Is.True, error);
                Assert.That(actors.TryApplySpawn(MobSpawn(42), out error), Is.True, error);
                Assert.That(actors.TryGet(41, out var wolf), Is.True);
                Assert.That(actors.TryGet(42, out var capsule), Is.True);

                var creature = creatureObject.AddComponent<CreatureAnimator>();
                var wolfView = creatureObject.AddComponent<MobView>();
                wolfView.Initialize(wolf);
                Assert.That(wolfView.Creature, Is.SameAs(creature));

                var capsuleView = plainObject.AddComponent<MobView>();
                capsuleView.Initialize(capsule);
                Assert.That(capsuleView.Creature == null, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(creatureObject);
                UnityEngine.Object.DestroyImmediate(plainObject);
            }
        }

        private static RealtimeWorldActorSpawn MobSpawn(ulong entityId)
        {
            return new RealtimeWorldActorSpawn(
                entityId,
                Guid.NewGuid(),
                "mob.feral_wolf",
                "local.feral_wolf",
                RealtimeWorldActorKind.Mob,
                "wild",
                RealtimeWorldActorDisposition.Hostile,
                2,
                RealtimeWorldActorAggression.Aggressive,
                "mob.feral_wolf",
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
                new RealtimeWorldActorMenuOption[0]);
        }

        private static RealtimeCombatEvent Released(uint impactTick)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.AttackReleased,
                5,
                7,
                impactTick,
                0,
                RealtimeCombatDamageType.Normal,
                0,
                RealtimeCombatAttackStyle.Ranged,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                string.Empty);
        }

        private static RealtimeOwnerCombatState Owner(Guid ammunition, int quantity)
        {
            return new RealtimeOwnerCombatState(
                1,
                100,
                100,
                100,
                100,
                100,
                RealtimeCombatLifeState.Alive,
                0,
                0,
                false,
                0,
                RealtimeCombatAttackStatus.Idle,
                0,
                0,
                ammunition,
                quantity,
                fallsForward: false);
        }

        private CharacterInventorySnapshot Snapshot(InventoryItem mainHand, InventoryItem offHand = null)
        {
            return Snapshot(catalog, mainHand, offHand);
        }

        private static CharacterInventorySnapshot Snapshot(ClientItemCatalog catalog, InventoryItem mainHand, InventoryItem offHand)
        {
            return new CharacterInventorySnapshot(
                Guid.NewGuid(),
                catalog.Revision,
                5,
                Container("permanent_inventory"),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, mainHand),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.OffHand, 3, offHand),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Ammunition, 4, null)
                },
                null,
                Container("bank"),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                10,
                200,
                500,
                10_000);
        }

        private static InventoryContainer Container(string type)
        {
            return new InventoryContainer(
                Guid.NewGuid(),
                type,
                1,
                4,
                new[] { new InventorySlot(0, "general", Array.Empty<string>(), null) });
        }

        private static InventoryItem Item(string definitionId, int quantity)
        {
            return new InventoryItem(
                Guid.NewGuid(),
                definitionId,
                quantity,
                1,
                Array.Empty<InventoryPolicy>());
        }
    }
}
