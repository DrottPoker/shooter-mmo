using UnityEngine;
using UnityEngine.EventSystems;

namespace Mmorpg.Client.Ui
{
    // The picture of what a drag carries, which follows the pointer under a root of an overlay
    // canvas: the dragged item of the inventory, or the tile of a dragged ability. It sizes in
    // the canvas units of its root, takes no raycast, so the slot under it still takes the drop,
    // and trails the pointer by an offset, so the slot's own highlight stays visible. Its owner
    // adds what it shows to Rect.
    public sealed class UiDragGhost
    {
        public const float Alpha = 0.9f;

        private readonly RectTransform root;
        private readonly Vector2 pointerOffset;

        private UiDragGhost(RectTransform root, RectTransform rect, Vector2 pointerOffset)
        {
            this.root = root;
            this.pointerOffset = pointerOffset;
            Rect = rect;
        }

        public RectTransform Rect { get; private set; }

        public bool IsShown
        {
            get { return Rect != null; }
        }

        // A ghost of a size in canvas units as the last child of the root, so it draws over the
        // root's other children.
        public static UiDragGhost Create(RectTransform root, string name, Vector2 size, Vector2 pointerOffset)
        {
            if (root == null)
            {
                return null;
            }

            var ghostObject = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform)ghostObject.transform;
            rect.SetParent(root, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = size;
            var group = ghostObject.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            group.alpha = Alpha;
            rect.SetAsLastSibling();
            return new UiDragGhost(root, rect, pointerOffset);
        }

        // The camera that turns a pointer event's position into a point of the root's canvas:
        // none for an overlay canvas.
        public static Camera EventCamera(RectTransform root, PointerEventData eventData)
        {
            var canvas = root != null ? root.GetComponentInParent<Canvas>() : null;
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : eventData?.pressEventCamera;
        }

        public void MoveTo(Vector2 screenPosition, Camera eventCamera)
        {
            if (Rect == null
                || root == null
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screenPosition, eventCamera, out var localPoint))
            {
                return;
            }

            Rect.anchoredPosition = localPoint + pointerOffset;
        }

        public void Destroy()
        {
            if (Rect == null)
            {
                return;
            }

            var ghostObject = Rect.gameObject;
            Rect = null;
            if (Application.isPlaying)
            {
                Object.Destroy(ghostObject);
            }
            else
            {
                Object.DestroyImmediate(ghostObject);
            }
        }
    }
}
