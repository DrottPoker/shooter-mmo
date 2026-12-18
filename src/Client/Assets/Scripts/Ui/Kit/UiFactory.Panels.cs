using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // Panels share the frame, text, layout and input controls of windows.
    public static partial class UiFactory
    {
        public static TextMeshProUGUI PanelText(this UiPanelStyle style, GameObject target, string value,
            float fontSize, FontStyles fontStyle, TextAlignmentOptions alignment, Color color)
        {
            var text = AddText(target, style.TextFont, fontSize, color, alignment, value);
            text.fontStyle = fontStyle;
            text.textWrappingMode = TextWrappingModes.Normal;
            return text;
        }

        public static TextMeshProUGUI Label(this UiPanelStyle style, Transform parent, string value, float fontSize,
            FontStyles fontStyle, Color color, float minHeight)
        {
            var label = style.PanelText(Create("Label", parent).gameObject, value, fontSize, fontStyle, TextAlignmentOptions.Left, color);
            Layout(label).minHeight = minHeight;
            return label;
        }

        public static RectTransform PanelRow(Transform parent, float height, float spacing)
        {
            var row = Row(parent, "Row", height, spacing);
            row.GetComponent<LayoutElement>().minHeight = -1f;
            return (RectTransform)row.transform;
        }

        internal static void PanelBackground(this UiPanelStyle style, GameObject root, bool compact = false)
        {
            var theme = style.Theme;
            if (!compact && theme != null)
            {
                WindowSurface(root, theme, theme.WindowFrame);
                return;
            }

            var sprite = theme != null ? theme.TooltipFrame : null;
            var image = Surface(root, sprite, theme != null ? theme.WindowTint : Color.white, style.PanelColor);
            if (sprite == null)
            {
                AddOutline(image, style.PanelBorderColor);
            }
        }

        public static Button PanelButton(this UiPanelStyle style, Transform parent, string label, Action onClick,
            bool interactable, UiButtonTone tone, float preferredWidth = -1f)
        {
            var root = Create(label + "Button", parent);
            var theme = style.Theme;
            var fill = style.ButtonFill(tone);
            var frame = Surface(root.gameObject, theme != null ? theme.ButtonFrame : null, fill, fill);
            var button = BindButton(root.gameObject, frame, onClick);
            if (theme != null)
            {
                SetButtonColors(button, theme);
            }
            button.interactable = interactable;
            var text = Text(root, "Label", style.TextFont, style.ButtonSize,
                interactable ? style.TextPrimary : style.TextMuted, TextAlignmentOptions.Center, label);
            text.fontStyle = FontStyles.Bold;
            text.textWrappingMode = TextWrappingModes.Normal;
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, style.ButtonPadding, -style.ButtonPadding);
            Layout(root, preferredWidth > 0f ? preferredWidth : -1f, flexibleWidth: preferredWidth > 0f ? 0f : 1f);
            return button;
        }

        public static void SetButtonTone(this UiPanelStyle style, Button button, UiButtonTone tone)
        {
            if (button != null && button.targetGraphic != null)
            {
                button.targetGraphic.color = style.ButtonFill(tone);
            }
        }

        public static TMP_InputField IntegerField(this UiPanelStyle style, Transform parent, string value, float preferredWidth)
        {
            var input = style.PanelField("QuantityField", parent, value, null, TMP_InputField.ContentType.IntegerNumber,
                0, TextAlignmentOptions.Center, style.ButtonPadding);
            Layout(input, preferredWidth, flexibleWidth: 0f);
            return input;
        }

        public static TMP_InputField TextField(this UiPanelStyle style, Transform parent, string value, string placeholder,
            TMP_InputField.ContentType contentType, int characterLimit, float height)
        {
            var input = style.PanelField("TextField", parent, value, placeholder, contentType, characterLimit,
                TextAlignmentOptions.Left, style.FieldPadding);
            Layout(input, preferredHeight: height, flexibleWidth: 1f);
            return input;
        }

        private static TMP_InputField PanelField(this UiPanelStyle style, string name, Transform parent, string value,
            string placeholder, TMP_InputField.ContentType contentType, int limit, TextAlignmentOptions alignment, Vector2 padding)
        {
            var root = Create(name, parent);
            var theme = style.Theme;
            Surface(root.gameObject, theme != null ? theme.FieldFrame : null, Color.white, style.InputColor);
            return SingleLineField(root, value, placeholder, contentType, alignment, new FieldStyle
            {
                Font = style.TextFont,
                Size = style.FieldSize,
                Text = style.TextPrimary,
                Hint = style.TextMuted,
                HintStyle = FontStyles.Italic,
                Selection = style.SelectionColor,
                Padding = padding,
                Left = padding.x
            }, limit);
        }

        public static TextMeshProUGUI AddSection(this UiPanelStyle style, RectTransform page, string title)
        {
            var label = style.Label(page, title.ToUpperInvariant(), style.SectionSize, FontStyles.Bold,
                style.AccentColor, style.RowHeight + style.RowGap);
            label.alignment = TextAlignmentOptions.BottomLeft;
            return label;
        }

        public static TextMeshProUGUI AddStepper(this UiPanelStyle style, RectTransform page, string label, Action<int> step)
        {
            var row = PanelRow(page, 28f, style.RowGap);
            var name = style.PanelText(Create("Label", row).gameObject, label, style.ButtonSize,
                FontStyles.Normal, TextAlignmentOptions.Left, style.TextSecondary);
            Layout(name, style.LabelWidth, flexibleWidth: 0f);
            style.PanelButton(row, "<", () => step(-1), true, UiButtonTone.Normal, 30f);
            var value = style.PanelText(Create("Value", row).gameObject, "-", style.ButtonSize,
                FontStyles.Bold, TextAlignmentOptions.Center, style.TextPrimary);
            value.enableAutoSizing = true;
            value.fontSizeMin = 10;
            value.fontSizeMax = style.ButtonSize;
            Layout(value, flexibleWidth: 1f);
            style.PanelButton(row, ">", () => step(1), true, UiButtonTone.Normal, 30f);
            return value;
        }

        public static string RgbTag(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);
    }
}
