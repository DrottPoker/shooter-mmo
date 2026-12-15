using System;
using Mmorpg.Client.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // F3 previews surface light on this client while the simulation keeps running.
    public sealed class TemporaryAdminTimeTab
    {
        private readonly WorldPlaceEnvironment environment;
        private readonly Func<bool> toolsAvailable;
        private readonly TextMeshProUGUI clock;
        private readonly TextMeshProUGUI mode;
        private readonly TextMeshProUGUI note;
        private readonly Slider slider;
        private readonly Button pause;
        private readonly Button normal;
        private readonly Button fast;
        private readonly Button fastest;
        private readonly Button resume;
        private int displayedMinute = -1;

        public TemporaryAdminTimeTab(RectTransform page, WorldPlaceEnvironment environment, Func<bool> toolsAvailable)
        {
            this.environment = environment;
            this.toolsAvailable = toolsAvailable;
            page.GetComponent<VerticalLayoutGroup>().spacing = 8f;

            mode = TemporaryMenuWindow.AddSection(page, "World time");
            var time = TemporaryUiKit.CreateRow(page, 36f, 6f);
            Button(time, "-1 min", () => Step(-1));
            clock = TemporaryUiKit.CreateLabel(time, "00:00", 26, FontStyles.Bold, TemporaryUiKit.TextPrimary, 36f);
            clock.alignment = TextAlignmentOptions.Center;
            clock.GetComponent<LayoutElement>().preferredWidth = 160f;
            Button(time, "+1 min", () => Step(1));
            slider = CreateSlider(page);
            slider.onValueChanged.AddListener(value => Preview(WorldTime.SecondsAtMinute((int)value), 0f));

            var presets = TemporaryMenuWindow.AddButtonRow(page);
            Button(presets, "Sunrise", () => Preview(WorldTime.Sunrise, 0f));
            Button(presets, "Noon", () => Preview(WorldTime.Period / 2f, 0f));
            Button(presets, "Sunset", () => Preview(WorldTime.Sunset, 0f));
            Button(presets, "Midnight", () => Preview(0f, 0f));

            TemporaryMenuWindow.AddSection(page, "Playback");
            var speeds = TemporaryMenuWindow.AddButtonRow(page);
            pause = Button(speeds, "Pause", () => Play(0f));
            normal = Button(speeds, "1x", () => Play(1f));
            fast = Button(speeds, "10x", () => Play(10f));
            fastest = Button(speeds, "60x", () => Play(60f));
            resume = Button(TemporaryMenuWindow.AddButtonRow(page), "Resume world time", () =>
            {
                if (environment != null && toolsAvailable())
                {
                    environment.ResumeWorldTime();
                    Refresh();
                }
            });
            note = TemporaryUiKit.CreateLabel(page, string.Empty, 14, FontStyles.Normal, TemporaryUiKit.TextSecondary, 18f);
        }

        public void StopAdminPreview()
        {
            if (environment != null && environment.PreviewSource == TimePreviewSource.Admin)
            {
                environment.ResumeWorldTime();
            }
        }

        public void Refresh()
        {
            if (environment == null || !clock.gameObject.activeInHierarchy)
            {
                return;
            }

            int minute = WorldTime.Minute(environment.CycleSeconds);
            if (minute != displayedMinute)
            {
                displayedMinute = minute;
                clock.text = $"{minute / 60:00}:{minute % 60:00}";
            }

            slider.SetValueWithoutNotify(minute);
            bool preview = environment.PreviewSource != TimePreviewSource.None;
            mode.text = preview ? "LOCAL PREVIEW" : "WORLD TIME";
            float speed = preview ? environment.PreviewSpeed : -1f;
            Highlight(pause, speed == 0f);
            Highlight(normal, speed == 1f);
            Highlight(fast, speed == 10f);
            Highlight(fastest, speed == 60f);
            resume.interactable = preview;
            note.text = environment.IsUnderground
                ? "Underground lighting stays fixed. Return to the surface to see the sky."
                : "Only you see this preview. Close the menu to look around.\nAt 60x a full day takes 75 seconds.";
        }

        private void Step(int minutes)
        {
            if (environment != null)
            {
                Preview(WorldTime.SecondsAtMinute(WorldTime.Minute(environment.CycleSeconds) + minutes), 0f);
            }
        }

        private void Play(float speed)
        {
            if (environment != null)
            {
                Preview(environment.CycleSeconds, speed);
            }
        }

        private void Preview(float seconds, float speed)
        {
            if (environment != null && toolsAvailable())
            {
                environment.PreviewTime(TimePreviewSource.Admin, seconds, speed);
                Refresh();
            }
        }

        private static Button Button(RectTransform row, string label, Action click)
        {
            return TemporaryUiKit.CreateButton(row, label, click, true, TemporaryButtonTone.Normal);
        }

        private static void Highlight(Button button, bool active)
        {
            TemporaryUiKit.SetButtonTone(button, active ? TemporaryButtonTone.Active : TemporaryButtonTone.Normal);
        }

        private static Slider CreateSlider(RectTransform page)
        {
            var root = TemporaryUiKit.CreateUiObject("TimeSlider", page);
            root.AddComponent<LayoutElement>().preferredHeight = 32f;
            // Keep the full row clickable even though only the narrow track is drawn.
            root.AddComponent<UnityEngine.UI.Image>().color = Color.clear;
            var rail = TemporaryUiKit.CreateUiObject("Rail", root.transform).GetComponent<RectTransform>();
            TemporaryUiKit.Stretch(rail, Vector2.zero, Vector2.one, new Vector2(8f, 13f), new Vector2(-8f, -13f));
            rail.gameObject.AddComponent<UnityEngine.UI.Image>().color = TemporaryUiKit.PanelBorderColor;
            var fill = TemporaryUiKit.CreateUiObject("Fill", rail).AddComponent<UnityEngine.UI.Image>();
            fill.color = TemporaryUiKit.ButtonActiveColor;
            TemporaryUiKit.Stretch(fill.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var handle = TemporaryUiKit.CreateUiObject("Handle", rail).AddComponent<UnityEngine.UI.Image>();
            handle.color = TemporaryUiKit.AccentColor;
            handle.rectTransform.sizeDelta = new Vector2(14f, 16f);

            var result = root.AddComponent<Slider>();
            result.targetGraphic = handle;
            result.handleRect = handle.rectTransform;
            result.fillRect = fill.rectTransform;
            result.wholeNumbers = true;
            result.maxValue = WorldTime.MinutesPerDay - 1;
            return result;
        }
    }
}
