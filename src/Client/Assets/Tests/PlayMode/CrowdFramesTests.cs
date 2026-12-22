#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Mmorpg.Client.App;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Mmorpg.Client.Tests.PlayMode
{
    [Category("BenchmarkInputs")]
    public sealed class CrowdFramesTests
    {
        [Test]
        public void LowsUseTheMeanDurationOfTheSlowestFramesRoundedUp()
        {
            var samples = Enumerable.Repeat(10f, 999).Append(100f).ToArray();
            Assert.That(CrowdFrames.LowFps(samples, 10), Is.EqualTo(1000f / 19f).Within(0.001f));
            Assert.That(CrowdFrames.LowFps(samples, 1), Is.EqualTo(10f));
            Assert.That(CrowdFrames.LowFps(new[] { 10f, 50f }, 1), Is.EqualTo(20f));
            Assert.That(CrowdFrames.LowFps(System.Array.Empty<float>(), 10), Is.Zero);
        }

        [UnityTest]
        public IEnumerator AWholeRouteCountsOnlyTheFramesOfItsParts()
        {
            var whole = new CrowdFrames();
            var first = new CrowdFrames(whole);
            for (var frame = 0; frame < 3; frame++)
            {
                yield return null;
                first.Sample();
            }
            // A loading screen between two parts.
            yield return null;
            var second = new CrowdFrames(whole);
            for (var frame = 0; frame < 2; frame++)
            {
                yield return null;
                second.Sample();
            }
            var route = whole.End("route");
            var slowest = System.Math.Max(first.End("first").framesMs.maximum, second.End("second").framesMs.maximum);
            Assert.That(route.framesMs.count, Is.EqualTo(5));
            Assert.That(route.framesMs.maximum, Is.EqualTo(slowest));
        }
    }
}
#endif
