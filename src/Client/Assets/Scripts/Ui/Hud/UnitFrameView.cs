using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A frame of the HUD for one unit on a dark plate: the name and the level in its top row, the
    // health bar with its numbers, and below it either the mana bar, a status line, and the arrow
    // count of the character, or the detail line of a target. A target's plate has an edge in its
    // relation's color. Every setter writes its text only when its values change, so a frame that
    // shows the same values allocates nothing. Nothing on it takes a raycast.
    internal sealed class UnitFrameView
    {
        public const float PlayerWidth = 300f;
        public const float PlayerHeight = 128f;
        public const float TargetWidth = 340f;
        public const float TargetHeight = 92f;

        private const float Padding = 12f;
        private const float RowHeight = 24f;
        private const float HealthHeight = 18f;
        private const float ManaHeight = 14f;
        private const float LineHeight = 20f;
        private const float EdgeWidth = 2f;
        private const float LevelWidth = 90f;

        private TextMeshProUGUI nameText;
        private TextMeshProUGUI levelText;
        private TextMeshProUGUI healthText;
        private TextMeshProUGUI manaText;
        private TextMeshProUGUI statusText;
        private TextMeshProUGUI statusRightText;
        private TextMeshProUGUI arrowText;
        private HudMeter health;
        private HudMeter mana;
        private Outline edge;
        private int shownHealth = int.MinValue;
        private int shownMaximumHealth = int.MinValue;
        private int shownMana = int.MinValue;
        private int shownMaximumMana = int.MinValue;
        private Color shownEdge;

        public RectTransform Root { get; private set; }

        public bool IsVisible
        {
            get { return Root.gameObject.activeSelf; }
        }

        public string Name
        {
            get { return nameText.text; }
        }

        public string Level
        {
            get { return levelText.text; }
        }

        public string HealthText
        {
            get { return healthText.text; }
        }

        public string ManaText
        {
            get { return manaText != null ? manaText.text : string.Empty; }
        }

        public string Status
        {
            get { return statusText.text; }
        }

        public string StatusRight
        {
            get { return statusRightText != null ? statusRightText.text : string.Empty; }
        }

        public string Arrows
        {
            get { return arrowText != null ? arrowText.text : string.Empty; }
        }

        public Color EdgeColor
        {
            get { return edge != null && edge.enabled ? edge.effectColor : Color.clear; }
        }

        // The character's frame in the top left corner, a screen margin from both edges.
        public static UnitFrameView CreatePlayer(UiTheme theme, Transform parent, string name)
        {
            var view = new UnitFrameView();
            view.Root = CreatePlate(theme, parent, name, new Vector2(0f, 1f), new Vector2(theme.ScreenMargin, -theme.ScreenMargin), new Vector2(PlayerWidth, PlayerHeight));
            view.BuildHeader(theme, PlayerWidth);
            view.health = CreateMeter(view.Root, "Health", Padding + RowHeight + 4f, PlayerWidth, HealthHeight);
            view.healthText = CreateMeterText(theme, view.health, theme.SmallSize);
            var manaTop = Padding + RowHeight + 4f + HealthHeight + 4f;
            view.mana = CreateMeter(view.Root, "Mana", manaTop, PlayerWidth, ManaHeight);
            view.manaText = CreateMeterText(theme, view.mana, theme.SmallSize - 1f);
            var statusTop = manaTop + ManaHeight + 4f;
            view.statusText = CreateLine(theme, view.Root, "Status", statusTop, PlayerWidth, theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineLeft);
            view.statusRightText = CreateLine(theme, view.Root, "StatusRight", statusTop, PlayerWidth, theme.LabelSize, theme.WarningColor, TextAlignmentOptions.MidlineRight);
            view.arrowText = CreateLine(theme, view.Root, "Arrows", statusTop + LineHeight, PlayerWidth, theme.SmallSize, theme.MutedTextColor, TextAlignmentOptions.MidlineLeft);
            return view;
        }

        // The selected target's frame at the top centre, a screen margin from the top edge.
        public static UnitFrameView CreateTarget(UiTheme theme, Transform parent, string name)
        {
            var view = new UnitFrameView();
            view.Root = CreatePlate(theme, parent, name, new Vector2(0.5f, 1f), new Vector2(0f, -theme.ScreenMargin), new Vector2(TargetWidth, TargetHeight));
            view.edge = view.Root.gameObject.AddComponent<Outline>();
            view.edge.effectDistance = new Vector2(EdgeWidth, -EdgeWidth);
            view.edge.useGraphicAlpha = false;
            view.edge.enabled = false;
            view.BuildHeader(theme, TargetWidth);
            view.health = CreateMeter(view.Root, "Health", Padding + RowHeight + 4f, TargetWidth, HealthHeight);
            view.healthText = CreateMeterText(theme, view.health, theme.SmallSize);
            view.statusText = CreateLine(theme, view.Root, "Detail", Padding + RowHeight + 4f + HealthHeight + 4f, TargetWidth, theme.LabelSize, theme.MutedTextColor, TextAlignmentOptions.MidlineLeft);
            view.Root.gameObject.SetActive(false);
            return view;
        }

        public void SetVisible(bool visible)
        {
            if (Root.gameObject.activeSelf != visible)
            {
                Root.gameObject.SetActive(visible);
            }
        }

        public void SetName(string value)
        {
            SetText(nameText, value);
        }

        public void SetLevel(string value)
        {
            SetText(levelText, value);
        }

        public void SetHealth(int value, int maximum)
        {
            if (value == shownHealth && maximum == shownMaximumHealth)
            {
                return;
            }

            shownHealth = value;
            shownMaximumHealth = maximum;
            var fraction = CombatHudPresentation.HealthFraction(value, maximum);
            health.Set(fraction, CombatHudPresentation.HealthColor(fraction));
            healthText.text = CombatHudPresentation.HealthText(value, maximum);
        }

        // A character without mana shows an empty bar with the no-mana text.
        public void SetMana(int value, int maximum, TextCatalog texts)
        {
            if (mana == null || (value == shownMana && maximum == shownMaximumMana))
            {
                return;
            }

            shownMana = value;
            shownMaximumMana = maximum;
            mana.Set(CombatHudPresentation.HealthFraction(value, maximum), CombatHudPresentation.ManaColor);
            manaText.text = CombatHudPresentation.ManaText(value, maximum, texts);
        }

        public void SetStatus(string left, string right)
        {
            SetText(statusText, left);
            if (statusRightText != null)
            {
                SetText(statusRightText, right);
            }
        }

        public void SetArrows(string value)
        {
            if (arrowText != null)
            {
                SetText(arrowText, value);
            }
        }

        public void SetEdge(Color color)
        {
            if (edge == null || color == shownEdge)
            {
                return;
            }

            shownEdge = color;
            edge.effectColor = color;
            edge.enabled = color.a > 0f;
        }

        private static void SetText(TextMeshProUGUI text, string value)
        {
            value = value ?? string.Empty;
            if (!string.Equals(text.text, value, System.StringComparison.Ordinal))
            {
                text.text = value;
            }
        }

        private void BuildHeader(UiTheme theme, float width)
        {
            nameText = CreateLine(theme, Root, "Name", Padding, width, theme.BodySize, theme.TitleColor, TextAlignmentOptions.MidlineLeft, RowHeight);
            nameText.fontStyle = FontStyles.Bold;
            nameText.overflowMode = TextOverflowModes.Ellipsis;
            levelText = CreateLine(theme, Root, "Level", Padding, width, theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineRight, RowHeight);
            // The name gives the level room at its right end.
            nameText.rectTransform.sizeDelta = new Vector2(width - (2f * Padding) - LevelWidth, RowHeight);
        }

        private static RectTransform CreatePlate(
            UiTheme theme,
            Transform parent,
            string name,
            Vector2 anchor,
            Vector2 position,
            Vector2 size)
        {
            var root = UiFactory.Create(name, parent);
            root.anchorMin = anchor;
            root.anchorMax = anchor;
            root.pivot = anchor;
            root.anchoredPosition = position;
            root.sizeDelta = size;
            var plate = root.gameObject.AddComponent<Image>();
            plate.color = theme.HudPlateColor;
            plate.raycastTarget = false;
            return root;
        }

        private static HudMeter CreateMeter(RectTransform frame, string name, float top, float width, float height)
        {
            var track = UiFactory.Create(name, frame);
            UiFactory.Place(track, new Vector2(Padding, top), new Vector2(width - (2f * Padding), height));
            return HudMeter.Create(track);
        }

        private static TextMeshProUGUI CreateMeterText(UiTheme theme, HudMeter meter, float size)
        {
            var text = UiFactory.BodyText(theme, meter.Track, "Numbers", size, theme.TextColor, TextAlignmentOptions.Center);
            UiFactory.Fill(text.rectTransform);
            HudText.Outline(text);
            return text;
        }

        private static TextMeshProUGUI CreateLine(
            UiTheme theme,
            RectTransform frame,
            string name,
            float top,
            float width,
            float size,
            Color color,
            TextAlignmentOptions alignment,
            float height = LineHeight)
        {
            var text = UiFactory.BodyText(theme, frame, name, size, color, alignment);
            UiFactory.Place(text.rectTransform, new Vector2(Padding, top), new Vector2(width - (2f * Padding), height));
            return text;
        }
    }
}
