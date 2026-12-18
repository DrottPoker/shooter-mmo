using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Text over the world in the theme's fonts: a dark outline, and for small text on a bright
    // fill a shadow as well, on the text's own material instance, so it reads on bright ground. The world labels' outlined material belongs to the
    // default font and does not fit the theme's.
    internal static class HudText
    {
        public const float OutlineWidth = 0.2f;
        public static readonly Color OutlineColor = new Color(0f, 0f, 0f, 0.85f);

        // A heavier outline and a soft dark shadow below and right of the glyphs, for small text
        // that must read on a bright fill and on the dark track beside it alike, such as the
        // numbers on a health bar or the refusal line over the ground.
        public const float StrongOutlineWidth = 0.3f;
        public static readonly Color ShadowColor = new Color(0f, 0f, 0f, 0.9f);
        public const float ShadowOffset = 0.8f;
        public const float ShadowDilate = 0.5f;
        public const float ShadowSoftness = 0.3f;

        public static void Outline(TextMeshProUGUI text)
        {
            Outline(text, OutlineWidth);
        }

        public static void Strong(TextMeshProUGUI text)
        {
            Shadow(text, StrongOutlineWidth, ShadowDilate);
        }

        // Lighter than the small numbers drawn directly over an illustration.
        public static void Floating(TextMeshProUGUI text)
        {
            Shadow(text, 0.14f, 0.22f);
        }

        private static void Shadow(TextMeshProUGUI text, float width, float dilate)
        {
            Outline(text, width);
            var material = text.fontMaterial;
            material.EnableKeyword(ShaderUtilities.Keyword_Underlay);
            material.SetColor(ShaderUtilities.ID_UnderlayColor, ShadowColor);
            material.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, ShadowOffset);
            material.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -ShadowOffset);
            material.SetFloat(ShaderUtilities.ID_UnderlayDilate, dilate);
            material.SetFloat(ShaderUtilities.ID_UnderlaySoftness, ShadowSoftness);
            text.UpdateMeshPadding();
        }

        private static void Outline(TextMeshProUGUI text, float width)
        {
            // A theme without its fonts draws with the default font, as the windows do.
            if (text.font == null)
            {
                text.font = TMP_Settings.defaultFontAsset;
            }

            // fontMaterial makes the instance; the mobile SDF shader draws an outline only with
            // its keyword. The shader centres an outline on the glyph's edge, which eats half of
            // it out of a thin stroke, so the face widens by as much and keeps its weight.
            var material = text.fontMaterial;
            material.EnableKeyword(ShaderUtilities.Keyword_Outline);
            text.outlineWidth = width;
            text.outlineColor = OutlineColor;
            material.SetFloat(ShaderUtilities.ID_FaceDilate, width);
            text.UpdateMeshPadding();
        }
    }
}
