using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    internal sealed class GraphicsPage
    {
        private static readonly FullScreenMode[] Modes =
        {
            FullScreenMode.Windowed, FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen
        };

        private readonly UiTheme theme;
        private readonly TextCatalog texts;
        private readonly GraphicsEdit edit;
        private readonly UiWindow settings;
        private readonly UiWindow confirmation;
        private readonly RectTransform root;
        private readonly UnityEngine.UI.Button defaults;
        private readonly UnityEngine.UI.Button apply;
        private readonly TextMeshProUGUI countdown;
        private readonly List<Action> refresh = new List<Action>();
        private int lastSecond;

        public GraphicsPage(UiTheme theme, TextCatalog texts, UiWindow settings, Transform parent, IGraphicsOutput output)
        {
            this.theme = theme;
            this.texts = texts;
            this.settings = settings;
            edit = new GraphicsEdit(output);
            root = UiFactory.Column(parent, "Graphics", theme.SlotSpacing).GetComponent<RectTransform>();
            BuildDisplay();
            BuildQuality();
            defaults = FooterButton(settings, texts.Get("ui/graphics/defaults"), Reset, width: 150f);
            UiFactory.Spacer(settings.Footer);
            apply = FooterButton(settings, texts.Get("ui/graphics/apply"), Apply, UiButtonTone.Primary, 150f);
            defaults.name = "Defaults";
            apply.name = "Apply";

            confirmation = UiWindow.Create(theme, settings.transform.parent, "ConfirmDisplay", null,
                texts.Get("ui/graphics/confirm"), 460f);
            confirmation.Place(new Vector2(0.5f, 0.5f), Vector2.zero);
            confirmation.CloseRequested += Revert;
            countdown = UiFactory.BodyText(theme, confirmation.Body, "Countdown", theme.TitleSize,
                theme.GoldTextColor, TextAlignmentOptions.Center);
            UiFactory.Layout(countdown, preferredHeight: theme.HeaderHeight);
            FooterButton(confirmation, texts.Get("ui/graphics/revert"), Revert);
            FooterButton(confirmation, texts.Get("ui/graphics/keep"), Keep, UiButtonTone.Primary);
            confirmation.SetOpen(false);
            SetVisible(false);
        }

        public bool Previewing => edit.Previewing;

        private UnityEngine.UI.Button FooterButton(UiWindow window, string label, Action click,
            UiButtonTone tone = UiButtonTone.Normal, float width = -1f)
        {
            var button = UiFactory.Button(theme, window.Footer, label, click, tone, width);
            button.GetComponentInChildren<TextMeshProUGUI>().fontSize = theme.BodySize + 2f;
            return button;
        }

        public void Begin()
        {
            edit.Begin();
            Refresh();
        }

        public void SetVisible(bool visible)
        {
            root.gameObject.SetActive(visible);
            defaults.gameObject.SetActive(visible);
            apply.gameObject.SetActive(visible);
        }

        private void BuildDisplay()
        {
            Section(texts.Get("ui/graphics/display"));
            Choice("Mode", texts.Get("ui/graphics/mode"), () => edit.Draft.Mode switch
            {
                FullScreenMode.Windowed => texts.Get("ui/graphics/windowed"),
                FullScreenMode.ExclusiveFullScreen => texts.Get("ui/graphics/exclusive"),
                _ => texts.Get("ui/graphics/borderless")
            }, step => edit.SetMode(Next(Modes, edit.Draft.Mode, step)), () => edit.CanSetDisplay);
            Choice("Resolution", texts.Get("ui/graphics/resolution"),
                () => edit.Draft.Size.x + " x " + edit.Draft.Size.y,
                step => edit.Draft.Size = Next(edit.Sizes, edit.Draft.Size, step), () => edit.CanSetDisplay);
            if (Application.isEditor)
            {
                UiFactory.BodyText(theme, root, "GameView", theme.LabelSize, theme.MutedTextColor,
                    TextAlignmentOptions.Right, texts.Get("ui/graphics/editor"));
            }

            Choice("VSync", texts.Get("ui/graphics/sync"),
                () => edit.Draft.VSync ? texts.Get("ui/graphics/on") : texts.Get("ui/graphics/off"),
                _ => edit.Draft.VSync = !edit.Draft.VSync);
            Choice("FrameLimit", texts.Get("ui/graphics/frame-limit"),
                () => edit.Draft.VSync ? texts.Get("ui/graphics/synced")
                    : edit.Draft.FrameLimit == 0 ? texts.Get("ui/graphics/unlimited")
                    : edit.Draft.FrameLimit.ToString(CultureInfo.InvariantCulture),
                step => edit.Draft.FrameLimit = Next(GraphicsOptions.FrameLimits, edit.Draft.FrameLimit, step),
                () => !edit.Draft.VSync);
        }

        private void BuildQuality()
        {
            Section(texts.Get("ui/graphics/quality"));
            var low = texts.Get("ui/graphics/low");
            var medium = texts.Get("ui/graphics/medium");
            var high = texts.Get("ui/graphics/high");
            var textures = new[] { high, medium, low };
            var shadows = new[] { texts.Get("ui/graphics/off"), low, medium, high };
            var presets = new[] { low, medium, high, texts.Get("ui/graphics/custom") };

            Choice("Preset", texts.Get("ui/graphics/preset"), () => presets[(int)edit.Draft.Preset],
                step => edit.Draft.SetPreset(Next(GraphicsOptions.Presets, edit.Draft.Preset, step)));
            Choice("Scale", texts.Get("ui/graphics/scale"), () => edit.Draft.RenderScale + "%",
                step => edit.Draft.RenderScale = Next(GraphicsOptions.RenderScales, edit.Draft.RenderScale, step));
            Choice("Textures", texts.Get("ui/graphics/textures"), () => textures[edit.Draft.TextureLimit],
                step => edit.Draft.TextureLimit = (edit.Draft.TextureLimit - step + textures.Length) % textures.Length);
            Choice("Shadows", texts.Get("ui/graphics/shadows"), () => shadows[(int)edit.Draft.Shadows],
                step => edit.Draft.Shadows = (ShadowDetail)(((int)edit.Draft.Shadows + step + shadows.Length) % shadows.Length));
            Choice("Samples", texts.Get("ui/graphics/anti-aliasing"),
                () => edit.Draft.Samples == 1 ? texts.Get("ui/graphics/off") : edit.Draft.Samples + "x",
                step => edit.Draft.Samples = Next(GraphicsOptions.SampleCounts, edit.Draft.Samples, step));
        }

        private void Section(string title)
        {
            UiFactory.SectionHeading(theme, root, title, null, out _);
        }

        private void Choice(string name, string label, Func<string> value, Action<int> change, Func<bool> enabled = null)
        {
            var row = UiFactory.Row(root, name, theme.ButtonHeight + 4f, theme.SlotSpacing);
            var caption = UiFactory.BodyText(theme, row.transform, "Label", theme.BodySize + 2f, theme.TextColor,
                TextAlignmentOptions.MidlineLeft, label);
            UiFactory.Layout(caption, preferredWidth: 0f, flexibleWidth: 1f);
            var previous = Arrow("Previous", "<", -1);
            var text = UiFactory.BodyText(theme, row.transform, "Value", theme.BodySize + 2f, theme.TitleColor,
                TextAlignmentOptions.Center);
            UiFactory.Layout(text, preferredWidth: 206f, flexibleWidth: 0f);
            var next = Arrow("Next", ">", 1);
            refresh.Add(() =>
            {
                var active = enabled == null || enabled();
                previous.interactable = next.interactable = active;
                caption.color = active ? theme.TextColor : theme.MutedTextColor;
                text.color = active ? theme.TitleColor : theme.MutedTextColor;
                text.text = value();
            });

            UnityEngine.UI.Button Arrow(string buttonName, string symbol, int direction)
            {
                var button = UiFactory.Button(theme, row.transform, symbol, () =>
                {
                    change(direction);
                    Refresh();
                }, preferredWidth: 48f);
                button.name = buttonName;
                button.GetComponentInChildren<TextMeshProUGUI>().fontSize = theme.TitleSize;
                return button;
            }
        }

        private static T Next<T>(IReadOnlyList<T> values, T current, int step)
        {
            for (var index = 0; index < values.Count; index++)
            {
                if (EqualityComparer<T>.Default.Equals(values[index], current))
                {
                    return values[(index + step + values.Count) % values.Count];
                }
            }

            return step > 0 ? values[0] : values[values.Count - 1];
        }

        private void Refresh()
        {
            foreach (var update in refresh)
            {
                update();
            }

            apply.interactable = edit.Changed;
        }

        private void Reset()
        {
            edit.Reset();
            Refresh();
        }

        private void Apply()
        {
            edit.Apply(Time.realtimeSinceStartup);
            if (!Previewing)
            {
                Refresh();
                return;
            }

            settings.SetOpen(false);
            confirmation.SetOpen(true);
            lastSecond = -1;
            Tick();
            confirmation.FitBody();
        }

        public void Tick()
        {
            var seconds = edit.SecondsLeft(Time.realtimeSinceStartup);
            if (seconds == 0)
            {
                Revert();
            }
            else if (seconds != lastSecond)
            {
                lastSecond = seconds;
                countdown.text = texts.Format("ui/graphics/countdown",
                    MessageArgument.Text("seconds", seconds.ToString(CultureInfo.InvariantCulture)));
            }
        }

        private void Keep()
        {
            edit.Keep(Time.realtimeSinceStartup);
            ReturnToSettings();
        }

        public void Revert()
        {
            edit.Revert();
            ReturnToSettings();
        }

        public void CancelPreview()
        {
            edit.Revert();
        }

        private void ReturnToSettings()
        {
            confirmation.SetOpen(false);
            settings.SetOpen(true);
            Refresh();
            settings.FitBody();
        }
    }
}
