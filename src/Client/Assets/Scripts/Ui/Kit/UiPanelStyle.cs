using System;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Panels share the theme's art. Early startup and standalone tools also work without it.
    [Serializable]
    public sealed class UiPanelStyle
    {
        internal static readonly UiPanelStyle Default = new UiPanelStyle();

        [NonSerialized] internal UiTheme Theme;
        public TMP_FontAsset Font;
        public float ButtonSize = 14f;
        public float FieldSize = 15f;
        public float SectionSize = 12f;
        public float EntryFieldHeight = 36f;
        public float MainButtonHeight = 44f;
        public float MainButtonSize = 17f;
        public float RowHeight = 22f;
        public float LabelWidth = 150f;
        public float RowGap = 6f;
        public Vector2 FieldPadding = new Vector2(10f, 2f);
        public Vector2 ButtonPadding = new Vector2(6f, 2f);
        public Color BackdropColor = new Color(0.03f, 0.035f, 0.045f, 1f);
        public Color PanelColor = new Color32(25, 30, 37, 250);
        public Color PanelBorderColor = new Color(0.24f, 0.28f, 0.34f, 0.9f);
        public Color HeaderColor = new Color(0.085f, 0.10f, 0.125f, 1f);
        public Color TextPrimary = new Color32(239, 239, 232, 255);
        public Color TextSecondary = new Color(0.68f, 0.73f, 0.80f, 1f);
        public Color TextMuted = new Color32(158, 168, 179, 255);
        public Color AccentColor = new Color32(245, 184, 116, 255);
        public Color DangerColor = new Color(0.98f, 0.48f, 0.40f, 1f);
        public Color WarningColor = new Color(0.98f, 0.77f, 0.34f, 1f);
        public Color SuccessColor = new Color(0.46f, 0.80f, 0.52f, 1f);
        public Color ButtonColor = new Color32(62, 73, 86, 255);
        public Color ButtonActiveColor = new Color32(102, 83, 62, 255);
        public Color ButtonDangerColor = new Color(0.47f, 0.17f, 0.16f, 1f);
        public Color ButtonQuietColor = new Color32(45, 54, 65, 255);
        public Color InputColor = new Color(0.025f, 0.03f, 0.04f, 1f);
        public Color SelectionColor = new Color(0.30f, 0.50f, 0.80f, 0.6f);

        public TMP_FontAsset TextFont => Font != null ? Font
            : Theme != null && Theme.BodyFont != null ? Theme.BodyFont : TMP_Settings.defaultFontAsset;

        public Color ButtonFill(UiButtonTone tone)
        {
            return tone switch
            {
                UiButtonTone.Primary => ButtonActiveColor,
                UiButtonTone.Danger => ButtonDangerColor,
                UiButtonTone.Quiet => ButtonQuietColor,
                _ => ButtonColor
            };
        }
    }
}
