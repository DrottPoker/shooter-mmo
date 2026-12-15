using System.Linq;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The rules of the Mob nameplates: which Mobs show one, their size, the bar color and texts,
    // how the health slides to a new value, and the draw order of a frame.
    public sealed class NameplateTests
    {
        private const float Slide = NameplatePresentation.HealthSlideSeconds;

        // A frame of the nameplates allocates nothing once its nameplates exist, and draws them
        // farther first, of equal distances in the order they were shown, the order of the
        // combatants' entity ids, so the nearest draws on top.
        [Test]
        public void AFrameOfNameplatesDrawsTheNearestLastWithoutAllocating()
        {
            const int count = 40;
            var host = new GameObject("WorldNameplates");
            try
            {
                var nameplates = host.AddComponent<WorldNameplates>();
                nameplates.BuildCanvas();

                // Five distances with ties; each nameplate's place on the layer names it.
                void Frame()
                {
                    nameplates.BeginFrame();
                    for (var index = 0; index < count; index++)
                    {
                        nameplates.Show(
                            (ulong)(index + 1),
                            "Feral Wolf",
                            3,
                            RealtimeWorldActorAggression.Aggressive,
                            new Vector2(index, 0f),
                            100f * (1 + ((index * 7) % 5)),
                            false,
                            40,
                            50,
                            10f);
                    }

                    nameplates.EndFrame();
                }

                Assert.That(ManagedAllocations.Of(Frame), Is.Zero);
                Assert.That(nameplates.VisibleCount, Is.EqualTo(count));

                var layer = host.GetComponentInChildren<Canvas>().transform.GetChild(0);
                var drawn = Enumerable.Range(0, layer.childCount)
                    .Select(child => Mathf.RoundToInt(((RectTransform)layer.GetChild(child)).anchoredPosition.x))
                    .ToList();
                Assert.That(drawn, Is.EqualTo(Enumerable.Range(0, count).OrderByDescending(index => (index * 7) % 5).ToList()));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void AggressiveMobsAreRedAndDefensiveMobsYellow()
        {
            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.Aggressive),
                Is.EqualTo(NameplatePresentation.AggressiveColor));
            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.Defensive),
                Is.EqualTo(NameplatePresentation.DefensiveColor));

            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.Passive),
                Is.EqualTo(NameplatePresentation.PassiveColor));

            // A Mob without a known aggression shows as dangerous.
            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.None),
                Is.EqualTo(NameplatePresentation.AggressiveColor));

            var red = NameplatePresentation.AggressiveColor;
            var yellow = NameplatePresentation.DefensiveColor;
            Assert.That(red.r, Is.GreaterThan(red.g * 3f));
            Assert.That(yellow.r, Is.GreaterThan(0.8f));
            Assert.That(yellow.g, Is.GreaterThan(0.7f));
            Assert.That(yellow.b, Is.LessThan(0.3f));
        }

        // A Mob that another player tagged is grey whatever its aggression; the local player's
        // own tag and an untagged Mob keep their color.
        [Test]
        public void AMobTaggedByAnotherPlayerIsGrey()
        {
            const ulong localEntityId = 7;
            Assert.That(NameplatePresentation.IsTaggedByOther(0, localEntityId), Is.False);
            Assert.That(NameplatePresentation.IsTaggedByOther(localEntityId, localEntityId), Is.False);
            Assert.That(NameplatePresentation.IsTaggedByOther(8, localEntityId), Is.True);
            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.Aggressive, taggedByOther: true),
                Is.EqualTo(NameplatePresentation.TaggedColor));
            Assert.That(
                NameplatePresentation.MobHealthColor(RealtimeWorldActorAggression.Defensive, taggedByOther: true),
                Is.EqualTo(NameplatePresentation.TaggedColor));

            var grey = NameplatePresentation.TaggedColor;
            Assert.That(Mathf.Abs(grey.r - grey.g), Is.LessThan(0.05f));
            Assert.That(Mathf.Abs(grey.g - grey.b), Is.LessThan(0.05f));
        }

        // A Mob at or below the highest level that gives the character no experience shows its
        // level muted; before any progression none does, and at the highest level every Mob does.
        [Test]
        public void TheLevelOfAMobThatGivesNoExperienceIsMuted()
        {
            var progression = Progression(highestMobLevelWithoutExperience: 5);
            Assert.That(NameplatePresentation.GivesNoExperience(5, progression), Is.True);
            Assert.That(NameplatePresentation.GivesNoExperience(3, progression), Is.True);
            Assert.That(NameplatePresentation.GivesNoExperience(6, progression), Is.False);
            Assert.That(NameplatePresentation.GivesNoExperience(6, null), Is.False, "Before any progression nothing is grey.");
            Assert.That(NameplatePresentation.GivesNoExperience(1, Progression(0)), Is.False, "Every Mob gives some.");
            Assert.That(NameplatePresentation.GivesNoExperience(10000, Progression(int.MaxValue)), Is.True, "None does at the highest level.");

            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var host = new GameObject("WorldNameplates");
            try
            {
                var state = new Mmorpg.Client.Networking.ProgressionClientState();
                var nameplates = host.AddComponent<WorldNameplates>();
                nameplates.Initialize(null, null, null, null, null, state, theme);
                nameplates.BuildCanvas();

                void Frame()
                {
                    nameplates.BeginFrame();
                    nameplates.Show(1, "Feral Wolf", 4, RealtimeWorldActorAggression.Aggressive, Vector2.zero, 100f, false, 40, 50, 10f);
                    nameplates.EndFrame();
                }

                Frame();
                Assert.That(nameplates.TryGetNameplate(1, out var before), Is.True);
                Assert.That(before.LevelColor, Is.Not.EqualTo(theme.MutedTextColor));

                state.Apply(Progression(highestMobLevelWithoutExperience: 4));
                Frame();
                Assert.That(nameplates.TryGetNameplate(1, out var after), Is.True);
                Assert.That(after.LevelColor, Is.EqualTo(theme.MutedTextColor), "It follows a progression change at once.");

                state.Apply(Progression(highestMobLevelWithoutExperience: 3));
                Frame();
                Assert.That(nameplates.TryGetNameplate(1, out var again), Is.True);
                Assert.That(again.LevelColor, Is.EqualTo(before.LevelColor));
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(theme);
            }
        }

        private static RealtimeOwnerProgressionChanged Progression(int highestMobLevelWithoutExperience)
        {
            return new RealtimeOwnerProgressionChanged(
                12,
                340,
                910,
                highestMobLevelWithoutExperience,
                0,
                0,
                RealtimeProgressionChangeReason.Snapshot);
        }

        [Test]
        public void TextsShowCurrentAndMaximumHealthAndTheLevel()
        {
            Assert.That(NameplatePresentation.HealthText(56, 100), Is.EqualTo("56/100"));
            Assert.That(NameplatePresentation.HealthText(0, 50), Is.EqualTo("0/50"));
            Assert.That(NameplatePresentation.HealthText(1240, 10000), Is.EqualTo("1240/10000"));
            Assert.That(NameplatePresentation.LevelText(2), Is.EqualTo("2"));
            Assert.That(NameplatePresentation.LevelText(10000), Is.EqualTo("10000"));
            Assert.That(NameplatePresentation.LevelText(0), Is.Empty);
        }

        [Test]
        public void EveryLivingMobWithinFortyMetresShowsANameplate()
        {
            Assert.That(NameplatePresentation.MobRangeMetres, Is.EqualTo(40f));
            Assert.That(NameplatePresentation.ShowsMobNameplate(0f, RealtimeCombatLifeState.Alive), Is.True);
            Assert.That(NameplatePresentation.ShowsMobNameplate(40f * 40f, RealtimeCombatLifeState.Alive), Is.True);
            Assert.That(NameplatePresentation.ShowsMobNameplate(40.1f * 40.1f, RealtimeCombatLifeState.Alive), Is.False);
            Assert.That(NameplatePresentation.ShowsMobNameplate(100f, RealtimeCombatLifeState.Evading), Is.True);
            Assert.That(NameplatePresentation.ShowsMobNameplate(100f, RealtimeCombatLifeState.Dead), Is.False);
        }

        [Test]
        public void ANameplateGrowsFromSmallAtTheRangeToFullSizeUpClose()
        {
            Assert.That(NameplatePresentation.FullSizeDistanceMetres, Is.EqualTo(10f));
            Assert.That(NameplatePresentation.MobNameplateScale(40f), Is.EqualTo(NameplatePresentation.FarScale));
            Assert.That(NameplatePresentation.MobNameplateScale(60f), Is.EqualTo(NameplatePresentation.FarScale));
            Assert.That(NameplatePresentation.MobNameplateScale(10f), Is.EqualTo(1f));
            Assert.That(NameplatePresentation.MobNameplateScale(2f), Is.EqualTo(1f));
            Assert.That(NameplatePresentation.FarScale, Is.GreaterThan(0.4f).And.LessThan(0.8f));

            var previous = 1f;
            for (var distance = 10f; distance <= 40f; distance += 2.5f)
            {
                var scale = NameplatePresentation.MobNameplateScale(distance);
                Assert.That(scale, Is.LessThanOrEqualTo(previous));
                previous = scale;
            }

            Assert.That(
                NameplatePresentation.MobNameplateScale(25f),
                Is.EqualTo((1f + NameplatePresentation.FarScale) * 0.5f).Within(0.0001f));
        }

        [Test]
        public void TheFirstValueShowsAtOnce()
        {
            var slide = new NameplateHealthSlide(Slide);
            slide.Set(50, 50, 10f);

            Assert.That(slide.IsSliding(10f), Is.False);
            Assert.That(slide.DisplayedHealth(10f), Is.EqualTo(50));
            Assert.That(slide.Fraction(10f), Is.EqualTo(1f));
            Assert.That(slide.Maximum, Is.EqualTo(50));
        }

        [Test]
        public void DamageSlidesTheBarAndNumbersDownInPointThreeSeconds()
        {
            Assert.That(Slide, Is.EqualTo(0.3f));
            var slide = new NameplateHealthSlide(Slide);
            slide.Set(100, 100, 10f);
            slide.Set(56, 100, 11f);

            Assert.That(slide.Target, Is.EqualTo(56));
            Assert.That(slide.DisplayedHealth(11f), Is.EqualTo(100));
            Assert.That(slide.IsSliding(11.1f), Is.True);

            // It eases out: most of the way is covered in the first half.
            var halfway = slide.Displayed(11f + (Slide * 0.5f));
            Assert.That(halfway, Is.LessThan(78f).And.GreaterThan(56f));

            var previous = 100;
            for (var step = 1; step <= 30; step++)
            {
                var shown = slide.DisplayedHealth(11f + (Slide * step / 30f));
                Assert.That(shown, Is.LessThanOrEqualTo(previous));
                Assert.That(shown, Is.GreaterThanOrEqualTo(56));
                previous = shown;
            }

            Assert.That(slide.IsSliding(11f + Slide + 0.001f), Is.False);
            Assert.That(slide.DisplayedHealth(11f + Slide), Is.EqualTo(56));
            Assert.That(slide.Fraction(11f + Slide), Is.EqualTo(0.56f).Within(0.0001f));
            Assert.That(slide.DisplayedHealth(20f), Is.EqualTo(56));
        }

        [Test]
        public void AHitDuringASlideSlidesOnFromWhereTheBarIs()
        {
            var slide = new NameplateHealthSlide(Slide);
            slide.Set(100, 100, 0f);
            slide.Set(60, 100, 1f);
            var reached = slide.Displayed(1.1f);
            slide.Set(20, 100, 1.1f);

            Assert.That(slide.Displayed(1.1f), Is.EqualTo(reached).Within(0.0001f));
            Assert.That(slide.IsSliding(1.1f + Slide - 0.01f), Is.True);
            Assert.That(slide.DisplayedHealth(1.1f + Slide), Is.EqualTo(20));
        }

        [Test]
        public void HealingSlidesUpAndAnUnchangedValueKeepsTheSlide()
        {
            var slide = new NameplateHealthSlide(Slide);
            slide.Set(10, 50, 0f);
            slide.Set(50, 50, 1f);

            Assert.That(slide.Displayed(1f + (Slide * 0.5f)), Is.GreaterThan(10f).And.LessThan(50f));
            slide.Set(50, 50, 1.2f);
            Assert.That(slide.IsSliding(1.2f), Is.True);
            Assert.That(slide.DisplayedHealth(1f + Slide), Is.EqualTo(50));
        }

        [Test]
        public void ANewMaximumAndAResetShowTheValueAtOnce()
        {
            var slide = new NameplateHealthSlide(Slide);
            slide.Set(50, 50, 0f);
            slide.Set(30, 50, 1f);
            slide.Set(240, 240, 1.05f);

            Assert.That(slide.IsSliding(1.05f), Is.False);
            Assert.That(slide.DisplayedHealth(1.05f), Is.EqualTo(240));

            slide.Set(100, 240, 2f);
            slide.Reset();
            slide.Set(100, 240, 2.05f);
            Assert.That(slide.IsSliding(2.05f), Is.False);
            Assert.That(slide.DisplayedHealth(2.05f), Is.EqualTo(100));
        }

        [Test]
        public void AZeroSlideShowsEveryValueAtOnce()
        {
            var slide = new NameplateHealthSlide(0f);
            slide.Set(50, 50, 0f);
            slide.Set(10, 50, 1f);

            Assert.That(slide.IsSliding(1f), Is.False);
            Assert.That(slide.DisplayedHealth(1f), Is.EqualTo(10));
            Assert.That(new NameplateHealthSlide(Slide).Fraction(0f), Is.Zero);
        }
    }
}
