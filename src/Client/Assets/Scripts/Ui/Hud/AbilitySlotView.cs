using System;
using Mmorpg.Client.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // One square slot of the ability bar: its frame, the placeholder icon of its ability, the key
    // in its corner, and the look of its state. A cooldown sweeps a dark wedge over the icon with
    // its seconds, the global cooldown sweeps without them, missing mana dims the icon behind a
    // blue edge, a target out of reach shows a red edge, an unavailable ability is dimmed, and an
    // empty slot is its frame alone. A use flashes the slot. The frame takes the pointer: a left
    // click presses the slot, and a hover with a mouse asks for its tooltip.
    [DisallowMultipleComponent]
    public sealed class AbilitySlotView : MonoBehaviour,
        IPointerClickHandler,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerMoveHandler
    {
        private const float EdgeWidth = 2f;

        private Image frame;
        private Outline edge;
        private Image icon;
        private TextMeshProUGUI initials;
        private Image sweep;
        private TextMeshProUGUI seconds;
        private Image flash;
        private TextMeshProUGUI keyLabel;
        private Color dangerColor;
        private Color tileColor;
        private bool hasAbility;
        private AbilitySlotStatus shownStatus = (AbilitySlotStatus)(-1);
        private float shownFraction = -1f;
        private string shownSeconds;
        private int wholeSeconds = -1;
        private string wholeSecondsText = string.Empty;
        private float flashStartedAt = float.NegativeInfinity;
        private float shownFlash = -1f;

        public event Action<int> Clicked;

        public event Action<AbilitySlotView, Vector2> HoverStarted;

        public event Action<AbilitySlotView, Vector2> HoverMoved;

        public event Action<AbilitySlotView> HoverEnded;

        public int SlotIndex { get; private set; }

        public RectTransform Rect
        {
            get { return (RectTransform)transform; }
        }

        public AbilitySlotStatus Status
        {
            get { return shownStatus; }
        }

        public string Initials
        {
            get { return initials.text; }
        }

        public string KeyLabel
        {
            get { return keyLabel.text; }
        }

        public string SecondsText
        {
            get { return seconds.gameObject.activeSelf ? seconds.text : string.Empty; }
        }

        public float SweepFraction
        {
            get { return sweep.gameObject.activeSelf ? sweep.fillAmount : 0f; }
        }

        public Color EdgeColor
        {
            get { return edge.enabled ? edge.effectColor : Color.clear; }
        }

        public bool IsDimmed
        {
            get { return icon.color.a < 1f; }
        }

        public bool IsFlashing
        {
            get { return flash.gameObject.activeSelf; }
        }

        // The sweep fills by its sprite, so the bar hands every slot one plain white sprite.
        public static AbilitySlotView Create(UiTheme theme, Transform parent, int slotIndex, Sprite sweepSprite)
        {
            var root = UiFactory.Create("AbilitySlot" + (slotIndex + 1), parent);
            root.anchorMin = new Vector2(0f, 0.5f);
            root.anchorMax = new Vector2(0f, 0.5f);
            root.pivot = new Vector2(0f, 0.5f);
            var view = root.gameObject.AddComponent<AbilitySlotView>();
            view.SlotIndex = slotIndex;
            view.dangerColor = theme.DangerColor;

            // The frame is the slot's only raycast target.
            view.frame = root.gameObject.AddComponent<Image>();
            UiFactory.SetSprite(view.frame, theme.SlotBackground, theme.SlotTint);
            if (theme.SlotBackground == null)
            {
                view.frame.color = new Color(0.05f, 0.06f, 0.07f, 0.9f);
            }

            view.frame.raycastTarget = true;
            view.edge = root.gameObject.AddComponent<Outline>();
            view.edge.effectDistance = new Vector2(EdgeWidth, -EdgeWidth);
            view.edge.useGraphicAlpha = false;
            view.edge.enabled = false;

            view.icon = UiFactory.Create("Icon", root).gameObject.AddComponent<Image>();
            view.icon.raycastTarget = false;
            UiFactory.Fill(view.icon.rectTransform, theme.IconInset * 0.5f);
            view.initials = UiFactory.Text(view.icon.rectTransform, "Initials", theme.TitleFont, theme.BodySize + 2f, theme.TextColor, TextAlignmentOptions.Center);
            view.initials.fontStyle = FontStyles.Bold;
            view.initials.enableAutoSizing = true;
            view.initials.fontSizeMin = 8f;
            view.initials.fontSizeMax = theme.BodySize + 2f;
            UiFactory.Fill(view.initials.rectTransform);

            view.sweep = UiFactory.Create("Sweep", root).gameObject.AddComponent<Image>();
            view.sweep.sprite = sweepSprite;
            view.sweep.raycastTarget = false;
            view.sweep.color = AbilityBarPresentation.SweepColor;
            view.sweep.type = Image.Type.Filled;
            view.sweep.fillMethod = Image.FillMethod.Radial360;
            view.sweep.fillOrigin = (int)Image.Origin360.Top;
            view.sweep.fillClockwise = false;
            UiFactory.Fill(view.sweep.rectTransform, theme.IconInset * 0.5f);
            view.sweep.gameObject.SetActive(false);

            view.seconds = UiFactory.Text(root, "Seconds", theme.BodyFont, theme.BodySize + 2f, theme.QuantityColor, TextAlignmentOptions.Center);
            view.seconds.fontStyle = FontStyles.Bold;
            view.seconds.enableAutoSizing = true;
            view.seconds.fontSizeMin = 8f;
            view.seconds.fontSizeMax = theme.BodySize + 2f;
            UiFactory.Fill(view.seconds.rectTransform);
            HudText.Outline(view.seconds);
            view.seconds.gameObject.SetActive(false);

            view.flash = UiFactory.Create("Flash", root).gameObject.AddComponent<Image>();
            view.flash.raycastTarget = false;
            view.flash.color = AbilityBarPresentation.FlashColor;
            UiFactory.Fill(view.flash.rectTransform);
            view.flash.gameObject.SetActive(false);

            view.keyLabel = UiFactory.Text(root, "Key", theme.BodyFont, theme.SmallSize, theme.TextColor, TextAlignmentOptions.TopLeft, AbilityBar.KeyLabel(slotIndex));
            view.keyLabel.enableAutoSizing = true;
            view.keyLabel.fontSizeMin = 7f;
            view.keyLabel.fontSizeMax = theme.SmallSize;
            UiFactory.Stretch(view.keyLabel.rectTransform, new Vector2(0f, 0.6f), new Vector2(0.5f, 1f), new Vector2(3f, 0f), new Vector2(0f, -1f));
            HudText.Outline(view.keyLabel);

            view.SetAbility(null, default(Color));
            return view;
        }

        // The ability's placeholder icon, or none for an empty slot.
        public void SetAbility(string abilityInitials, Color color)
        {
            hasAbility = abilityInitials != null;
            tileColor = color;
            icon.gameObject.SetActive(hasAbility);
            initials.text = abilityInitials ?? string.Empty;
            shownStatus = (AbilitySlotStatus)(-1);
            ApplyState(AbilitySlotState.Of(hasAbility ? AbilitySlotStatus.Ready : AbilitySlotStatus.Empty));
        }

        // Writes the look only where the state changed, so a slot that shows the same state
        // allocates nothing.
        public void ApplyState(AbilitySlotState state)
        {
            if (state.Status != shownStatus)
            {
                shownStatus = state.Status;
                var dimmed = AbilityBarPresentation.IsDimmed(state.Status);
                var color = tileColor;
                color.a = dimmed ? AbilityBarPresentation.DimmedAlpha : 1f;
                icon.color = color;
                var edgeColor = AbilityBarPresentation.EdgeColor(state.Status, dangerColor);
                edge.enabled = edgeColor.a > 0f;
                edge.effectColor = edgeColor;
                var sweeps = AbilityBarPresentation.Sweeps(state.Status);
                SetActive(sweep.gameObject, sweeps);
                shownFraction = -1f;
            }

            if (AbilityBarPresentation.Sweeps(state.Status) && !Mathf.Approximately(state.Fraction, shownFraction))
            {
                shownFraction = state.Fraction;
                sweep.fillAmount = state.Fraction;
            }

            var text = state.Status == AbilitySlotStatus.OnCooldown
                ? CooldownSecondsText(state.RemainingSeconds)
                : string.Empty;
            if (!ReferenceEquals(text, shownSeconds))
            {
                shownSeconds = text;
                seconds.text = text;
                SetActive(seconds.gameObject, text.Length > 0);
            }
        }

        public void Flash(float now)
        {
            flashStartedAt = now;
        }

        public void UpdateFlash(float now)
        {
            var alpha = AbilityBarPresentation.FlashAlpha(now - flashStartedAt);
            if (Mathf.Approximately(alpha, shownFlash))
            {
                return;
            }

            shownFlash = alpha;
            SetActive(flash.gameObject, alpha > 0f);
            var color = AbilityBarPresentation.FlashColor;
            color.a *= alpha;
            flash.color = color;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                Clicked?.Invoke(SlotIndex);
            }
        }

        // A touch has no hover, so it shows no tooltip.
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsTouch(eventData))
            {
                HoverStarted?.Invoke(this, eventData.position);
            }
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (!IsTouch(eventData))
            {
                HoverMoved?.Invoke(this, eventData.position);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            HoverEnded?.Invoke(this);
        }

        private void OnDisable()
        {
            HoverEnded?.Invoke(this);
        }

        // The tenths come from texts made once; a whole-second text is made only when its
        // second changes, so a running cooldown allocates at most once a second.
        private string CooldownSecondsText(float remainingSeconds)
        {
            if (remainingSeconds < AbilityBarPresentation.DecimalBelowSeconds)
            {
                return AbilityBarPresentation.CooldownText(remainingSeconds);
            }

            var whole = Mathf.CeilToInt(remainingSeconds);
            if (whole != wholeSeconds)
            {
                wholeSeconds = whole;
                wholeSecondsText = AbilityBarPresentation.CooldownText(remainingSeconds);
            }

            return wholeSecondsText;
        }

        private static bool IsTouch(PointerEventData eventData)
        {
            return eventData is ExtendedPointerEventData extended && extended.pointerType == UIPointerType.Touch;
        }

        private static void SetActive(GameObject target, bool active)
        {
            if (target.activeSelf != active)
            {
                target.SetActive(active);
            }
        }
    }
}
