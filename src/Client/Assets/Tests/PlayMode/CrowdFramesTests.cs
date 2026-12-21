#if UNITY_EDITOR
using System.Linq;
using Mmorpg.Client.App;
using NUnit.Framework;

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
    }
}
#endif
