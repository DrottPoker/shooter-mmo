using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // One short-lived bubble per visible speaker. Reuse the oldest in a crowd.
    internal sealed class SpeechBubbles
    {
        private readonly UiTheme theme;
        private readonly CombatantViewLocator views;
        private readonly RectTransform canvas;
        private readonly Bubble[] pool = new Bubble[8];

        public SpeechBubbles(UiTheme theme, CombatantViewLocator views, Canvas canvas)
        {
            this.theme = theme;
            this.views = views;
            this.canvas = (RectTransform)canvas.transform;
        }

        public void Show(RealtimeChatMessage message)
        {
            if (!views.TryGetView(message.SenderEntityId, out _))
            {
                return;
            }

            var index = 0;
            for (var i = 0; i < pool.Length; i++)
            {
                if (pool[i] == null || pool[i].Id == message.SenderEntityId)
                {
                    index = i;
                    break;
                }

                if (pool[i].Until < pool[index].Until)
                {
                    index = i;
                }
            }

            var bubble = pool[index] ??= new Bubble(theme, canvas);
            bubble.Id = message.SenderEntityId;
            bubble.Until = Time.unscaledTime + 6;
            bubble.Label.text = message.Text;
            var size = bubble.Label.GetPreferredValues(message.Text, 300f, Mathf.Infinity);
            bubble.Panel.sizeDelta = new Vector2(Mathf.Min(300f, Mathf.Ceil(size.x)) + 26f, Mathf.Ceil(size.y) + 16f);
        }

        public void Clear()
        {
            foreach (var bubble in pool)
            {
                bubble?.Hide();
            }
        }

        public void Update()
        {
            var camera = views.PlayerCamera;
            foreach (var bubble in pool)
            {
                if (bubble == null || bubble.Id == 0)
                {
                    continue;
                }

                if (camera == null || Time.unscaledTime >= bubble.Until || !views.TryGetView(bubble.Id, out var view))
                {
                    bubble.Hide();
                    continue;
                }

                var point = camera.WorldToScreenPoint(view.Top);
                var visible = point.z > 0 && camera.pixelRect.Contains(point);
                bubble.Panel.gameObject.SetActive(visible);
                if (visible && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, point, null, out var local))
                {
                    bubble.Panel.anchoredPosition = local + Vector2.up * 56;
                }
            }
        }

        private sealed class Bubble
        {
            public readonly RectTransform Panel;
            public readonly TMP_Text Label;
            public ulong Id;
            public float Until;

            public Bubble(UiTheme theme, RectTransform canvas)
            {
                Panel = UiFactory.Create("Speech", canvas);
                Panel.pivot = new Vector2(0.5f, 0);
                Panel.gameObject.AddComponent<Image>().color = theme.HudPlateColor;
                Label = UiFactory.BodyText(theme, Panel, "Say", 17, theme.TextColor, TextAlignmentOptions.Center);
                Label.richText = false;
                Label.parseCtrlCharacters = false;
                Label.textWrappingMode = TextWrappingModes.Normal;
                UiFactory.Fill(Label.rectTransform, 6);
            }

            public void Hide()
            {
                Panel.gameObject.SetActive(false);
                Label.text = string.Empty;
                Id = 0;
                Until = 0;
            }
        }
    }
}
