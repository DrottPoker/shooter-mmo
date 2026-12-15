using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The room the HUD leaves a window of the Windows layer: the bottom above the bottom of the
    // screen that a window keeps so it never covers the HUD's bars, their message line, the cast
    // bar, or a gained experience label, and the height that leaves it below the top at which the
    // windows start, for the canvas size of the moment.
    public static class HudWindowRoom
    {
        // The bottom of a window that stands above the HUD's centre column, as the Abilities
        // window keeps it: the HUD's bars, message line, and cast bar, and the gap above the
        // highest point a gained experience label reaches.
        public const float BottomGap = 12f;
        public const float Bottom = CombatHud.ReservedBottom + ExperienceBar.GainReach + BottomGap;

        // The bottom of a window that stands beside that column, which covers none of it: above
        // the row of the experience bar, whose plate grows sideways with its texts.
        public const float SideBottom = ExperienceBar.ReservedBottom + BottomGap;

        // The bottom that a window placed on a canvas of the width keeps: Bottom when it stands
        // above the HUD's centre column or closer to it than the gap between windows, and
        // SideBottom when it stands beside it, where it covers nothing of the HUD's bars. A
        // window is as wide as its sizeDelta and placed by one anchor, as UiWindow.Place does.
        public static float BottomOf(RectTransform window, float canvasWidth, UiTheme theme)
        {
            var left = (window.anchorMin.x * canvasWidth) + window.anchoredPosition.x - (window.pivot.x * window.sizeDelta.x);
            var right = left + window.sizeDelta.x;
            var center = canvasWidth * 0.5f;
            var clear = CombatHud.ColumnHalfWidth(theme) + theme.WindowGap;
            return right <= center - clear || left >= center + clear ? SideBottom : Bottom;
        }

        // The tallest a window at its place grows on a canvas of the size: from the top at which
        // the windows start down to the bottom it keeps. Its body scrolls beyond that.
        public static float MaximumHeight(RectTransform window, Vector2 canvasSize, UiTheme theme)
        {
            return canvasSize.y - BottomOf(window, canvasSize.x, theme) - theme.WindowTop;
        }
    }
}
