using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A frame of the HUD for one unit on the dark HUD plate: the name and the level in its top
    // row, the health bar with its numbers, and below it either the mana bar, a status line, and
    // the arrow count of the character, or the detail line of a target. A target's frame has a
    // thin border in its relation's color over the same dark plate. A status or detail line that
    // is empty takes no room: the rows below it move up and the frame shrinks. The numbers on the
    // bars have a heavy outline and a shadow, so they read on the fill and on the track alike.
    // Every setter writes only when its values change, so a frame that shows the same values
    // allocates nothing. Nothing on it takes a raycast.
    internal sealed class UnitFrameView
    {
        public const float PlayerWidth = 300f;
        public const float TargetWidth = 340f;

        private const float Padding = 12f;
        private const float RowHeight = 24f;
        private const float HealthHeight = 20f;
        private const float ManaHeight = 16f;
        private const float RowGap = 4f;
        private const float LineHeight = 20f;
        private const float EdgeWidth = 3f;
        private const float LevelWidth = 90f;
        private const float HealthTextSize = 15f;
        private const float ManaTextSize = 13f;

        private TextMeshProUGUI nameText;
        private TextMeshProUGUI levelText;
        private TextMeshProUGUI healthText;
        private TextMeshProUGUI manaText;
        private TextMeshProUGUI statusText;
        private TextMeshProUGUI statusRightText;
        private TextMeshProUGUI arrowText;
        private HudMeter health;
        private HudMeter mana;
        private HudEdge edge;
        private float statusTop;
        private float width;
        private bool statusShown = true;
        private bool arrowsShown = true;
        private int shownHealth = int.MinValue;
        private int shownMaximumHealth = int.MinValue;
        private int shownMana = int.MinValue;
        private int shownMaximumMana = int.MinValue;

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
            get { return edge != null ? edge.Color : Color.clear; }
        }

        public Color PlateColor
        {
            get { return Root.GetComponent<Image>().color; }
        }

        // Whether the status or detail line takes its row now.
        public bool IsStatusShown
        {
            get { return statusShown; }
        }

        // Whether the arrow line takes its row now.
        public bool IsArrowLineShown
        {
            get { return arrowsShown; }
        }

        public float Height
        {
            get { return Root.sizeDelta.y; }
        }

        // The character's frame in the top left corner, a screen margin from both edges.
        public static UnitFrameView CreatePlayer(UiTheme theme, Transform parent, string name)
        {
            var view = new UnitFrameView { width = PlayerWidth };
            view.Root = CreatePlate(theme, parent, name, new Vector2(0f, 1f), new Vector2(theme.ScreenMargin, -theme.ScreenMargin));
            view.BuildHeader(theme);
            var healthTop = Padding + RowHeight + RowGap;
            view.health = view.CreateMeter("Health", healthTop, HealthHeight);
            view.healthText = CreateMeterText(theme, view.health, HealthTextSize);
            var manaTop = healthTop + HealthHeight + RowGap;
            view.mana = view.CreateMeter("Mana", manaTop, ManaHeight);
            view.manaText = CreateMeterText(theme, view.mana, ManaTextSize);
            view.statusTop = manaTop + ManaHeight + RowGap;
            view.statusText = view.CreateLine(theme, "Status", theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineLeft);
            view.statusRightText = view.CreateLine(theme, "StatusRight", theme.LabelSize, theme.WarningColor, TextAlignmentOptions.MidlineRight);
            view.arrowText = view.CreateLine(theme, "Arrows", theme.SmallSize, theme.MutedTextColor, TextAlignmentOptions.MidlineLeft);
            view.Layout(false, false);
            return view;
        }

        // The selected target's frame at the top centre, a screen margin from the top edge.
        public static UnitFrameView CreateTarget(UiTheme theme, Transform parent, string name)
        {
            var view = new UnitFrameView { width = TargetWidth };
            view.Root = CreatePlate(theme, parent, name, new Vector2(0.5f, 1f), new Vector2(0f, -theme.ScreenMargin));
            view.BuildHeader(theme);
            var healthTop = Padding + RowHeight + RowGap;
            view.health = view.CreateMeter("Health", healthTop, HealthHeight);
            view.healthText = CreateMeterText(theme, view.health, HealthTextSize);
            view.statusTop = healthTop + HealthHeight + RowGap;
            view.statusText = view.CreateLine(theme, "Detail", theme.LabelSize, theme.MutedTextColor, TextAlignmentOptions.MidlineLeft);
            view.edge = HudEdge.Create(view.Root, "Edge", EdgeWidth, 0f);
            view.Layout(false, false);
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

        // An empty status, with an empty right side, gives its row up.
        public void SetStatus(string left, string right)
        {
            SetText(statusText, left);
            if (statusRightText != null)
            {
                SetText(statusRightText, right);
            }

            Layout(statusText.text.Length > 0 || (statusRightText != null && statusRightText.text.Length > 0), arrowsShown);
        }

        public void SetArrows(string value)
        {
            if (arrowText != null)
            {
                SetText(arrowText, value);
                Layout(statusShown, arrowText.text.Length > 0);
            }
        }

        public void SetEdge(Color color)
        {
            edge?.SetColor(color);
        }

        private static void SetText(TextMeshProUGUI text, string value)
        {
            value = value ?? string.Empty;
            if (!string.Equals(text.text, value, System.StringComparison.Ordinal))
            {
                text.text = value;
            }
        }

        // Places the status row, the arrow row below it, and the frame's height, once for each
        // change of which rows show. An empty row takes no room.
        private void Layout(bool showStatus, bool showArrows)
        {
            showArrows &= arrowText != null;
            if (showStatus == statusShown && showArrows == arrowsShown && Root.sizeDelta.y > 0f)
            {
                return;
            }

            statusShown = showStatus;
            arrowsShown = showArrows;
            SetActive(statusText.gameObject, showStatus);
            if (statusRightText != null)
            {
                SetActive(statusRightText.gameObject, showStatus);
            }

            if (arrowText != null)
            {
                SetActive(arrowText.gameObject, showArrows);
            }

            var top = statusTop;
            if (showStatus)
            {
                PlaceLine(statusText, top);
                if (statusRightText != null)
                {
                    PlaceLine(statusRightText, top);
                }

                top += LineHeight;
            }

            if (showArrows)
            {
                PlaceLine(arrowText, top);
                top += LineHeight;
            }

            // The last row's gap below the bars falls away when no line follows them.
            var bottom = top == statusTop ? top - RowGap : top;
            Root.sizeDelta = new Vector2(width, bottom + Padding);
        }

        private void BuildHeader(UiTheme theme)
        {
            nameText = CreateLine(theme, "Name", theme.BodySize, theme.TitleColor, TextAlignmentOptions.MidlineLeft, RowHeight);
            nameText.fontStyle = FontStyles.Bold;
            nameText.overflowMode = TextOverflowModes.Ellipsis;
            levelText = CreateLine(theme, "Level", theme.LabelSize, theme.TextColor, TextAlignmentOptions.MidlineRight, RowHeight);
            PlaceLine(nameText, Padding, RowHeight);
            PlaceLine(levelText, Padding, RowHeight);

            // The name gives the level room at its right end.
            nameText.rectTransform.sizeDelta = new Vector2(width - (2f * Padding) - LevelWidth, RowHeight);
        }

        private static RectTransform CreatePlate(UiTheme theme, Transform parent, string name, Vector2 anchor, Vector2 position)
        {
            var root = UiFactory.Create(name, parent);
            root.anchorMin = anchor;
            root.anchorMax = anchor;
            root.pivot = anchor;
            root.anchoredPosition = position;
            var plate = root.gameObject.AddComponent<Image>();
            plate.color = theme.HudPlateColor;
            plate.raycastTarget = false;
            return root;
        }

        private HudMeter CreateMeter(string name, float top, float height)
        {
            var track = UiFactory.Create(name, Root);
            UiFactory.Place(track, new Vector2(Padding, top), new Vector2(width - (2f * Padding), height));
            return HudMeter.Create(track);
        }

        private static TextMeshProUGUI CreateMeterText(UiTheme theme, HudMeter meter, float size)
        {
            var text = UiFactory.BodyText(theme, meter.Track, "Numbers", size, theme.QuantityColor, TextAlignmentOptions.Center);
            text.fontStyle = FontStyles.Bold;
            UiFactory.Fill(text.rectTransform);
            HudText.Strong(text);
            return text;
        }

        private TextMeshProUGUI CreateLine(
            UiTheme theme,
            string name,
            float size,
            Color color,
            TextAlignmentOptions alignment,
            float height = LineHeight)
        {
            var text = UiFactory.BodyText(theme, Root, name, size, color, alignment);
            UiFactory.Place(text.rectTransform, new Vector2(Padding, statusTop), new Vector2(width - (2f * Padding), height));
            return text;
        }

        private void PlaceLine(TextMeshProUGUI text, float top, float height = LineHeight)
        {
            UiFactory.Place(text.rectTransform, new Vector2(Padding, top), new Vector2(width - (2f * Padding), height));
        }

        private static void SetActive(GameObject target, bool active)
        {
            if (target.activeSelf != active)
            {
                target.SetActive(active);
            }
        }
    }
}
