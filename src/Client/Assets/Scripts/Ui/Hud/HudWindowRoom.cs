using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The usable height depends on which parts of the HUD sit below the window.
    public static class HudWindowRoom
    {
        // The bottom of a window that stands above the HUD's centre column, as the Abilities
        // window keeps it: the HUD's bars, message line, and cast bar, and the gap above the
        // highest point a gained experience label reaches.
        public const float BottomGap = 12f;
        public const float Bottom = CombatHud.ReservedBottom + ExperienceBar.GainReach + BottomGap;

        public const float SideBottom = ExperienceBar.ReservedBottom + BottomGap;
        public const float ChatBottom = HudLayout.ChatMargin + HudLayout.ChatHeight + BottomGap;

        // UiWindow.Place positions a fixed width relative to one anchor.
        public static float BottomOf(RectTransform window, float canvasWidth, UiTheme theme)
        {
            var left = (window.anchorMin.x * canvasWidth) + window.anchoredPosition.x - (window.pivot.x * window.sizeDelta.x);
            var right = left + window.sizeDelta.x;
            var center = canvasWidth * 0.5f;
            var clear = CombatHud.ColumnHalfWidth(theme) + theme.WindowGap;
            var bottom = right > center - clear && left < center + clear ? Bottom : SideBottom;
            var chatRight = HudLayout.ChatMargin + HudLayout.ChatWidth(canvasWidth, theme);
            return left < chatRight + theme.WindowGap && right > HudLayout.ChatMargin
                ? Mathf.Max(bottom, ChatBottom)
                : bottom;
        }

        public static void Fit(UiWindow window, Vector2 canvasSize, UiTheme theme, bool fitBody = true)
        {
            window.SetMaximumHeight(MaximumHeight(window.Rect, canvasSize, theme));
            if (fitBody && window.IsOpen)
            {
                window.FitBody();
            }
        }

        // The tallest a window at its place grows on a canvas of the size: from the top at which
        // the windows start down to the bottom it keeps. Its body scrolls beyond that.
        public static float MaximumHeight(RectTransform window, Vector2 canvasSize, UiTheme theme)
        {
            return canvasSize.y - BottomOf(window, canvasSize.x, theme) - theme.WindowTop;
        }
    }
}
