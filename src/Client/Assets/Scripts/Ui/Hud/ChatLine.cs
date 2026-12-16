using Mmorpg.GameProtocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Mmorpg.Client.Ui
{
    internal sealed class ChatLine : MonoBehaviour, IPointerClickHandler
    {
        private ChatHud owner;
        private RealtimeChatMessage message;
        private TMP_Text label;
        private float height;

        public float Bind(ChatHud hud, RealtimeChatMessage delivery, string channel, Color color, float bottom, float width)
        {
            owner = hud;
            if (label == null)
            {
                label = GetComponent<TMP_Text>();
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = label.rectTransform.pivot = Vector2.zero;
            }

            gameObject.SetActive(true);
            if (message != delivery || !Mathf.Approximately(width, label.rectTransform.sizeDelta.x))
            {
                message = delivery;
                label.color = color;
                label.text = "[" + channel + "] " + message.Name + "  ·  " + message.Text;
                height = Mathf.Ceil(label.GetPreferredValues(label.text, width, Mathf.Infinity).y) + 4f;
                label.rectTransform.sizeDelta = new Vector2(width, height);
            }

            label.rectTransform.anchoredPosition = new Vector2(0, bottom);
            return height;
        }

        public void Clear()
        {
            message = null;
            if (label != null)
            {
                label.text = string.Empty;
            }

            gameObject.SetActive(false);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Right)
            {
                owner.OpenMenu(message, eventData.position);
            }
        }
    }
}
