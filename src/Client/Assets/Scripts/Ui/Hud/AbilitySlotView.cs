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
    // in its corner, and the look of its state, as AbilityBarPresentation decides it. A cooldown
    // darkens the icon under a sweeping wedge and shows its seconds large in place of the
    // initials, the global cooldown sweeps without them, missing mana dims the icon behind a
    // bright blue edge, a target out of reach dims it behind a bright red edge, an unavailable
    // ability turns grey and dark, and an empty slot is its frame alone. A use flashes the icon
    // under the seconds and the key. While the character casts the slot's ability, a gold border
    // marks it over its state. The frame takes the pointer: a left click presses the slot,
    // and a hover with a mouse asks for its tooltip. While an ability is dragged, a slot that takes
    // it glows, and the slot under the pointer shows the drop highlight too.
    [DisallowMultipleComponent]
    public sealed class AbilitySlotView : MonoBehaviour,
        IPointerClickHandler,
        IPointerEnterHandler,
        IPointerExitHandler
    {
        // The edge and the dark line inside it, and the sizes of the key and the seconds, in
        // canvas units, chosen to read at 1024x768.
        public const float EdgeWidth = 3f;
        public const float EdgeInnerWidth = 1f;
        public const float KeySize = 20f;
        public const float SecondsSize = 26f;

        public const string DropGlowName = "DropGlow";
        public const string DropHoverName = "DropHover";

        // The initials and the seconds sit below this fraction of the slot, clear of the key.
        private const float TextTop = 0.8f;

        private Image frame;
        private HudEdge edge;
        private HudEdge castMark;
        private Image icon;
        private TextMeshProUGUI initials;
        private Image sweep;
        private TextMeshProUGUI seconds;
        private Image flash;
        private Image dropGlow;
        private Image dropHover;
        private TextMeshProUGUI keyLabel;
        private Color textColor;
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

        public event Action<AbilitySlotView> HoverStarted;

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
            get { return edge.Color; }
        }

        public Color TileColor
        {
            get { return icon.color; }
        }

        public bool IsDimmed
        {
            get { return hasAbility && AbilityBarPresentation.IsDimmed(shownStatus); }
        }

        public bool AreInitialsVisible
        {
            get { return initials.gameObject.activeInHierarchy; }
        }

        public float KeyFontSize
        {
            get { return keyLabel.fontSize; }
        }

        public bool IsFlashing
        {
            get { return flash.gameObject.activeSelf; }
        }

        // Whether the slot is marked as the one whose ability the character casts.
        public bool IsCastMarked
        {
            get { return castMark.Color.a > 0f; }
        }

        public AbilityDropHighlight DropHighlight { get; private set; }

        // The sweep fills by its sprite, so the bar hands every slot one plain white sprite.
        public static AbilitySlotView Create(UiTheme theme, Transform parent, int slotIndex, Sprite sweepSprite)
        {
            var root = UiFactory.Create("AbilitySlot" + (slotIndex + 1), parent);
            root.anchorMin = new Vector2(0f, 0.5f);
            root.anchorMax = new Vector2(0f, 0.5f);
            root.pivot = new Vector2(0f, 0.5f);
            var view = root.gameObject.AddComponent<AbilitySlotView>();
            view.SlotIndex = slotIndex;
            view.textColor = theme.TextColor;

            // Back to front: the frame, which is the slot's only raycast target, the icon with its
            // initials, the sweep, the flash, the edge, the cast mark, the drop highlights, then
            // the seconds and the key, which nothing hides.
            var tile = AbilityTile.Create(theme, root, TextTop, true);
            view.frame = tile.Frame;
            view.icon = tile.Icon;
            view.initials = tile.Initials;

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

            view.flash = UiFactory.Create("Flash", root).gameObject.AddComponent<Image>();
            view.flash.raycastTarget = false;
            view.flash.color = AbilityBarPresentation.FlashColor;
            UiFactory.Fill(view.flash.rectTransform, theme.IconInset * 0.5f);
            view.flash.gameObject.SetActive(false);

            view.edge = HudEdge.Create(root, "Edge", EdgeWidth, EdgeInnerWidth);
            view.castMark = HudEdge.Create(root, "CastMark", EdgeWidth, EdgeInnerWidth);

            // While an ability is dragged, a slot that takes the drop glows as an equipment slot
            // does for a dragged item, and the slot under the pointer shows the drop highlight
            // over the glow as well.
            view.dropGlow = UiFactory.Image(root, DropGlowName, theme.SlotGlow != null ? theme.SlotGlow : theme.SlotHighlight, theme.DropTargetGlowColor);
            UiFactory.Fill(view.dropGlow.rectTransform);
            view.dropGlow.gameObject.AddComponent<UiPulse>().Configure(
                view.dropGlow,
                theme.DropTargetGlowColor,
                theme.DropTargetPulseSeconds,
                theme.DropTargetGlowFloor);
            view.dropGlow.gameObject.SetActive(false);
            view.dropHover = UiFactory.Image(root, DropHoverName, theme.SlotHighlight, theme.DropValidColor);
            UiFactory.Fill(view.dropHover.rectTransform);
            view.dropHover.gameObject.SetActive(false);

            view.seconds = UiFactory.Text(root, "Seconds", theme.BodyFont, SecondsSize, theme.QuantityColor, TextAlignmentOptions.Center);
            view.seconds.fontStyle = FontStyles.Bold;
            view.seconds.enableAutoSizing = true;
            view.seconds.fontSizeMin = 12f;
            view.seconds.fontSizeMax = SecondsSize;
            UiFactory.Stretch(view.seconds.rectTransform, Vector2.zero, new Vector2(1f, TextTop), new Vector2(EdgeWidth, EdgeWidth), new Vector2(-EdgeWidth, 0f));
            HudText.Strong(view.seconds);
            view.seconds.gameObject.SetActive(false);

            view.keyLabel = UiFactory.Text(root, "Key", theme.BodyFont, KeySize, theme.QuantityColor, TextAlignmentOptions.TopLeft, AbilityBar.KeyLabel(slotIndex));
            view.keyLabel.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(view.keyLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.6f, 1f), new Vector2(EdgeWidth + 2f, 0f), new Vector2(0f, -EdgeWidth));
            HudText.Strong(view.keyLabel);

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
                icon.color = AbilityBarPresentation.TileColor(state.Status, tileColor);
                SetActive(initials.gameObject, AbilityBarPresentation.ShowsInitials(state.Status));
                initials.color = AbilityBarPresentation.InitialsColor(state.Status, textColor);
                edge.SetColor(AbilityBarPresentation.EdgeColor(state.Status));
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

        // Marks the slot while the character casts its ability; changes nothing when it stays.
        public void SetCastMarked(bool marked)
        {
            castMark.SetColor(marked ? AbilityBarPresentation.CastingEdgeColor : Color.clear);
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

        // Shows whether the slot takes the dragged ability, and whether it is the one under the
        // pointer, or neither without a drag.
        public void SetDropHighlight(AbilityDropHighlight highlight)
        {
            DropHighlight = highlight;
            SetActive(dropGlow.gameObject, highlight != AbilityDropHighlight.None);
            SetActive(dropHover.gameObject, highlight == AbilityDropHighlight.Hovered);
        }

        // A press and release without a drag uses the slot. A release that ends a drag, which
        // the event system also reports as a click when it ends over the slot it began on,
        // never does.
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && !eventData.dragging)
            {
                Clicked?.Invoke(SlotIndex);
            }
        }

        // A touch has no hover, so it shows no tooltip.
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsTouch(eventData))
            {
                HoverStarted?.Invoke(this);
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
