using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // Both bars, the Abilities window and the dragged tile share the same frame and icon.
    internal readonly struct AbilityTile
    {
        private static readonly Color FallbackFrameColor = new Color(0.05f, 0.06f, 0.07f, 0.9f);

        private AbilityTile(Image frame, Image icon, TextMeshProUGUI initials)
        {
            Frame = frame;
            Icon = icon;
            Initials = initials;
        }

        // The frame on the root, the only part that may take the pointer.
        public Image Frame { get; }

        public Image Icon { get; }

        public TextMeshProUGUI Initials { get; }

        // A tile on the root, which sizes it. The initials fill the icon up to initialsTop of its
        // height, so the bar keeps them clear of the key in its corner.
        public static AbilityTile Create(UiTheme theme, RectTransform root, float initialsTop, bool takesPointer)
        {
            var frame = root.gameObject.AddComponent<Image>();
            UiFactory.SetSprite(frame, theme.SlotBackground, theme.SlotTint);
            if (theme.SlotBackground == null)
            {
                frame.color = FallbackFrameColor;
            }

            frame.raycastTarget = takesPointer;

            var icon = UiFactory.Create("Icon", root).gameObject.AddComponent<Image>();
            icon.raycastTarget = false;
            UiFactory.Fill(icon.rectTransform, theme.IconInset * 0.5f);
            var initials = UiFactory.Text(icon.rectTransform, "Initials", theme.TitleFont, theme.BodySize + 2f, theme.TextColor, TextAlignmentOptions.Center);
            initials.fontStyle = FontStyles.Bold;
            initials.enableAutoSizing = true;
            initials.fontSizeMin = 8f;
            initials.fontSizeMax = theme.BodySize + 2f;
            UiFactory.Stretch(initials.rectTransform, Vector2.zero, new Vector2(1f, initialsTop), Vector2.zero, Vector2.zero);
            return new AbilityTile(frame, icon, initials);
        }

        // A ready tile uses the original colors of the art or a readable fallback.
        public void Show(Sprite sprite, string initials, Color fallbackColor, Color textColor)
        {
            Icon.sprite = sprite;
            Icon.preserveAspect = sprite != null;
            Icon.color = sprite != null ? Color.white : fallbackColor;
            Initials.color = textColor;
            Initials.text = sprite != null ? string.Empty : initials;
            Initials.gameObject.SetActive(sprite == null);
        }
    }
}
