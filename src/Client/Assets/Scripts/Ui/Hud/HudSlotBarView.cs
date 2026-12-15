using System;
using Mmorpg.Client.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A row of ten square slots with a small gap on one dark plate at the bottom centre, which the
    // ability bar and the action bar above it share. Its root spans the canvas between the screen
    // margins, and the slots keep the theme's slot size while the row fits that width; on a
    // narrower canvas every slot and gap shrinks by the same share, so the row never leaves the
    // screen, and both rows shrink alike.
    [DisallowMultipleComponent]
    public sealed class HudSlotBarView : MonoBehaviour
    {
        public const string AbilityBarName = "AbilityBar";
        public const string ActionBarName = "ActionBar";

        // The height a row keeps for itself with the default theme measures: a slot and the
        // plate's padding above and below it.
        public const float Height = 66f;

        private const float Padding = 6f;

        private readonly HudSlotView[] slots = new HudSlotView[AbilityBar.SlotCount];
        private UiTheme theme;
        private RectTransform root;
        private RectTransform plate;
        private Sprite sweepSprite;
        private float fittedWidth = -1f;

        public RectTransform Plate
        {
            get { return plate; }
        }

        public int Count
        {
            get { return slots.Length; }
        }

        internal Sprite SweepSprite
        {
            get { return sweepSprite; }
        }

        // The size every slot draws at now.
        public float SlotSize { get; private set; }

        public HudSlotView this[int slotIndex]
        {
            get { return slots[slotIndex]; }
        }

        // A row whose bottom stands the given height above the bottom of its canvas. Its slots are
        // named slotName and their number, and keyLabel gives the key in the corner of a slot by
        // its zero-based index.
        public static HudSlotBarView Create(
            UiTheme theme,
            Transform parent,
            float bottom,
            string barName,
            string slotName,
            Func<int, string> keyLabel)
        {
            if (keyLabel == null)
            {
                throw new ArgumentNullException(nameof(keyLabel));
            }

            var root = UiFactory.Create(barName, parent);
            root.anchorMin = new Vector2(0f, 0f);
            root.anchorMax = new Vector2(1f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.offsetMin = new Vector2(theme.ScreenMargin, bottom);
            root.offsetMax = new Vector2(-theme.ScreenMargin, bottom + Height);
            var view = root.gameObject.AddComponent<HudSlotBarView>();
            view.theme = theme;
            view.root = root;

            var plateImage = UiFactory.Create("Plate", root).gameObject.AddComponent<Image>();
            plateImage.color = theme.HudPlateColor;
            plateImage.raycastTarget = false;
            view.plate = plateImage.rectTransform;
            view.plate.anchorMin = new Vector2(0.5f, 0f);
            view.plate.anchorMax = new Vector2(0.5f, 0f);
            view.plate.pivot = new Vector2(0.5f, 0f);

            // An image fills by its sprite only, so the sweeps draw one plain white sprite that
            // the row owns.
            view.sweepSprite = CreateSweepSprite();
            for (var index = 0; index < view.slots.Length; index++)
            {
                view.slots[index] = HudSlotView.Create(theme, view.plate, slotName + (index + 1), index, keyLabel(index), view.sweepSprite);
            }

            view.Fit();
            return view;
        }

        // Lays the slots out for the width the root has now. A change of the canvas size calls
        // it, never the screen's pixels.
        public void Fit()
        {
            var width = root.rect.width;
            if (Mathf.Approximately(width, fittedWidth))
            {
                return;
            }

            fittedWidth = width;
            var count = slots.Length;
            var slot = FullSlotSize(theme);
            var gap = theme.SlotSpacing;
            var full = FullWidth(theme);
            var scale = full > 0f && width > 0f ? Mathf.Min(1f, width / full) : 1f;
            slot *= scale;
            gap *= scale;
            var padding = Padding * scale;
            SlotSize = slot;
            plate.anchoredPosition = Vector2.zero;
            plate.sizeDelta = new Vector2((count * slot) + ((count - 1) * gap) + (2f * padding), slot + (2f * padding));
            for (var index = 0; index < count; index++)
            {
                var rect = slots[index].Rect;
                rect.anchoredPosition = new Vector2(padding + (index * (slot + gap)), 0f);
                rect.sizeDelta = new Vector2(slot, slot);
            }
        }

        // The width of a row's plate with every slot at the theme's size; a narrower canvas
        // scales the row down from it.
        public static float FullWidth(UiTheme theme)
        {
            var count = AbilityBar.SlotCount;
            return (count * FullSlotSize(theme)) + ((count - 1) * theme.SlotSpacing) + (2f * Padding);
        }

        private static float FullSlotSize(UiTheme theme)
        {
            return Mathf.Min(theme.SlotSize, Height - (2f * Padding));
        }

        // A plain white sprite over Unity's built-in white texture, which it does not own.
        public static Sprite CreateSweepSprite()
        {
            var texture = Texture2D.whiteTexture;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
            sprite.name = "SlotSweep";
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }

        private void OnDestroy()
        {
            if (sweepSprite != null)
            {
                Destroy(sweepSprite);
            }
        }

        private void OnRectTransformDimensionsChange()
        {
            if (root != null)
            {
                Fit();
            }
        }
    }
}
