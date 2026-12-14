using System;
using Mmorpg.Client.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // One square slot of a bar of the HUD, which the ability bar and the action bar share: its
    // frame, the icon of what it holds, the key in its corner, and the look of its state, as
    // AbilityBarPresentation decides it. An ability shows its placeholder icon, its initials on
    // the color of its combat style; an item shows its own icon, or its initials when it has
    // none, and its carried count in the bottom right corner. A cooldown darkens the icon under a
    // sweeping wedge and shows its seconds large in place of the initials, the global cooldown
    // sweeps without them, missing mana dims the icon behind a bright blue edge, a target out of
    // reach dims it behind a bright red edge, an unavailable ability or an item the character
    // does not carry turns grey and dark, and an empty slot is its frame alone. A use flashes the
    // icon under the seconds and the key. While the character casts the slot's ability, a gold
    // border marks it over its state. The frame takes the pointer: a left click presses the slot,
    // and a hover with a mouse asks for its tooltip. While a slot of a bar is dragged, a slot that
    // takes it glows, and the slot under the pointer shows the drop highlight too; a dragged item
    // of the inventory colors the item drop highlight of the slot under the pointer.
    [DisallowMultipleComponent]
    public sealed class HudSlotView : MonoBehaviour,
        IPointerClickHandler,
        IPointerEnterHandler,
        IPointerExitHandler
    {
        // The edge and the dark line inside it, and the sizes of the key, the seconds, and the
        // count, in canvas units, chosen to read at 1024x768.
        public const float EdgeWidth = 3f;
        public const float EdgeInnerWidth = 1f;
        public const float KeySize = 20f;
        public const float SecondsSize = 26f;
        public const float CountSize = 20f;

        public const string DropGlowName = "DropGlow";
        public const string DropHoverName = "DropHover";
        public const string ItemDropHighlightName = "ItemDropHighlight";

        // The initials and the seconds sit below this fraction of the slot, clear of the key.
        private const float TextTop = 0.8f;

        // A slot that shows a count, an item's, keeps the band below CountTop for the count and
        // draws the seconds above it up to the top edge, right of SecondsLeftOverCount and
        // aligned right like the count, so the seconds touch neither the count nor a two-letter
        // key such as S0 in the top left corner. The bands are shares of the slot, so they hold
        // at every slot size.
        internal const float CountTop = 0.43f;
        internal const float SecondsBottomOverCount = 0.47f;
        internal const float SecondsLeftOverCount = 0.6f;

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
        private Image itemDropHighlight;
        private TextMeshProUGUI keyLabel;
        private TextMeshProUGUI count;
        private Color textColor;
        private Color tileColor;
        private bool hasContent;
        private int shownCount = -1;
        private AbilitySlotStatus shownStatus = (AbilitySlotStatus)(-1);
        private float shownFraction = -1f;
        private string shownSeconds;
        private int wholeSeconds = -1;
        private string wholeSecondsText = string.Empty;
        private float flashStartedAt = float.NegativeInfinity;
        private float shownFlash = -1f;

        public event Action<int> Clicked;

        public event Action<HudSlotView> HoverStarted;

        public event Action<HudSlotView> HoverEnded;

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

        // The carried count the slot shows, or empty when it shows none.
        public string CountText
        {
            get { return count.gameObject.activeSelf ? count.text : string.Empty; }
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

        // The icon of the item the slot shows, or null.
        public Sprite IconSprite
        {
            get { return icon.sprite; }
        }

        public bool IsDimmed
        {
            get { return hasContent && AbilityBarPresentation.IsDimmed(shownStatus); }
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

        // The texts of the seconds and the count, which the layout tests measure.
        internal TextMeshProUGUI SecondsLabel
        {
            get { return seconds; }
        }

        internal TextMeshProUGUI CountLabel
        {
            get { return count; }
        }

        // The highlight that an inventory drop target colors while an item is dragged over the
        // slot; disabled otherwise.
        internal Image ItemDropHighlight
        {
            get { return itemDropHighlight; }
        }

        // The sweep fills by its sprite, so the bar hands every slot one plain white sprite.
        public static HudSlotView Create(UiTheme theme, Transform parent, string objectName, int slotIndex, string key, Sprite sweepSprite)
        {
            var root = UiFactory.Create(objectName, parent);
            root.anchorMin = new Vector2(0f, 0.5f);
            root.anchorMax = new Vector2(0f, 0.5f);
            root.pivot = new Vector2(0f, 0.5f);
            var view = root.gameObject.AddComponent<HudSlotView>();
            view.SlotIndex = slotIndex;
            view.textColor = theme.TextColor;

            // Back to front: the frame, which is the slot's only raycast target, the icon with its
            // initials, the sweep, the flash, the edge, the cast mark, the drop highlights, then
            // the seconds, the key, and the count, which nothing hides.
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

            // While a slot of a bar is dragged, a slot that takes the drop glows as an equipment
            // slot does for a dragged item, and the slot under the pointer shows the drop
            // highlight over the glow as well.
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

            // An inventory slot's drop target colors it green or red and turns it on and off.
            view.itemDropHighlight = UiFactory.Image(root, ItemDropHighlightName, theme.SlotHighlight, theme.DropValidColor);
            UiFactory.Fill(view.itemDropHighlight.rectTransform);
            view.itemDropHighlight.enabled = false;

            view.seconds = UiFactory.Text(root, "Seconds", theme.BodyFont, SecondsSize, theme.QuantityColor, TextAlignmentOptions.Center);
            view.seconds.fontStyle = FontStyles.Bold;
            view.seconds.enableAutoSizing = true;
            view.seconds.fontSizeMin = 12f;
            view.seconds.fontSizeMax = SecondsSize;
            view.LaySecondsOut(false);
            HudText.Strong(view.seconds);
            view.seconds.gameObject.SetActive(false);

            view.keyLabel = UiFactory.Text(root, "Key", theme.BodyFont, KeySize, theme.QuantityColor, TextAlignmentOptions.TopLeft, key);
            view.keyLabel.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(view.keyLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.7f, 1f), new Vector2(EdgeWidth + 2f, 0f), new Vector2(0f, -EdgeWidth));
            HudText.Strong(view.keyLabel);

            view.count = UiFactory.Text(root, "Count", theme.BodyFont, CountSize, theme.QuantityColor, TextAlignmentOptions.BottomRight);
            view.count.fontStyle = FontStyles.Bold;
            UiFactory.Stretch(view.count.rectTransform, new Vector2(0.3f, 0f), new Vector2(1f, CountTop), new Vector2(0f, EdgeWidth), new Vector2(-(EdgeWidth + 2f), 0f));
            HudText.Strong(view.count);
            view.count.gameObject.SetActive(false);

            view.SetAbility(null, default(Color));
            return view;
        }

        // The ability's placeholder icon, or none for an empty slot.
        public void SetAbility(string abilityInitials, Color color)
        {
            hasContent = abilityInitials != null;
            icon.sprite = null;
            icon.preserveAspect = false;
            ShowContent(abilityInitials, color);
        }

        // An item's own icon, or its initials on the plain tile color when it has none; or none
        // for an empty slot, without an item or initials. The count stays as it was.
        public void SetItem(Sprite itemIcon, string itemInitials)
        {
            hasContent = itemIcon != null || itemInitials != null;
            icon.sprite = itemIcon;
            icon.preserveAspect = itemIcon != null;
            ShowContent(
                itemIcon != null ? string.Empty : itemInitials,
                itemIcon != null ? Color.white : AbilityBarPresentation.OtherColor);
        }

        // The carried count in the bottom right corner, or none for a negative count. The text
        // changes only when the count does.
        public void SetCount(int carried)
        {
            if (carried == shownCount)
            {
                return;
            }

            if ((carried >= 0) != (shownCount >= 0))
            {
                LaySecondsOut(carried >= 0);
            }

            shownCount = carried;
            SetActive(count.gameObject, carried >= 0);
            if (carried >= 0)
            {
                count.text = AbilityBarPresentation.CountText(carried);
            }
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

        // Shows whether the slot takes the dragged slot, and whether it is the one under the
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

        private void ShowContent(string shownInitials, Color color)
        {
            tileColor = color;
            icon.gameObject.SetActive(hasContent);
            initials.text = shownInitials ?? string.Empty;
            shownStatus = (AbilitySlotStatus)(-1);
            ApplyState(AbilitySlotState.Of(hasContent ? AbilitySlotStatus.Ready : AbilitySlotStatus.Empty));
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

        // The seconds fill the slot below the key, centred, or beside a count the right of the
        // band above it.
        private void LaySecondsOut(bool aboveCount)
        {
            if (aboveCount)
            {
                UiFactory.Stretch(
                    seconds.rectTransform,
                    new Vector2(SecondsLeftOverCount, SecondsBottomOverCount),
                    Vector2.one,
                    Vector2.zero,
                    new Vector2(-(EdgeWidth + 2f), -EdgeWidth));
                seconds.alignment = TextAlignmentOptions.Right;
                return;
            }

            UiFactory.Stretch(seconds.rectTransform, Vector2.zero, new Vector2(1f, TextTop), new Vector2(EdgeWidth, EdgeWidth), new Vector2(-EdgeWidth, 0f));
            seconds.alignment = TextAlignmentOptions.Center;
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
