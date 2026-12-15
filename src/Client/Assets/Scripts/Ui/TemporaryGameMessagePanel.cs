using Mmorpg.Client.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // Temporary presentation of game messages, such as Examine descriptions, in the bottom
    // left corner above the chat window. Each message fades out after a while and the
    // panel never takes a click.
    [DisallowMultipleComponent]
    public sealed class TemporaryGameMessagePanel : MonoBehaviour
    {
        public const float VisibleSeconds = 12f;
        public const float FadeSeconds = 2f;

        // The name of the panel that holds the lines.
        public const string PanelName = "GameMessages";
        public const float Left = 18f;
        public const float MaximumWidth = 620f;
        public const float ColumnGap = 12f;

        // The narrowest the panel gets, on a canvas narrower than any supported screen gives.
        public const float MinimumWidth = 240f;

        private const int VisibleMessages = 5;

        private readonly TextMeshProUGUI[] lines = new TextMeshProUGUI[VisibleMessages];
        private GameMessageLog messages;
        private RectTransform panel;
        private float placedForWidth = -1f;
        private bool dirty = true;

        // The texts of the messages that are visible now, oldest first.
        public string[] VisibleTexts()
        {
            var count = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index] != null && lines[index].gameObject.activeSelf)
                {
                    count++;
                }
            }

            var texts = new string[count];
            var next = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index] != null && lines[index].gameObject.activeSelf)
                {
                    texts[next++] = lines[index].text;
                }
            }

            return texts;
        }

        // Called by the composition root before the component is activated.
        public void Initialize(GameMessageLog gameMessages)
        {
            messages = gameMessages;
        }

        // How visible a message of this age is, from 1 to 0.
        public static float Opacity(float ageSeconds)
        {
            if (ageSeconds <= VisibleSeconds)
            {
                return 1f;
            }

            return Mathf.Clamp01(1f - ((ageSeconds - VisibleSeconds) / FadeSeconds));
        }

        private void Start()
        {
            BuildUi();
            if (messages != null)
            {
                messages.Changed += OnMessagesChanged;
            }
        }

        private void OnDestroy()
        {
            if (messages != null)
            {
                messages.Changed -= OnMessagesChanged;
            }
        }

        private void OnMessagesChanged()
        {
            dirty = true;
        }

        private void Update()
        {
            if (messages == null || panel == null)
            {
                return;
            }

            var canvasWidth = ((RectTransform)panel.parent).rect.width;
            if (!Mathf.Approximately(canvasWidth, placedForWidth))
            {
                placedForWidth = canvasWidth;
                Place(panel);
            }

            var all = messages.Messages;
            var first = Mathf.Max(0, all.Count - VisibleMessages);
            var now = Time.unscaledTime;
            for (var index = 0; index < lines.Length; index++)
            {
                var messageIndex = first + index;
                var line = lines[index];
                if (messageIndex >= all.Count)
                {
                    SetActive(line, false);
                    continue;
                }

                var message = all[messageIndex];
                var opacity = Opacity(now - message.Time);
                SetActive(line, opacity > 0f);
                if (dirty)
                {
                    line.text = message.Text;
                }

                var color = line.color;
                if (!Mathf.Approximately(color.a, opacity))
                {
                    color.a = opacity;
                    line.color = color;
                }
            }

            dirty = false;
        }

        private static void SetActive(TextMeshProUGUI line, bool active)
        {
            if (line.gameObject.activeSelf != active)
            {
                line.gameObject.SetActive(active);
            }
        }

        // The panel stands in the bottom left corner above chat and the ability bar,
        // which reach this far left on a narrow screen, and grows upward with its lines. It is
        // MaximumWidth wide where the canvas has room and narrower where it would reach the
        // centred column of the interaction panel, which stands at the same height. The width
        // follows the canvas, whose width the parent has.
        internal static void Place(RectTransform panel)
        {
            var canvasWidth = panel.parent is RectTransform parent ? parent.rect.width : 0f;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.zero;
            panel.pivot = Vector2.zero;
            panel.anchoredPosition = new Vector2(Left, CombatHud.ReservedBottom + ChatHud.Height + ColumnGap);
            panel.sizeDelta = new Vector2(Width(canvasWidth), panel.sizeDelta.y);
        }

        // The width that keeps ColumnGap clear of the centred interaction column.
        internal static float Width(float canvasWidth)
        {
            var room = (canvasWidth * 0.5f) - (TemporaryWorldInteractionPanel.PanelWidth * 0.5f) - ColumnGap - Left;
            return Mathf.Clamp(room, MinimumWidth, MaximumWidth);
        }

        private void BuildUi()
        {
            var canvasObject = UiCanvas.Create(transform, "TemporaryGameMessageCanvas", UiLayer.GameMessages, false).gameObject;

            var panelObject = TemporaryUiKit.CreateUiObject(PanelName, canvasObject.transform);
            panel = panelObject.GetComponent<RectTransform>();
            Place(panel);
            var layout = panelObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 2f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.LowerLeft;
            panelObject.AddComponent<ContentSizeFitter>().verticalFit =
                ContentSizeFitter.FitMode.PreferredSize;
            for (var index = 0; index < lines.Length; index++)
            {
                var line = TemporaryUiKit.CreateLabel(
                    panel,
                    string.Empty,
                    16,
                    FontStyles.Normal,
                    TemporaryUiKit.TextPrimary,
                    22f);
                line.richText = false;
                var shadow = line.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
                shadow.effectDistance = new Vector2(1.5f, -1.5f);
                line.gameObject.SetActive(false);
                lines[index] = line;
            }
        }
    }
}
