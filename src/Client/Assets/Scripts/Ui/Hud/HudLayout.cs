using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Shared canvas units for the persistent HUD and the spaces between its columns.
    public static class HudLayout
    {
        public const float ColumnGap = 12f;
        public const float InteractionWidth = 460f;
        public const float ChatMargin = 18f;
        public const float ChatHeight = 212f;
        private const float SocialWidth = 172f;
        private const float SocialHeight = 36f;

        public static void PlaceSocial(RectTransform button, UiTheme theme, bool inWorld)
        {
            var anchor = new Vector2(inWorld ? 1f : 0.5f, 1f);
            var left = inWorld ? -theme.ScreenMargin - SocialWidth : -SocialWidth * 0.5f;
            var top = inWorld ? theme.ScreenMargin : ColumnGap;
            UiFactory.Stretch(button, anchor, anchor,
                new Vector2(left, -top - SocialHeight), new Vector2(left + SocialWidth, -top));
        }

        public static void PlaceTracker(RectTransform tracker, UiTheme theme)
        {
            tracker.anchorMin = tracker.anchorMax = tracker.pivot = Vector2.one;
            tracker.anchoredPosition = new Vector2(-theme.ScreenMargin, -theme.ScreenMargin - SocialHeight - theme.ControlGap);
            tracker.sizeDelta = new Vector2(theme.QuestTrackerWidth, 0f);
        }

        public static void PlaceChat(RectTransform chat, UiTheme theme)
        {
            PlaceLeft(chat, theme, ChatMargin, ChatHeight);
        }

        public static void PlaceMessages(RectTransform panel, UiTheme theme)
        {
            PlaceLeft(panel, theme, ChatMargin + ChatHeight + ColumnGap, panel.sizeDelta.y);
        }

        public static float ChatWidth(float canvasWidth, UiTheme theme)
        {
            var room = canvasWidth * 0.5f - CombatHud.ColumnHalfWidth(theme) - ColumnGap - ChatMargin;
            return Mathf.Clamp(room, 240f, 620f);
        }

        private static void PlaceLeft(RectTransform panel, UiTheme theme, float bottom, float height)
        {
            var width = ((RectTransform)panel.parent).rect.width;
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.zero;
            panel.anchoredPosition = new Vector2(ChatMargin, bottom);
            panel.sizeDelta = new Vector2(ChatWidth(width, theme), height);
        }
    }
}
