using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldTimeTests
    {
        [TestCase(0, 0f)]
        [TestCase(450, 4.5f)]
        [TestCase(750, 6f)]
        [TestCase(1050, 7.5f)]
        [TestCase(2250, 12f)]
        [TestCase(3450, 16.5f)]
        [TestCase(3750, 18f)]
        [TestCase(4050, 19.5f)]
        [TestCase(4500, 24f)]
        public void TheSeventyFiveMinuteCycleHoldsDawnAndDusk(int seconds, float hour)
        {
            Assert.That(WorldTime.Hour(seconds), Is.EqualTo(hour).Within(0.0001f));
        }

        [Test]
        public void TheSliderCanSelectEveryClockMinuteAcrossAllFourPhases()
        {
            for (int minute = 0; minute < WorldTime.MinutesPerDay; minute++)
            {
                Assert.That(WorldTime.Minute(WorldTime.SecondsAtMinute(minute)), Is.EqualTo(minute));
            }

            Assert.That(WorldTime.SecondsAtMinute(1440), Is.Zero);
            Assert.That(WorldTime.Minute(WorldTime.SecondsAtMinute(-1)), Is.EqualTo(1439));
        }

        [Test]
        public void ANewClockSampleRejoinsTheSameCycleAcrossMidnight()
        {
            const long epoch = 1_800_000_000_000L;
            var continued = WorldTime.CycleSeconds(epoch + 4_499_950L, 0.123);
            var rejoined = WorldTime.CycleSeconds(epoch + 4_500_073L, 0);
            Assert.That(continued, Is.EqualTo(0.073).Within(1e-8));
            Assert.That(rejoined, Is.EqualTo(continued).Within(1e-8));
        }

        [Test]
        public void CloudsDriftHalfADegreePerMinuteThroughMidnightAndReconnections()
        {
            const long epoch = 1_800_000_000_000L;
            var start = WorldTime.CloudTurns(epoch, 0);
            var minute = WorldTime.CloudTurns(epoch, 60);
            Assert.That((minute - start) * 360f, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(WorldTime.CloudTurns(epoch + 60_000L, 0), Is.EqualTo(minute));
            const long midnight = 12L * 60 * 60 * 1000;
            var before = WorldTime.CloudTurns(midnight - 500L, 0);
            var after = WorldTime.CloudTurns(midnight - 500L, 1);
            Assert.That(Mathf.DeltaAngle(before * 360f, after * 360f), Is.EqualTo(0.5f / 60f).Within(0.0001f));
            Assert.That(WorldTime.CloudTurns(midnight, 0), Is.Zero);
        }

        [Test]
        public void TheDiscsFollowOppositeArcsAndTheMoonStaysInTheLowOrbitView()
        {
            for (int i = 0; i <= 1440; i++)
            {
                var sun = WorldTime.SunDirection(i / 60f);
                var moon = WorldTime.MoonDirection(sun);
                Assert.That(sun.magnitude, Is.EqualTo(1f).Within(0.0001f));
                Assert.That(moon.magnitude, Is.EqualTo(1f).Within(0.0001f));
                Assert.That(sun.y * moon.y, Is.LessThanOrEqualTo(0));
                Assert.That(moon.y, Is.LessThan(Mathf.Sin(15f * Mathf.Deg2Rad)));
            }
        }

        [Test]
        public void TheBundledPaletteWrapsAndKeepsShadowsReadable()
        {
            var profile = AssetDatabase.LoadAssetAtPath<ClientConfig>("Assets/Content/Config/ClientConfig.asset").TimeOfDay;
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.skyShader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(profile.skyShader), Is.False);
            float previous = -1f;
            foreach (var key in profile.keys)
            {
                Assert.That(key.hour, Is.GreaterThan(previous).And.LessThan(24f));
                Assert.That(key.ambient.grayscale, Is.GreaterThan(0.32f));
                Assert.That(key.fogEnd, Is.GreaterThan(80f));
                previous = key.hour;
            }

            var night = profile.Evaluate(0f);
            var noon = profile.Evaluate(12f);
            Assert.That(profile.Evaluate(24f).ambient, Is.EqualTo(night.ambient));
            Assert.That(night.intensity, Is.InRange(0.2f, noon.intensity * 0.5f));
            Assert.That(night.direct.b, Is.GreaterThan(night.direct.r));
            Assert.That(profile.Evaluate(17.3f).direct.r, Is.GreaterThan(profile.Evaluate(17.3f).direct.b));
        }
    }
}
