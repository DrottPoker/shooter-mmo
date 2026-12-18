using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    public enum UiButtonTone
    {
        Normal,
        Primary,
        Danger,
        Quiet
    }

    // Builders for the themed widgets of the UI kit. Every element draws its sprites, fonts,
    // and colors from a UiTheme, and every text is TextMesh Pro.
    public static partial class UiFactory
    {
        public static RectTransform Create(string name, Transform parent)
        {
            var value = new GameObject(name, typeof(RectTransform));
            value.transform.SetParent(parent, false);
            return (RectTransform)value.transform;
        }

        public static void Stretch(
            RectTransform rect,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax)
        {
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }

        // Fills the parent, inset by the given distance on every side.
        public static void Fill(RectTransform rect, float inset = 0f)
        {
            Stretch(rect, Vector2.zero, Vector2.one, new Vector2(inset, inset), new Vector2(-inset, -inset));
        }

        // A rect of a fixed size, placed at a position from the parent's top-left corner.
        public static void Place(RectTransform rect, Vector2 topLeft, Vector2 size)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(topLeft.x, -topLeft.y);
            rect.sizeDelta = size;
        }

        // An image of a sprite; a sprite with borders draws nine-sliced. Images take no clicks
        // unless asked, so text and decoration never block the slot below them.
        public static Image Image(
            Transform parent,
            string name,
            Sprite sprite,
            Color color,
            bool raycastTarget = false)
        {
            var image = Create(name, parent).gameObject.AddComponent<Image>();
            SetSprite(image, sprite, color);
            image.raycastTarget = raycastTarget;
            return image;
        }

        public static void SetSprite(Image image, Sprite sprite, Color color)
        {
            image.sprite = sprite;
            image.color = sprite != null ? color : new Color(color.r, color.g, color.b, 0f);
            image.type = sprite != null && sprite.border != Vector4.zero
                ? UnityEngine.UI.Image.Type.Sliced
                : UnityEngine.UI.Image.Type.Simple;
            image.preserveAspect = sprite != null && sprite.border == Vector4.zero;
        }

        // Keep the frame on the hit target. A missing theme still supplies a solid surface.
        internal static Image Surface(GameObject root, Sprite sprite, Color tint, Color fallback, bool hit = true)
        {
            var surface = root.AddComponent<Image>();
            if (sprite != null)
            {
                SetSprite(surface, sprite, tint);
            }
            else
            {
                surface.color = fallback;
            }

            surface.raycastTarget = hit;
            return surface;
        }

        internal static void WindowSurface(GameObject root, UiTheme theme, Sprite frame)
        {
            Surface(root, frame, theme.WindowTint, theme.Panels.PanelColor);
            if (theme.WindowShadow != null)
            {
                var shade = Image(root.transform, "Shadow", theme.WindowShadow, Color.white);
                Layout(shade).ignoreLayout = true;
                Stretch(shade.rectTransform, Vector2.zero, Vector2.one, new Vector2(-9f, -12f), new Vector2(9f, 6f));
            }
        }

        public static TextMeshProUGUI Text(
            Transform parent,
            string name,
            TMP_FontAsset font,
            float size,
            Color color,
            TextAlignmentOptions alignment,
            string value = "")
        {
            return AddText(Create(name, parent).gameObject, font, size, color, alignment, value);
        }

        private static TextMeshProUGUI AddText(GameObject target, TMP_FontAsset font, float size, Color color,
            TextAlignmentOptions alignment, string value)
        {
            var text = target.AddComponent<TextMeshProUGUI>();
            if (font != null)
            {
                text.font = font;
            }

            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.richText = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            text.text = value ?? string.Empty;
            return text;
        }

        public static TextMeshProUGUI BodyText(
            UiTheme theme,
            Transform parent,
            string name,
            float size,
            Color color,
            TextAlignmentOptions alignment,
            string value = "")
        {
            return Text(parent, name, theme.BodyFont, size, color, alignment, value);
        }

        // A window title or section heading: the title font in capitals with wide spacing.
        public static TextMeshProUGUI Heading(
            UiTheme theme,
            Transform parent,
            string name,
            float size,
            TextAlignmentOptions alignment,
            string value = "")
        {
            var text = Text(parent, name, theme.TitleFont, size, theme.TitleColor, alignment);
            text.characterSpacing = theme.TitleCharacterSpacing;
            SetHeading(text, value);
            return text;
        }

        // The text itself holds the capitals, so layout measures the width it draws; a capitals
        // style would be measured in the font's narrower small capitals.
        public static void SetHeading(TextMeshProUGUI text, string value)
        {
            text.text = (value ?? string.Empty).ToUpperInvariant();
        }

        public static LayoutElement Layout(
            Component target,
            float preferredWidth = -1f,
            float preferredHeight = -1f,
            float flexibleWidth = -1f)
        {
            if (!target.TryGetComponent<LayoutElement>(out var layout))
            {
                layout = target.gameObject.AddComponent<LayoutElement>();
            }

            layout.preferredWidth = preferredWidth;
            layout.preferredHeight = preferredHeight;
            layout.minHeight = preferredHeight;
            layout.flexibleWidth = flexibleWidth;
            return layout;
        }

        public static HorizontalLayoutGroup Row(Transform parent, string name, float height, float spacing)
        {
            var row = Create(name, parent);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
            Layout(row, preferredHeight: height);
            return layout;
        }

        public static VerticalLayoutGroup Column(Transform parent, string name, float spacing)
        {
            var column = Create(name, parent);
            var layout = column.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return layout;
        }

        // A flexible spacer in a row or column.
        public static RectTransform Spacer(Transform parent)
        {
            var spacer = Create("Spacer", parent);
            var layout = spacer.gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            layout.flexibleHeight = 1f;
            return spacer;
        }

        // A section heading with a line that runs to the detail on the right, such as
        // "PERMANENT INVENTORY -------- 8 / 24".
        public static TextMeshProUGUI SectionHeading(
            UiTheme theme,
            Transform parent,
            string title,
            Sprite icon,
            out TextMeshProUGUI detail)
        {
            var row = Row(parent, "Section " + title, theme.SectionSize + 12f, theme.ControlGap);
            if (icon != null)
            {
                var image = Image(row.transform, "Icon", icon, theme.TitleColor);
                Layout(image, preferredWidth: theme.SectionSize + 4f, preferredHeight: theme.SectionSize + 4f);
            }

            var heading = Heading(theme, row.transform, "Title", theme.SectionSize, TextAlignmentOptions.MidlineLeft, title);
            Layout(heading, preferredWidth: -1f);
            var line = Image(row.transform, "Line", theme.Separator, theme.SeparatorColor);
            line.type = UnityEngine.UI.Image.Type.Simple;
            line.preserveAspect = false;
            // The line takes only the room left between title and detail; its sprite's own width
            // would squeeze the title.
            var lineLayout = Layout(line, 0f, UiWindow.SeparatorHeight(theme), 1f);
            lineLayout.minWidth = 0f;
            lineLayout.preferredHeight = UiWindow.SeparatorHeight(theme);
            lineLayout.minHeight = lineLayout.preferredHeight;
            row.childForceExpandHeight = false;
            row.childAlignment = TextAnchor.MiddleLeft;
            detail = BodyText(theme, row.transform, "Detail", theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineRight);
            return heading;
        }

        internal static Button BindButton(GameObject root, Graphic graphic, Action onClick)
        {
            var button = root.AddComponent<Button>();
            button.targetGraphic = graphic;
            if (onClick != null)
            {
                button.onClick.AddListener(() => onClick());
            }

            return button;
        }

        // Text-only HUD controls retain a full-size pointer target.
        public static Button HudButton(UiTheme theme, Transform parent, string label, Action onClick)
        {
            var root = Create(label + " Button", parent);
            Surface(root.gameObject, null, Color.clear, Color.clear);
            var text = BodyText(theme, root, "Label", theme.HudNameSize, theme.TitleColor, TextAlignmentOptions.Center, label);
            text.fontStyle = FontStyles.Bold;
            text.richText = false;
            text.enableAutoSizing = true;
            text.fontSizeMax = theme.HudNameSize;
            text.fontSizeMin = theme.SmallSize;
            text.overflowMode = TextOverflowModes.Ellipsis;
            Fill(text.rectTransform);
            HudText.Floating(text);
            var button = BindButton(root.gameObject, text, onClick);
            var colors = button.colors;
            colors.highlightedColor = theme.AccentColor;
            colors.selectedColor = theme.AccentColor;
            colors.pressedColor = theme.ButtonPressedTint;
            colors.disabledColor = theme.ButtonDisabledTint;
            button.colors = colors;
            return button;
        }

        public static Button Button(
            UiTheme theme,
            Transform parent,
            string label,
            Action onClick,
            UiButtonTone tone = UiButtonTone.Normal,
            float preferredWidth = -1f)
        {
            var root = Create(label + " Button", parent);
            var image = root.gameObject.AddComponent<Image>();
            SetSprite(image, theme.ButtonFrame, ButtonTint(theme, tone));
            image.raycastTarget = true;
            var button = BindButton(root.gameObject, image, onClick);
            SetButtonColors(button, theme);

            var text = BodyText(
                theme,
                root,
                "Label",
                theme.LabelSize,
                theme.TextColor,
                TextAlignmentOptions.Center,
                label);
            text.fontStyle = FontStyles.Bold;
            Fill(text.rectTransform, theme.ButtonInset);
            var layout = Layout(root, preferredWidth, theme.ButtonHeight, preferredWidth > 0f ? 0f : 1f);
            layout.minWidth = preferredWidth > 0f ? preferredWidth : 60f;
            return button;
        }

        private static void SetButtonColors(Button button, UiTheme theme)
        {
            var colors = button.colors;
            colors.highlightedColor = theme.ButtonHoverTint;
            colors.selectedColor = theme.SelectedTabTint;
            colors.pressedColor = theme.ButtonPressedTint;
            colors.disabledColor = theme.ButtonDisabledTint;
            button.colors = colors;
        }

        public static void SetButtonLabel(Button button, string label)
        {
            var text = button != null ? button.GetComponentInChildren<TextMeshProUGUI>(true) : null;
            if (text != null)
            {
                text.text = label ?? string.Empty;
            }
        }

        // A square button that shows only an icon, such as a window's close button.
        public static Button IconButton(UiTheme theme, Transform parent, string name, Sprite icon, float size, Action onClick)
        {
            var root = Create(name, parent);
            var hit = root.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;
            var image = Image(root, "Icon", icon, theme.TitleColor);
            Fill(image.rectTransform, size * 0.18f);
            var button = BindButton(root.gameObject, image, onClick);
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = theme.IconHoverTint;
            colors.pressedColor = theme.IconPressedTint;
            button.colors = colors;

            Layout(root, size, size, 0f);
            root.sizeDelta = new Vector2(size, size);
            return button;
        }

        // A single-line field: its text and placeholder sit in a masked text area inset from
        // the edges, which also bounds the caret and the selection. An icon sits at its left.
        public static TMP_InputField Field(
            UiTheme theme,
            Transform parent,
            string name,
            string value,
            string placeholder,
            Sprite icon,
            TMP_InputField.ContentType contentType,
            TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var root = Create(name, parent);
            var frame = root.gameObject.AddComponent<Image>();
            SetSprite(frame, theme.FieldFrame, theme.WindowTint);
            frame.raycastTarget = true;
            var inset = theme.FieldPadding;
            var left = inset.x;
            if (icon != null)
            {
                var image = Image(root, "Icon", icon, theme.MutedTextColor);
                var side = theme.FieldHeight - 14f;
                Stretch(image.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(left, -side / 2f), new Vector2(left + side, side / 2f));
                left += theme.ControlGap + side;
            }

            var accent = theme.AccentColor;
            var input = SingleLineField(root, value, placeholder, contentType, alignment, new FieldStyle
            {
                Font = theme.BodyFont,
                Size = theme.BodySize,
                Text = theme.TextColor,
                Hint = theme.MutedTextColor,
                Selection = new Color(accent.r, accent.g, accent.b, 0.35f),
                Padding = inset,
                Left = left
            });
            input.restoreOriginalTextOnEscape = false;
            Layout(root, preferredHeight: theme.FieldHeight, flexibleWidth: 1f);
            return input;
        }

        private struct FieldStyle
        {
            public TMP_FontAsset Font;
            public float Size;
            public Color Text;
            public Color Hint;
            public FontStyles HintStyle;
            public Color Selection;
            public Vector2 Padding;
            public float Left;
        }

        private static TMP_InputField SingleLineField(RectTransform root, string value, string placeholder,
            TMP_InputField.ContentType contentType, TextAlignmentOptions alignment, FieldStyle style, int limit = 0)
        {
            var area = Create("Text Area", root);
            Stretch(area, Vector2.zero, Vector2.one, new Vector2(style.Left, style.Padding.y), -style.Padding);
            area.gameObject.AddComponent<RectMask2D>();
            var input = root.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            if (placeholder != null)
            {
                var hint = Text(area, "Placeholder", style.Font, style.Size, style.Hint, alignment, placeholder);
                hint.fontStyle = style.HintStyle;
                Fill(hint.rectTransform);
                hint.richText = false;
                input.placeholder = hint;
            }

            var text = Text(area, "Text", style.Font, style.Size, style.Text, alignment);
            Fill(text.rectTransform);
            text.richText = false;
            input.textComponent = text;
            input.fontAsset = style.Font;
            input.pointSize = style.Size;
            input.characterLimit = limit;
            input.contentType = contentType;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.customCaretColor = true;
            input.caretColor = style.Text;
            input.caretWidth = 2;
            input.selectionColor = style.Selection;
            input.richText = false;
            input.text = value ?? string.Empty;
            return input;
        }

        // A thin line around a graphic, one pixel down and to the right.
        public static Outline AddOutline(Graphic graphic, Color color)
        {
            var outline = graphic.gameObject.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(1f, -1f);
            return outline;
        }

        // Hidden children leave layout at once; destruction itself happens at frame end.
        public static void ClearChildren(Transform parent)
        {
            if (parent == null)
            {
                return;
            }

            for (var index = parent.childCount - 1; index >= 0; index--)
            {
                var child = parent.GetChild(index).gameObject;
                child.SetActive(false);
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(child);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(child);
                }
            }
        }

        // A rich-text color tag, such as <color=#45D9DBFF>.
        public static string ColorTag(Color color)
        {
            return "#" + ColorUtility.ToHtmlStringRGBA(color);
        }

        internal static Color ButtonTint(UiTheme theme, UiButtonTone tone)
        {
            return theme.Panels.ButtonFill(tone) * (tone switch
            {
                UiButtonTone.Primary => theme.PrimaryButtonTint,
                UiButtonTone.Danger => theme.DangerButtonTint,
                _ => theme.WindowTint
            });
        }
    }
}
