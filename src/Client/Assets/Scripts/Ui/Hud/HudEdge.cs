using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A real border inside a rect of the HUD: four thin images along its edges in one color,
    // and, when asked for, a dark line just inside them, so the edge stands out against a tile
    // of a similar color. A clear color hides it. It changes its images only when the color
    // does, and nothing on it takes a raycast.
    internal sealed class HudEdge
    {
        public static readonly Color InnerLineColor = new Color(0f, 0f, 0f, 0.85f);

        private readonly Image[] outer;
        private readonly Image[] inner;
        private Color shownColor = Color.clear;

        private HudEdge(Image[] outerSides, Image[] innerSides)
        {
            outer = outerSides;
            inner = innerSides;
        }

        public Color Color
        {
            get { return shownColor; }
        }

        public float Width { get; private set; }

        // A border of the given width inside the parent's edges, with a dark line of the given
        // width inside it, or none for 0. It starts hidden.
        public static HudEdge Create(RectTransform parent, string name, float width, float innerWidth)
        {
            var outer = CreateSides(parent, name, 0f, width, Color.clear);
            var inner = innerWidth > 0f ? CreateSides(parent, name + "Inner", width, innerWidth, InnerLineColor) : null;
            var edge = new HudEdge(outer, inner) { Width = width };
            edge.SetActive(false);
            return edge;
        }

        public void SetColor(Color color)
        {
            if (color == shownColor)
            {
                return;
            }

            shownColor = color;
            var visible = color.a > 0f;
            SetActive(visible);
            if (!visible)
            {
                return;
            }

            for (var index = 0; index < outer.Length; index++)
            {
                outer[index].color = color;
            }
        }

        private void SetActive(bool active)
        {
            for (var index = 0; index < outer.Length; index++)
            {
                if (outer[index].gameObject.activeSelf != active)
                {
                    outer[index].gameObject.SetActive(active);
                }

                if (inner != null && inner[index].gameObject.activeSelf != active)
                {
                    inner[index].gameObject.SetActive(active);
                }
            }
        }

        // Top, bottom, left, and right, inset from the parent's edges and as thick as given. The
        // sides of the left and right stop at the top and bottom ones, so no corner draws twice.
        private static Image[] CreateSides(RectTransform parent, string name, float inset, float thickness, Color color)
        {
            var sides = new Image[4];
            sides[0] = Side(parent, name + "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(inset, -inset - thickness), new Vector2(-inset, -inset));
            sides[1] = Side(parent, name + "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(inset, inset), new Vector2(-inset, inset + thickness));
            sides[2] = Side(parent, name + "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(inset, inset + thickness), new Vector2(inset + thickness, -inset - thickness));
            sides[3] = Side(parent, name + "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-inset - thickness, inset + thickness), new Vector2(-inset, -inset - thickness));
            for (var index = 0; index < sides.Length; index++)
            {
                sides[index].color = color;
            }

            return sides;
        }

        private static Image Side(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var image = UiFactory.Create(name, parent).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            UiFactory.Stretch(image.rectTransform, anchorMin, anchorMax, offsetMin, offsetMax);
            return image;
        }
    }
}
