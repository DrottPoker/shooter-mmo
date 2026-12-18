using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The bootstrap keeps this canvas across the switch from character selection to the World.
    public sealed class ShardLoadingScreen : MonoBehaviour
    {
        private TemporaryEntryScreen screen;
        private TextMeshProUGUI status;
        private RectTransform fill;
        private bool downloading;

        public bool IsVisible => screen != null;

        public void Show(UiPanelStyle panels, string shard, string message)
        {
            if (IsVisible)
            {
                return;
            }

            screen = TemporaryEntryScreen.Create(transform, "ShardLoading", panels, UiLayer.ShardLoading);
            var theme = panels.Theme;
            var shade = UiFactory.Surface(UiFactory.Create("Shade", screen.Root).gameObject, null,
                Color.clear, new Color(0.02f, 0.035f, 0.06f, 0.35f));
            UiFactory.Fill(shade.rectTransform);

            var panel = screen.AddEntryPanel(screen.Root, "Destination", shard, 680f);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.28f);
            panel.GetComponent<VerticalLayoutGroup>().spacing = 16f;
            var heading = panel.Find("Heading").GetComponent<TextMeshProUGUI>();
            heading.richText = false;
            heading.enableAutoSizing = true;
            heading.fontSizeMin = 22f;
            heading.fontSizeMax = 36f;
            heading.overflowMode = TextOverflowModes.Ellipsis;

            status = screen.AddText(panel, message, 26, panels.TextPrimary);
            status.alignment = TextAlignmentOptions.Center;
            status.richText = false;
            var track = UiFactory.Surface(UiFactory.Create("Track", panel).gameObject, null,
                Color.clear, panels.InputColor, false);
            UiFactory.Layout(track, preferredHeight: 7f);
            fill = UiFactory.Surface(UiFactory.Create("Progress", track.transform).gameObject, null,
                Color.clear, theme != null ? theme.GoldTextColor : panels.AccentColor, false).rectTransform;
            SetStage(message);
        }

        // Move the highlight while waiting for a response. Only downloads have a byte total.
        public void SetStage(string message)
        {
            status.text = message;
            downloading = false;
            Animate();
        }

        public void SetDownload(string message, long done, long total)
        {
            status.text = message;
            downloading = total > 0;
            if (downloading)
            {
                UiFactory.Stretch(fill, Vector2.zero, new Vector2(Mathf.Clamp01((float)done / total), 1f),
                    Vector2.zero, Vector2.zero);
            }
        }

        private void Update()
        {
            if (IsVisible && !downloading)
            {
                Animate();
            }
        }

        private void Animate()
        {
            var left = 0.4f * (1f + Mathf.Sin(Time.unscaledTime * 2.8f));
            UiFactory.Stretch(fill, new Vector2(left, 0f), new Vector2(left + 0.2f, 1f), Vector2.zero, Vector2.zero);
        }

        public void Close()
        {
            if (IsVisible)
            {
                screen.Root.gameObject.SetActive(false);
                screen.Destroy();
                screen = null;
                status = null;
                fill = null;
            }
        }
    }
}
