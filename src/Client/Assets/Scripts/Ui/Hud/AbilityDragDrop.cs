using System;
using Mmorpg.Client.Combat;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Mmorpg.Client.Ui
{
    // How a slot of a bar shows a dragged ability or slot: not at all, as a slot that takes the
    // drop, or as the slot under the pointer that takes it.
    public enum AbilityDropHighlight
    {
        None,
        Target,
        Hovered
    }

    // What a drag of the bars carries: the id a slot names, an ability or an item definition, the
    // bar it belongs to, and the slot of that bar it left, or none for a row of the Abilities
    // window, which drags an ability.
    public readonly struct AbilityDragPayload
    {
        public const int FromWindow = -1;

        public AbilityDragPayload(string id, int sourceSlotIndex, SlotBarKind bar = SlotBarKind.Ability)
        {
            Id = id;
            SourceSlotIndex = sourceSlotIndex;
            Bar = bar;
        }

        // The ability, or for the action bar the item definition.
        public string Id { get; }

        // The zero-based slot of the bar the id left, or FromWindow.
        public int SourceSlotIndex { get; }

        // The bar the id belongs to: only that bar takes it.
        public SlotBarKind Bar { get; }

        public bool IsFromBar
        {
            get { return SourceSlotIndex >= 0; }
        }

        public static AbilityDragPayload ForWindowRow(string abilityId)
        {
            return new AbilityDragPayload(abilityId, FromWindow);
        }

        public static AbilityDragPayload ForBarSlot(int slotIndex, string abilityId)
        {
            return new AbilityDragPayload(abilityId, slotIndex);
        }

        public static AbilityDragPayload ForActionBarSlot(int slotIndex, string definitionId)
        {
            return new AbilityDragPayload(definitionId, slotIndex, SlotBarKind.Action);
        }
    }

    // What one drop on a bar asks the worker to store: the whole bar after it, since a change
    // carries the whole bar, or nothing when it changes nothing. An ability from the window goes
    // into the slot of the ability bar it lands on and replaces what was there, a bar slot
    // dropped on another of its bar trades places with it, and a bar slot dropped anywhere that
    // is not a slot empties. A payload of the other bar, such as an ability on the action bar or
    // an action bar slot on the ability bar, plans nothing. The bar the worker sent last decides,
    // not the one drawn when the drag began, and a slot whose id changed since the drag picked it
    // up plans nothing.
    public static class AbilityBarDrop
    {
        // A drop beside every slot of the bar.
        public const int Outside = -1;

        public static bool TryPlan<TBar>(TBar bar, AbilityDragPayload payload, int targetSlotIndex, out TBar changed)
            where TBar : SlotBar<TBar>, new()
        {
            changed = null;
            if (bar == null
                || payload.Bar != bar.Kind
                || targetSlotIndex >= SlotBar<TBar>.SlotCount
                || payload.SourceSlotIndex >= SlotBar<TBar>.SlotCount)
            {
                return false;
            }

            if (payload.IsFromBar && !string.Equals(bar[payload.SourceSlotIndex], payload.Id, StringComparison.Ordinal))
            {
                return false;
            }

            if (payload.IsFromBar)
            {
                changed = targetSlotIndex < 0
                    ? bar.With(payload.SourceSlotIndex, null)
                    : bar.Swapped(payload.SourceSlotIndex, targetSlotIndex);
            }
            else if (targetSlotIndex >= 0 && !string.IsNullOrEmpty(payload.Id))
            {
                changed = bar.With(targetSlotIndex, payload.Id);
            }

            if (changed == null || changed.HasSameSlots(bar))
            {
                changed = null;
                return false;
            }

            return true;
        }
    }

    // Tells what a drag would carry from a source and how its tile looks, or false when the
    // source cannot be dragged now, such as an empty slot or a bar slot while the Abilities window
    // is closed. The tile shows the icon, or without one the initials on the color.
    public delegate bool AbilityDragDescriber(out AbilityDragPayload payload, out string initials, out Color color, out Sprite icon);

    // The ability the player drags between the Abilities window and the ability bar, or the slot
    // of the action bar the player drags along that bar, with the left button held; both bars
    // share the one drag, so one runs at a time. A tile of what is dragged follows the pointer
    // over every window and tooltip; Escape, a right click, or the end of its source cancels the
    // drag. While a drag runs, in the frame it
    // ended, and until the right button that cancelled it is released, the pointer belongs to
    // the drag, so that right click never opens the world menu or clicks a slot of a window, and
    // the release beside the bar never walks.
    [DisallowMultipleComponent]
    public sealed class AbilityDragCoordinator : MonoBehaviour
    {
        public const string GhostName = "AbilityDragGhost";

        // The tile trails below and right of the pointer so the slot under it stays visible.
        private static readonly Vector2 GhostPointerOffset = new Vector2(16f, -16f);

        private UiTheme theme;
        private Func<RectTransform> ghostRoot;
        private RectTransform shownRoot;
        private UiDragGhost ghost;
        private int endedFrame = -1;
        private bool heldUntilRightRelease;

        public event Action<AbilityDragPayload> DragStarted;

        // The drag ended: dropped on a slot, dropped elsewhere, or cancelled.
        public event Action DragEnded;

        public bool IsDragging { get; private set; }

        public AbilityDragPayload ActivePayload { get; private set; }

        // Counts the drags, so a source knows whether the running drag is still its own.
        public int DragNumber { get; private set; }

        public bool CapturesPointer
        {
            get { return IsDragging || heldUntilRightRelease || Time.frameCount <= endedFrame; }
        }

        // The dragged tile, or null without a drag.
        public RectTransform GhostRect
        {
            get { return ghost != null ? ghost.Rect : null; }
        }

        // The root is where the tile draws: a canvas over every window, asked for at the start of
        // each drag, since it may be built after the coordinator.
        public void Configure(UiTheme dragTheme, Func<RectTransform> root)
        {
            theme = dragTheme;
            ghostRoot = root;
        }

        // Starts a drag with a tile of the ability's initials on its color, the size of its
        // source in canvas units. Only one drag runs at a time.
        public bool TryBegin(AbilityDragPayload payload, string initials, Color color, float size, PointerEventData eventData)
        {
            return TryBegin(payload, initials, color, null, size, eventData);
        }

        // Starts a drag with a tile of the icon, such as an item's, or without one of the
        // initials on the color.
        public bool TryBegin(AbilityDragPayload payload, string initials, Color color, Sprite icon, float size, PointerEventData eventData)
        {
            if (IsDragging || string.IsNullOrEmpty(payload.Id))
            {
                return false;
            }

            IsDragging = true;
            ActivePayload = payload;
            DragNumber++;
            shownRoot = ghostRoot?.Invoke();
            ghost = theme != null ? UiDragGhost.Create(shownRoot, GhostName, new Vector2(size, size), GhostPointerOffset) : null;
            if (ghost != null)
            {
                var tile = AbilityTile.Create(theme, ghost.Rect, 1f, false);
                if (icon != null)
                {
                    tile.ShowIcon(icon);
                }
                else
                {
                    tile.Show(initials ?? string.Empty, color, theme.TextColor);
                }
            }

            Move(eventData);
            DragStarted?.Invoke(payload);
            return true;
        }

        public void Move(PointerEventData eventData)
        {
            if (IsDragging && ghost != null && eventData != null)
            {
                // Drawn last on its canvas, over a tooltip that showed after it.
                if (ghost.Rect.GetSiblingIndex() != ghost.Rect.parent.childCount - 1)
                {
                    ghost.Rect.SetAsLastSibling();
                }

                ghost.MoveTo(eventData.position, UiDragGhost.EventCamera(shownRoot, eventData));
            }
        }

        // Ends the running drag, whether a slot took it, it fell beside the bar, or the player
        // cancelled it.
        public void End()
        {
            if (!IsDragging)
            {
                return;
            }

            IsDragging = false;
            ActivePayload = default(AbilityDragPayload);
            endedFrame = Time.frameCount;
            ghost?.Destroy();
            ghost = null;
            shownRoot = null;
            DragEnded?.Invoke();
        }

        // Escape and a right click put the ability back where it came from: nothing changes.
        public void Cancel()
        {
            End();
        }

        // A right click cancels the drag and keeps the pointer until the button is released, so
        // its click reaches nothing under the pointer.
        public void CancelByRightClick()
        {
            if (!IsDragging)
            {
                return;
            }

            heldUntilRightRelease = true;
            End();
        }

        // The right button that cancelled the drag is up; the pointer stays held through the
        // frame of its release.
        public void ReleaseRightButton()
        {
            if (heldUntilRightRelease)
            {
                heldUntilRightRelease = false;
                endedFrame = Time.frameCount;
            }
        }

        private void Update()
        {
            var mouse = Mouse.current;
            if (mouse == null)
            {
                return;
            }

            if (IsDragging && mouse.rightButton.wasPressedThisFrame)
            {
                CancelByRightClick();
            }
            else if (heldUntilRightRelease && !mouse.rightButton.isPressed)
            {
                ReleaseRightButton();
            }
        }

        // A disabled coordinator sees no release, so it lets go of the pointer at once.
        private void OnDisable()
        {
            Cancel();
            heldUntilRightRelease = false;
        }
    }

    // Starts a drag of an ability from a tile of the Abilities window or a slot of the bar. A press
    // that the source cannot drag, such as on a bar slot while the window is closed, is left to
    // the click as it was, and a release that ends a drag never also clicks.
    [DisallowMultipleComponent]
    public sealed class AbilityDragSource : MonoBehaviour,
        IInitializePotentialDragHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
    {
        // The source fades while its ability is picked up, as an inventory slot does, and shows
        // fully again as soon as the drag ends for any reason, also while the button is held.
        public const float DraggedAlpha = InventoryDragSource.DraggedAlpha;

        private AbilityDragCoordinator coordinator;
        private AbilityDragDescriber describe;
        private Action<AbilityDragPayload> droppedOutside;
        private CanvasGroup canvasGroup;
        private int dragNumber = -1;

        // Whether the running drag started here.
        public bool IsDragging
        {
            get { return coordinator != null && coordinator.IsDragging && coordinator.DragNumber == dragNumber; }
        }

        // outside runs when the drag ends on no slot of the bar.
        public void Configure(
            AbilityDragCoordinator dragCoordinator,
            AbilityDragDescriber describer,
            Action<AbilityDragPayload> outside)
        {
            if (coordinator != null)
            {
                coordinator.DragEnded -= OnDragEnded;
            }

            coordinator = dragCoordinator;
            if (coordinator != null)
            {
                coordinator.DragEnded += OnDragEnded;
            }

            describe = describer;
            droppedOutside = outside;
            // The Editor's GetComponent returns a fake null object instead of null, which ??
            // treats as a component.
            if (!TryGetComponent(out canvasGroup))
            {
                canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }
        }

        // Whether a drag could start here now.
        public bool CanDrag
        {
            get { return coordinator != null && describe != null && describe(out _, out _, out _, out _); }
        }

        // Only the left button drags, and only what the source can drag now; any other press has
        // no drag at all, so its release clicks exactly as without a drag source.
        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !CanDrag)
            {
                eventData.pointerDrag = null;
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData == null
                || eventData.button != PointerEventData.InputButton.Left
                || coordinator == null
                || describe == null
                || !describe(out var payload, out var initials, out var color, out var icon)
                || !coordinator.TryBegin(payload, initials, color, icon, ((RectTransform)transform).rect.width, eventData))
            {
                return;
            }

            dragNumber = coordinator.DragNumber;
            if (canvasGroup != null)
            {
                canvasGroup.alpha = DraggedAlpha;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (IsDragging)
            {
                coordinator.Move(eventData);
            }
        }

        // A drop on a slot ends the drag before this runs. The event system reports a release
        // over the slot the drag began on as a click instead of a drop, so a drag still running
        // here gives itself to the slot under the pointer, and only beside every slot does it
        // fall outside.
        public void OnEndDrag(PointerEventData eventData)
        {
            var owned = IsDragging;
            RestoreSource();
            if (!owned)
            {
                return;
            }

            var over = eventData != null ? eventData.pointerCurrentRaycast.gameObject : null;
            var target = over != null ? over.GetComponentInParent<AbilityDropTarget>(true) : null;
            if (target != null)
            {
                target.Take();
                return;
            }

            var payload = coordinator.ActivePayload;
            coordinator.End();
            droppedOutside?.Invoke(payload);
        }

        private void OnDisable()
        {
            var owned = IsDragging;
            RestoreSource();
            if (owned)
            {
                coordinator.Cancel();
            }
        }

        private void OnDestroy()
        {
            if (coordinator != null)
            {
                coordinator.DragEnded -= OnDragEnded;
            }
        }

        // A cancel, such as Escape, a right click, the window closing, or a stored bar that
        // changed the slot, ends the drag before the button is released.
        private void OnDragEnded()
        {
            if (dragNumber >= 0 && coordinator != null && coordinator.DragNumber == dragNumber)
            {
                RestoreSource();
            }
        }

        private void RestoreSource()
        {
            dragNumber = -1;
            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1f;
            }
        }
    }

    // A slot of a bar that takes a dragged ability or slot. It tells its owner when the pointer enters
    // or leaves it, so the slot under the pointer shows the stronger highlight, and hands every
    // drop to its owner, which decides what the drop changes.
    [DisallowMultipleComponent]
    public sealed class AbilityDropTarget : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IDropHandler
    {
        private AbilityDragCoordinator coordinator;
        private Action<int, AbilityDragPayload> dropped;
        private Action<int> hoverChanged;

        public int SlotIndex { get; private set; }

        public bool IsHovered { get; private set; }

        public void Configure(
            AbilityDragCoordinator dragCoordinator,
            int slotIndex,
            Action<int, AbilityDragPayload> drop,
            Action<int> hover)
        {
            coordinator = dragCoordinator;
            SlotIndex = slotIndex;
            dropped = drop;
            hoverChanged = hover;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            IsHovered = true;
            hoverChanged?.Invoke(SlotIndex);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            IsHovered = false;
            hoverChanged?.Invoke(SlotIndex);
        }

        public void OnDrop(PointerEventData eventData)
        {
            Take();
        }

        // Ends the running drag on this slot and hands its payload to the owner.
        public void Take()
        {
            if (coordinator == null || !coordinator.IsDragging)
            {
                return;
            }

            var payload = coordinator.ActivePayload;
            coordinator.End();
            dropped?.Invoke(SlotIndex, payload);
        }

        private void OnDisable()
        {
            if (IsHovered)
            {
                IsHovered = false;
                hoverChanged?.Invoke(SlotIndex);
            }
        }
    }
}
