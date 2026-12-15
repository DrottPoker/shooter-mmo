using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class TemporaryAdminTimeTabTests
    {
        private GameObject page;
        private WorldPlaceEnvironment environment;
        private TemporaryAdminTimeTab tab;
        private bool allowed;

        [SetUp]
        public void SetUp()
        {
            page = new GameObject("TimePage", typeof(RectTransform), typeof(VerticalLayoutGroup));
            var owner = new GameObject("World");
            owner.SetActive(false);
            owner.transform.SetParent(page.transform);
            environment = owner.AddComponent<WorldPlaceEnvironment>();
            allowed = true;
            tab = new TemporaryAdminTimeTab((RectTransform)page.transform, environment, () => allowed);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(page);
        }

        [Test]
        public void PresetsAndSliderPausePlaybackAndStepAcrossMidnight()
        {
            var slider = page.GetComponentInChildren<Slider>();
            tab.Refresh();
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.None));
            Click("Sunset");
            Assert.That(environment.CycleSeconds, Is.EqualTo(WorldTime.Sunset));
            Click("60x");
            Assert.That(environment.PreviewSpeed, Is.EqualTo(60f));
            Assert.That(slider.value, Is.EqualTo(17 * 60 + 33));
            slider.value = 6 * 60;
            Assert.That(environment.CycleSeconds, Is.EqualTo(750f).Within(0.001f));
            Assert.That(environment.PreviewSpeed, Is.Zero);
            Click("Midnight");
            Click("-1 min");
            Assert.That(slider.value, Is.EqualTo(1439));
            Click("+1 min");
            Assert.That(slider.value, Is.Zero);
            Click("10x");
            Assert.That(environment.PreviewSpeed, Is.EqualTo(10f));
            Click("Pause");
            Assert.That(environment.PreviewSpeed, Is.Zero);
            Click("Resume world time");
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.None));
        }

        [Test]
        public void LosingAccessEndsOnlyTheAdminPreviewAndBlocksFurtherInput()
        {
            Click("Noon");
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.Admin));
            allowed = false;
            tab.StopAdminPreview();
            Click("Sunrise");
            page.GetComponentInChildren<Slider>().value = 12f;
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.None));

            environment.PreviewTime(TimePreviewSource.Editor, WorldTime.Sunrise, 0f);
            tab.StopAdminPreview();
            Click("Resume world time");
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.Editor));
        }

        [Test]
        public void AReleaseClientDoesNotPreviewTime()
        {
            var build = new ClientBuildInfo(
                new ClientEnvironment("test", "http://localhost:5000"),
                new ClientBuildStamp(ClientBuildKind.Release, string.Empty, false, string.Empty, 1, string.Empty));
            environment.Initialize(null, null, null, new ClientSession(new ClientSettings(build, string.Empty, 5, 5, 5)));
            Click("Midnight");
            Assert.That(environment.PreviewSource, Is.EqualTo(TimePreviewSource.None));
        }

        private void Click(string label)
        {
            page.GetComponentsInChildren<Button>().Single(button => button.name == label + "Button").onClick.Invoke();
        }
    }
}
