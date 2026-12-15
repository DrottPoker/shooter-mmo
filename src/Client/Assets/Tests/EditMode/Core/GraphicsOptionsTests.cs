using System.Collections.Generic;
using Mmorpg.Client.Ui;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class GraphicsOptionsTests
    {
        private static readonly Vector2Int Small = new Vector2Int(1280, 720);
        private static readonly Vector2Int Large = new Vector2Int(1920, 1080);
        private Display output;
        private GraphicsEdit edit;

        [SetUp]
        public void SetUp()
        {
            output = new Display();
            edit = new GraphicsEdit(output);
            edit.Begin();
        }

        [Test]
        public void PresetsRoundTripWithoutChangingTheDisplayOrFramePacing()
        {
            var options = edit.Draft;
            options.VSync = true;
            options.FrameLimit = 144;
            foreach (var preset in GraphicsOptions.Presets)
            {
                options.SetPreset(preset);
                Assert.That(options.Preset, Is.EqualTo(preset));
                Assert.That(options.SameDisplay(edit.Draft), Is.True);
                Assert.That(options.VSync, Is.True);
                Assert.That(options.FrameLimit, Is.EqualTo(144));
                Assert.That(GraphicsOptions.TryRead(JsonUtility.ToJson(options), out var saved), Is.True);
                Assert.That(saved, Is.EqualTo(options));
            }

            options.Shadows = ShadowDetail.Off;
            Assert.That(options.Preset, Is.EqualTo(GraphicsPreset.Custom));
        }

        [Test]
        public void InvalidPreferencesAndUnavailableDisplayModesAreIgnored()
        {
            Assert.That(GraphicsOptions.TryRead("", out _), Is.False);
            Assert.That(GraphicsOptions.TryRead("broken", out _), Is.False);
            Assert.That(GraphicsOptions.TryRead("{}", out _), Is.False);
            var options = edit.Draft;
            options.Samples = 3;
            Assert.That(GraphicsOptions.TryRead(JsonUtility.ToJson(options), out _), Is.False);
            Assert.That(ClientGraphics.SupportsDisplay(edit.Draft, new[] { Large }), Is.False);
            Assert.That(ClientGraphics.SupportsDisplay(edit.Draft, output.Resolutions()), Is.True);
            edit.Draft.Mode = (FullScreenMode)99;
            Assert.That(ClientGraphics.SupportsDisplay(edit.Draft, output.Resolutions()), Is.False);
        }

        [Test]
        public void RenderingChangesApplyOnceWithoutRevertingAnExternalWindowResize()
        {
            edit.Draft.SetPreset(GraphicsPreset.Medium);
            output.Current.Size = Large;
            edit.Apply(0f);
            edit.Apply(1f);
            Assert.That(output.Saves, Is.EqualTo(1));
            Assert.That(output.Current.Preset, Is.EqualTo(GraphicsPreset.Medium));
            Assert.That(output.Current.Size, Is.EqualTo(Large));
            Assert.That(edit.Changed || edit.Previewing, Is.False);
            Assert.That(output.Switches, Is.Zero);
        }

        [Test]
        public void OnlyKeepCommitsTheActualDisplayAndPendingRenderingTogether()
        {
            edit.SetMode(FullScreenMode.FullScreenWindow);
            edit.Draft.SetPreset(GraphicsPreset.Low);
            edit.Apply(1f);
            Assert.That(edit.Previewing, Is.True);
            Assert.That(edit.SecondsLeft(1f), Is.EqualTo(15));
            Assert.That(output.Current.Mode, Is.EqualTo(FullScreenMode.FullScreenWindow));
            Assert.That(output.Current.Preset, Is.EqualTo(GraphicsPreset.High));
            Assert.That(output.Saves, Is.Zero);

            output.Current.Size = Large;
            edit.Keep(15.9f);
            Assert.That(output.Saves, Is.EqualTo(1));
            Assert.That(output.Current.Preset, Is.EqualTo(GraphicsPreset.Low));
            Assert.That(edit.Draft.Size, Is.EqualTo(Large));
            Assert.That(edit.Changed || edit.Previewing, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelOrExpiredConfirmationRestoresEverythingWithoutSaving(bool cancel)
        {
            var original = output.Current;
            edit.Draft.Size = Large;
            edit.Draft.VSync = true;
            edit.Apply(10f);
            Assert.That(output.Current.Size, Is.EqualTo(Large));
            Assert.That(edit.SecondsLeft(24.5f), Is.EqualTo(1));
            if (cancel)
            {
                edit.Revert();
            }

            edit.Keep(25f);
            edit.Revert();
            Assert.That(output.Current, Is.EqualTo(original));
            Assert.That(edit.Draft, Is.EqualTo(original));
            Assert.That(edit.Previewing, Is.False);
            Assert.That(output.Switches, Is.EqualTo(2));
            Assert.That(output.Saves, Is.Zero);
        }

        [Test]
        public void FullscreenUsesAnAdvertisedSizeAndDefaultsDiscardPendingDisplayChanges()
        {
            output.Current.Size = new Vector2Int(1173, 840);
            edit.Begin();
            edit.SetMode(FullScreenMode.ExclusiveFullScreen);
            Assert.That(edit.Draft.Size, Is.EqualTo(Large));
            edit.Draft.FrameLimit = 30;
            edit.Reset();
            Assert.That(edit.Draft, Is.EqualTo(output.Current));
        }

        private sealed class Display : IGraphicsOutput
        {
            public GraphicsOptions Current = GraphicsOptions.Defaults(FullScreenMode.Windowed, Small);
            public int Saves;
            public int Switches;

            public bool CanSetDisplay => true;
            public GraphicsOptions Read() => Current;
            public IReadOnlyList<Vector2Int> Resolutions() => new[] { Small, Large };

            public void SetDisplay(GraphicsOptions options)
            {
                Switches++;
                Current.Mode = options.Mode;
                Current.Size = options.Size;
            }

            public void Save(GraphicsOptions options)
            {
                Saves++;
                Current = options;
            }
        }
    }
}
