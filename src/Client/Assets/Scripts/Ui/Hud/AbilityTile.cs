using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The look of an ability's tile, which a slot of the bars, a row of the Abilities window, and a
    // dragged slot share: the slot's frame, and inside it the placeholder icon, the ability's
    // initials on the color of its combat style, until definitions have icons, or an item's icon.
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

        // Shows an ability's initials on its color as a ready slot draws them, or the frame alone
        // for null.
        public void Show(string abilityInitials, Color color, Color textColor)
        {
            var shown = abilityInitials != null;
            if (Icon.gameObject.activeSelf != shown)
            {
                Icon.gameObject.SetActive(shown);
            }

            Icon.sprite = null;
            Icon.color = shown ? color : Color.clear;
            Initials.color = textColor;
            Initials.text = abilityInitials ?? string.Empty;
        }

        // Shows an item's icon at full color without initials, such as a dragged slot of the
        // action bar.
        public void ShowIcon(Sprite itemIcon)
        {
            if (!Icon.gameObject.activeSelf)
            {
                Icon.gameObject.SetActive(true);
            }

            Icon.sprite = itemIcon;
            Icon.preserveAspect = true;
            Icon.color = Color.white;
            Initials.text = string.Empty;
        }
    }
}
