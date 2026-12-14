using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The cast bar of the combat HUD, centred above the message line: a bar that fills over the
    // character's cast, with the ability's name on its left and the seconds left on its right. It
    // shows only while the character casts. A cancelled cast fills it red for CancelFlashSeconds
    // and fading, then it hides; a released one hides at once. Its root stays in place while it
    // hides, so the pieces above the HUD can keep clear of it. Texts and the fill change only when
    // what they show does, so a running cast allocates at most once a second.
    internal sealed class CastBarView
    {
        // In canvas units, so the texts read at 12 screen pixels or more at 1024x768.
        public const float Width = 360f;
        public const float Height = 30f;
        public const float TextSize = 20f;
        public const float TextInset = 8f;
        public const float CancelFlashSeconds = 0.6f;

        public static readonly Color FillColor = new Color(0.95f, 0.72f, 0.22f, 1f);
        public static readonly Color CancelledColor = new Color(0.85f, 0.18f, 0.14f, 1f);

        private readonly RectTransform root;
        private readonly GameObject body;
        private readonly HudMeter meter;
        private readonly TextMeshProUGUI nameText;
        private readonly TextMeshProUGUI secondsText;
        private float cancelledAt = float.NegativeInfinity;
        private int shownSeconds = -1;

        private CastBarView(RectTransform barRoot, GameObject barBody, HudMeter barMeter, TextMeshProUGUI name, TextMeshProUGUI seconds)
        {
            root = barRoot;
            body = barBody;
            meter = barMeter;
            nameText = name;
            secondsText = seconds;
        }

        public RectTransform Rect
        {
            get { return root; }
        }

        public bool IsVisible
        {
            get { return body.activeSelf; }
        }

        public bool IsCancelFlashing { get; private set; }

        public string NameText
        {
            get { return nameText.text; }
        }

        public string SecondsText
        {
            get { return secondsText.text; }
        }

        // The filled share of the bar.
        public float FillFraction
        {
            get { return meter.Fill.rectTransform.anchorMax.x; }
        }

        public Color FillColorShown
        {
            get { return meter.Fill.color; }
        }

        // A bar of Width and Height whose bottom stands at the given height above the bottom of
        // its parent, centred, hidden.
        public static CastBarView Create(UiTheme theme, Transform parent, float bottom)
        {
            var root = UiFactory.Create("CastBar", parent);
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, bottom);
            root.sizeDelta = new Vector2(Width, Height);

            var body = UiFactory.Create("Body", root);
            UiFactory.Fill(body);
            var meter = HudMeter.Create(body);
            var edge = HudEdge.Create(body, "Edge", 1f, 0f);
            edge.SetColor(HudEdge.InnerLineColor);

            var name = UiFactory.BodyText(theme, body, "Name", TextSize, theme.TextColor, TextAlignmentOptions.MidlineLeft);
            name.fontStyle = FontStyles.Bold;
            name.overflowMode = TextOverflowModes.Ellipsis;
            UiFactory.Stretch(name.rectTransform, Vector2.zero, new Vector2(0.75f, 1f), new Vector2(TextInset, 0f), Vector2.zero);
            HudText.Strong(name);

            var seconds = UiFactory.BodyText(theme, body, "Seconds", TextSize, theme.TextColor, TextAlignmentOptions.MidlineRight);
            seconds.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(seconds.rectTransform, new Vector2(0.75f, 0f), Vector2.one, Vector2.zero, new Vector2(-TextInset, 0f));
            HudText.Strong(seconds);

            body.gameObject.SetActive(false);
            return new CastBarView(root, body.gameObject, meter, name, seconds);
        }

        // The running cast: its ability's name, the share that passed, and the seconds left.
        public void ShowCast(string abilityName, float progress, float secondsLeft)
        {
            cancelledAt = float.NegativeInfinity;
            IsCancelFlashing = false;
            SetActive(true);
            SetName(abilityName);
            meter.Set(Mathf.Clamp01(progress), FillColor);
            // Tenths below AbilityBarPresentation.DecimalBelowSeconds, whole seconds above, as a
            // cooldown shows them; the text changes only when its value does.
            var seconds = Mathf.Max(0f, secondsLeft);
            var shown = seconds < AbilityBarPresentation.DecimalBelowSeconds
                ? Mathf.CeilToInt(seconds * 10f)
                : 100000 + Mathf.CeilToInt(seconds);
            if (shown != shownSeconds)
            {
                shownSeconds = shown;
                secondsText.text = AbilityBarPresentation.CooldownText(seconds);
            }
        }

        // The cast was cancelled: the bar fills red under the ability's name and fades.
        public void ShowCancelled(string abilityName, float now)
        {
            cancelledAt = now;
            IsCancelFlashing = true;
            SetActive(true);
            SetName(abilityName);
            secondsText.text = string.Empty;
            shownSeconds = -1;
            Update(now);
        }

        // Without a running cast: a cancel flash fades, otherwise the bar hides.
        public void Update(float now)
        {
            var age = now - cancelledAt;
            if (!IsCancelFlashing || age < 0f || age >= CancelFlashSeconds)
            {
                Hide();
                return;
            }

            var color = CancelledColor;
            color.a = 1f - (age / CancelFlashSeconds);
            meter.Set(1f, color);
        }

        public void Hide()
        {
            cancelledAt = float.NegativeInfinity;
            IsCancelFlashing = false;
            SetActive(false);
        }

        private void SetName(string abilityName)
        {
            var value = abilityName ?? string.Empty;
            if (!string.Equals(nameText.text, value, System.StringComparison.Ordinal))
            {
                nameText.text = value;
            }
        }

        private void SetActive(bool active)
        {
            if (body.activeSelf != active)
            {
                body.SetActive(active);
            }
        }
    }
}
