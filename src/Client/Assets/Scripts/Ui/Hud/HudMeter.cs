using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A bar of the HUD: a dark track and a fill that its anchor stretches to the fraction. The
    // fill changes only when the fraction or the color does, so a frame that shows the same
    // value rebuilds no mesh.
    internal sealed class HudMeter
    {
        public static readonly Color TrackColor = new Color(0f, 0f, 0f, 0.7f);

        private float shownFraction = -1f;
        private Color shownColor;

        private HudMeter(RectTransform track, Image fill)
        {
            Track = track;
            Fill = fill;
        }

        public RectTransform Track { get; }

        public Image Fill { get; }

        // A track that fills its rect, with its fill inset by one unit.
        public static HudMeter Create(RectTransform track)
        {
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.color = TrackColor;
            trackImage.raycastTarget = false;
            var fill = UiFactory.Create("Fill", track).gameObject.AddComponent<Image>();
            fill.raycastTarget = false;
            UiFactory.Stretch(fill.rectTransform, Vector2.zero, Vector2.one, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            return new HudMeter(track, fill);
        }

        public void Set(float fraction, Color color)
        {
            if (Mathf.Approximately(fraction, shownFraction) && color == shownColor)
            {
                return;
            }

            shownFraction = fraction;
            shownColor = color;
            Fill.rectTransform.anchorMax = new Vector2(fraction, 1f);
            Fill.color = color;
        }
    }

    // Places a point of the world on a layer that fills its overlay canvas.
    internal static class HudWorldProjection
    {
        public static bool TryProject(RectTransform layer, Camera playerCamera, Vector3 worldPosition, out Vector2 local)
        {
            local = Vector2.zero;
            var screen = playerCamera.WorldToScreenPoint(worldPosition);
            return screen.z > 0f
                && RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, null, out local);
        }
    }
}
