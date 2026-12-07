using Mmorpg.Client.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The black that covers the World while the local player changes place: one stretched black
    // image in the WorldCover layer, over the World, the nameplates, and the quest markers and
    // under the HUD, which stays readable. Its alpha follows PlaceTransitionPresenter every frame,
    // after the presenter decided; the canvas is inactive while the alpha is 0. It has no raycaster,
    // so it never takes a click; the presenter keeps the pointer from the World instead. The
    // bootstrap adds it to every World scene.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.ScreenAnchoredInterface)]
    public sealed class WorldCover : MonoBehaviour
    {
        public const string CanvasName = "WorldCoverCanvas";

        private PlaceTransitionPresenter presenter;
        private Canvas canvas;
        private Image image;

        // Whether the cover draws.
        public bool IsShown
        {
            get { return canvas != null && canvas.gameObject.activeSelf; }
        }

        // The alpha it draws with, 0 while it does not draw.
        public float Alpha
        {
            get { return IsShown ? image.color.a : 0f; }
        }

        public Canvas Canvas
        {
            get { return canvas; }
        }

        // Called by the composition root before the component is activated.
        public void Initialize(PlaceTransitionPresenter placePresenter)
        {
            presenter = placePresenter;
        }

        private void Awake()
        {
            Refresh();
        }

        private void LateUpdate()
        {
            Refresh();
        }

        // Draws the presenter's alpha; LateUpdate calls it every frame, and the first call builds
        // the canvas.
        public void Refresh()
        {
            if (canvas == null)
            {
                BuildUi();
            }

            var alpha = presenter != null ? Mathf.Clamp01(presenter.CoverAlpha) : 0f;
            var shown = alpha > 0f;
            if (canvas.gameObject.activeSelf != shown)
            {
                canvas.gameObject.SetActive(shown);
            }

            if (shown && image.color.a != alpha)
            {
                image.color = new Color(0f, 0f, 0f, alpha);
            }
        }

        private void BuildUi()
        {
            canvas = UiCanvas.Create(transform, CanvasName, UiLayer.WorldCover, false);
            var rect = UiFactory.Create("Black", canvas.transform);
            UiFactory.Fill(rect);
            image = rect.gameObject.AddComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            canvas.gameObject.SetActive(false);
        }
    }
}
