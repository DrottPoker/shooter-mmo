using System;
using Mmorpg.Client.Combat;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // What a slot of a bar shows now, for the tile that its drag carries: the id it names, and
    // the icon or the initials on their color.
    public delegate bool SlotBarTileDescriber(int slotIndex, out string id, out string initials, out Color color, out Sprite icon);

    // Stores a whole new bar, or says why it could not be sent.
    public delegate bool SlotBarChange<TBar>(TBar bar, out string error);

    // The drag and drop of a bar's slots, which the ability bar and the action bar share on the
    // one AbilityDragCoordinator. Every slot takes a dragged payload of its own bar: the ability
    // bar takes an ability from the Abilities window and its own slots, the action bar only its
    // own slots, since an item comes to it from the inventory's drag. A slot that names something
    // can be dragged itself only while rearranging is allowed, which a window allows while it is
    // open, so a fight never rearranges the bar by accident. While a payload of the bar is
    // dragged, every slot that takes it glows and the slot under the pointer shows the stronger
    // highlight; the slots of the other bar stay dark. One drop is one bar change, which
    // AbilityBarDrop plans from the bar the worker sent last; the slots show only what the worker
    // stores, so nothing changes until it sends the stored bar. While a change waits for its
    // answer, a drop is refused with the busy text on the message line.
    internal sealed class SlotBarDragDrop<TBar> : IDisposable
        where TBar : SlotBar<TBar>, new()
    {
        private readonly HudSlotBarView barView;
        private readonly AbilityDragCoordinator coordinator;
        private readonly SlotBarKind kind;
        private readonly Func<TBar> currentBar;
        private readonly SlotBarChange<TBar> change;
        private readonly Func<bool> isChangePending;
        private readonly string busyCode;
        private readonly string unavailableCode;
        private readonly TextCatalog texts;
        private readonly SlotBarTileDescriber describeSlot;
        private readonly Action<string> say;
        private readonly AbilityDropTarget[] targets = new AbilityDropTarget[SlotBar<TBar>.SlotCount];
        private bool canRearrange;

        // currentBar gives the bar the worker sent last, or null without a controller; change
        // asks the worker to store a bar; busyCode and unavailableCode name the refusals of a
        // change that was not sent; describeSlot tells what a slot shows now; and say puts a
        // refusal on the message line.
        public SlotBarDragDrop(
            HudSlotBarView barView,
            AbilityDragCoordinator coordinator,
            SlotBarKind kind,
            Func<TBar> currentBar,
            SlotBarChange<TBar> change,
            Func<bool> isChangePending,
            string busyCode,
            string unavailableCode,
            TextCatalog texts,
            SlotBarTileDescriber describeSlot,
            Action<string> say)
        {
            this.barView = barView != null ? barView : throw new ArgumentNullException(nameof(barView));
            this.coordinator = coordinator != null ? coordinator : throw new ArgumentNullException(nameof(coordinator));
            this.kind = kind;
            this.currentBar = currentBar ?? throw new ArgumentNullException(nameof(currentBar));
            this.change = change ?? throw new ArgumentNullException(nameof(change));
            this.isChangePending = isChangePending ?? throw new ArgumentNullException(nameof(isChangePending));
            this.busyCode = busyCode;
            this.unavailableCode = unavailableCode;
            this.texts = texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
            this.describeSlot = describeSlot ?? throw new ArgumentNullException(nameof(describeSlot));
            this.say = say ?? throw new ArgumentNullException(nameof(say));
            for (var index = 0; index < targets.Length; index++)
            {
                var slotIndex = index;
                var slot = barView[index];
                slot.gameObject.AddComponent<AbilityDragSource>().Configure(
                    coordinator,
                    (out AbilityDragPayload payload, out string initials, out Color color, out Sprite icon) =>
                        DescribeSlot(slotIndex, out payload, out initials, out color, out icon),
                    payload => Drop(payload, AbilityBarDrop.Outside));
                targets[index] = slot.gameObject.AddComponent<AbilityDropTarget>();
                targets[index].Configure(coordinator, index, OnDropped, OnHoverChanged);
            }

            coordinator.DragStarted += OnDragStarted;
            coordinator.DragEnded += OnDragEnded;
        }

        // Whether the slots of the bar can be dragged. Forbidding it cancels a drag that a slot of
        // this bar started.
        public bool CanRearrange
        {
            get
            {
                return canRearrange;
            }

            set
            {
                canRearrange = value;
                if (!value && IsOwnSlotDragging)
                {
                    coordinator.Cancel();
                }
            }
        }

        public AbilityDropTarget Target(int slotIndex)
        {
            return targets[slotIndex];
        }

        // Asks the worker to store the bar after a drop on a slot, or beside every slot for
        // AbilityBarDrop.Outside. A drop that changes nothing, or a payload of the other bar,
        // sends nothing.
        public void Drop(AbilityDragPayload payload, int targetSlotIndex)
        {
            var bar = currentBar();
            if (bar == null || !AbilityBarDrop.TryPlan(bar, payload, targetSlotIndex, out var changed))
            {
                return;
            }

            if (!change(changed, out var error))
            {
                say(HudMessageLine.TextFor(texts, isChangePending() ? busyCode : unavailableCode, error, null));
            }
        }

        // A slot's drag holds what it picked up: when the worker's bar changes the slot it left,
        // the drag ends without a change.
        public void CancelStaleDrag(TBar bar)
        {
            if (!IsOwnSlotDragging || bar == null)
            {
                return;
            }

            var payload = coordinator.ActivePayload;
            if (!string.Equals(bar[payload.SourceSlotIndex], payload.Id, StringComparison.Ordinal))
            {
                coordinator.Cancel();
            }
        }

        public void Dispose()
        {
            coordinator.DragStarted -= OnDragStarted;
            coordinator.DragEnded -= OnDragEnded;
        }

        // A drag that a slot of this bar started runs.
        private bool IsOwnSlotDragging
        {
            get { return coordinator.IsDragging && coordinator.ActivePayload.IsFromBar && coordinator.ActivePayload.Bar == kind; }
        }

        private bool DescribeSlot(int slotIndex, out AbilityDragPayload payload, out string initials, out Color color, out Sprite icon)
        {
            if (!canRearrange || !describeSlot(slotIndex, out var id, out initials, out color, out icon) || string.IsNullOrEmpty(id))
            {
                payload = default(AbilityDragPayload);
                initials = null;
                color = default(Color);
                icon = null;
                return false;
            }

            payload = new AbilityDragPayload(id, slotIndex, kind);
            return true;
        }

        private void OnDropped(int slotIndex, AbilityDragPayload payload)
        {
            Drop(payload, slotIndex);
        }

        private void OnDragStarted(AbilityDragPayload payload)
        {
            ShowHighlights();
        }

        private void OnDragEnded()
        {
            for (var index = 0; index < targets.Length; index++)
            {
                barView[index].SetDropHighlight(AbilityDropHighlight.None);
            }
        }

        private void OnHoverChanged(int slotIndex)
        {
            if (coordinator.IsDragging)
            {
                ShowHighlights();
            }
        }

        // Every slot but the one the payload left takes a payload of this bar; a payload of the
        // other bar lights none.
        private void ShowHighlights()
        {
            var payload = coordinator.ActivePayload;
            var takes = payload.Bar == kind;
            for (var index = 0; index < targets.Length; index++)
            {
                barView[index].SetDropHighlight(
                    !takes || index == payload.SourceSlotIndex
                        ? AbilityDropHighlight.None
                        : targets[index].IsHovered ? AbilityDropHighlight.Hovered : AbilityDropHighlight.Target);
            }
        }
    }
}
