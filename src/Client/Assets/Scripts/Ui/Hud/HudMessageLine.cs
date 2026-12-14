using System;
using Mmorpg.Client.Core;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The line centred above the ability bar that says why the newest ability, attack, or use of
    // an item was refused. It shows the newest refusal for VisibleSeconds and fades out over FadeSeconds, in
    // bold text with a heavy outline and a shadow, so it reads on bright ground at 1024x768.
    internal sealed class HudMessageLine
    {
        public const float VisibleSeconds = 2.5f;
        public const float FadeSeconds = 0.5f;
        public const float Height = 32f;
        public const float TextSize = 22f;

        private readonly TextMeshProUGUI text;
        private readonly Color color;
        private float shownAt = float.NegativeInfinity;
        private float shownAlpha = -1f;

        private HudMessageLine(TextMeshProUGUI line, Color lineColor)
        {
            text = line;
            color = lineColor;
        }

        public RectTransform Rect
        {
            get { return text.rectTransform; }
        }

        public string Text
        {
            get { return text.text; }
        }

        public bool IsVisible
        {
            get { return text.gameObject.activeSelf; }
        }

        // A line of the given width whose bottom stands at the given height above the bottom of
        // its parent, centred.
        public static HudMessageLine Create(UiTheme theme, Transform parent, float bottom, float width)
        {
            var line = UiFactory.BodyText(theme, parent, "HudMessageLine", TextSize, theme.WarningColor, TextAlignmentOptions.Center);
            line.fontStyle = FontStyles.Bold;
            line.overflowMode = TextOverflowModes.Ellipsis;
            HudText.Strong(line);
            var rect = line.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0f);
            rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, bottom);
            rect.sizeDelta = new Vector2(width, Height);
            line.gameObject.SetActive(false);
            return new HudMessageLine(line, theme.WarningColor);
        }

        public void Show(string message, float now)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            text.text = message;
            shownAt = now;
            shownAlpha = -1f;
            Update(now);
        }

        public void Update(float now)
        {
            var alpha = Alpha(now - shownAt);
            var visible = alpha > 0f;
            if (text.gameObject.activeSelf != visible)
            {
                text.gameObject.SetActive(visible);
            }

            if (visible && !Mathf.Approximately(alpha, shownAlpha))
            {
                shownAlpha = alpha;
                var faded = color;
                faded.a *= alpha;
                text.color = faded;
            }
        }

        public void Hide()
        {
            shownAt = float.NegativeInfinity;
            Update(0f);
        }

        // Full for VisibleSeconds, then fading out over FadeSeconds.
        public static float Alpha(float age)
        {
            if (age < 0f || age >= VisibleSeconds + FadeSeconds)
            {
                return 0f;
            }

            return age <= VisibleSeconds ? 1f : 1f - ((age - VisibleSeconds) / FadeSeconds);
        }

        // The text for a refusal: a weapon requirement names the weapon the ability needs, a code
        // with a text of its own shows it, and any other code shows a plain failure, never the
        // code. The diagnostic goes to the log.
        public static string TextFor(TextCatalog texts, string code, string diagnostic, AbilityDefinition ability)
        {
            texts = texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
            if (string.Equals(code, RealtimeAbilityErrorCodes.WeaponRequired, StringComparison.Ordinal))
            {
                var style = ability?.WeaponRequirement?.CombatStyle;
                if (string.Equals(style, CombatStyleIds.Melee, StringComparison.Ordinal))
                {
                    return texts.Get("ui/abilities/needs-melee-weapon");
                }

                if (string.Equals(style, CombatStyleIds.Ranged, StringComparison.Ordinal))
                {
                    return texts.Get("ui/abilities/needs-ranged-weapon");
                }

                if (string.Equals(style, CombatStyleIds.Magic, StringComparison.Ordinal))
                {
                    return texts.Get("ui/abilities/needs-magic-weapon");
                }
            }

            if (MessageText.IsListed(texts, code))
            {
                return ClientMessages.Text(texts, code, diagnostic);
            }

            ClientLog.Warning(ClientLogCategory.Client, "Unlisted refusal [" + code + "]: " + diagnostic);
            return texts.Get("ui/combat/failed");
        }
    }
}
