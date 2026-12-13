using System;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The drag and drop of the ability bar's slots. Every slot takes a dragged ability; a slot
    // with an ability can be dragged itself only while the Abilities window is open, so a fight
    // never rearranges the bar by accident. While an ability is dragged, every slot that takes it
    // glows and the slot under the pointer shows the stronger highlight. One drop is one bar
    // change, which AbilityBarDrop plans from the bar the worker sent last; the slots show only
    // what the worker stores, so nothing changes until it sends the stored bar. While a change
    // waits for its answer, a drop is refused with the busy text on the message line.
    internal sealed class AbilityBarDragDrop : IDisposable
    {
        private readonly AbilityBarView barView;
        private readonly AbilityDragCoordinator coordinator;
        private readonly AbilityClientController abilities;
        private readonly TextCatalog texts;
        private readonly Func<int, AbilityDefinition> slotAbility;
        private readonly Func<string, string> initialsOf;
        private readonly Action<string> say;
        private readonly AbilityDropTarget[] targets = new AbilityDropTarget[AbilityBar.SlotCount];
        private bool canRearrange;

        // slotAbility gives what a slot shows now, initialsOf an ability's initials, and say puts
        // a refusal on the message line.
        public AbilityBarDragDrop(
            AbilityBarView barView,
            AbilityDragCoordinator coordinator,
            AbilityClientController abilities,
            TextCatalog texts,
            Func<int, AbilityDefinition> slotAbility,
            Func<string, string> initialsOf,
            Action<string> say)
        {
            this.barView = barView != null ? barView : throw new ArgumentNullException(nameof(barView));
            this.coordinator = coordinator != null ? coordinator : throw new ArgumentNullException(nameof(coordinator));
            this.abilities = abilities;
            this.texts = texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
            this.slotAbility = slotAbility ?? throw new ArgumentNullException(nameof(slotAbility));
            this.initialsOf = initialsOf ?? throw new ArgumentNullException(nameof(initialsOf));
            this.say = say ?? throw new ArgumentNullException(nameof(say));
            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                var slotIndex = index;
                var slot = barView[index];
                slot.gameObject.AddComponent<AbilityDragSource>().Configure(
                    coordinator,
                    (out AbilityDragPayload payload, out string initials, out Color color) =>
                        DescribeSlot(slotIndex, out payload, out initials, out color),
                    payload => Drop(payload, AbilityBarDrop.Outside));
                targets[index] = slot.gameObject.AddComponent<AbilityDropTarget>();
                targets[index].Configure(coordinator, index, OnDropped, OnHoverChanged);
            }

            coordinator.DragStarted += OnDragStarted;
            coordinator.DragEnded += OnDragEnded;
        }

        // Whether the slots of the bar can be dragged, which the Abilities window allows while it
        // is open. Closing it cancels a drag that a slot started.
        public bool CanRearrange
        {
            get
            {
                return canRearrange;
            }

            set
            {
                canRearrange = value;
                if (!value && coordinator.IsDragging && coordinator.ActivePayload.IsFromBar)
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
        // AbilityBarDrop.Outside. A drop that changes nothing sends nothing.
        public void Drop(AbilityDragPayload payload, int targetSlotIndex)
        {
            if (abilities == null || !AbilityBarDrop.TryPlan(abilities.Bar, payload, targetSlotIndex, out var changed))
            {
                return;
            }

            if (!abilities.TrySetBar(changed, out _, out var error))
            {
                say(HudMessageLine.TextFor(
                    texts,
                    abilities.IsBarChangePending ? RealtimeAbilityBarErrorCodes.Busy : RealtimeAbilityBarErrorCodes.Unavailable,
                    error,
                    null));
            }
        }

        // A slot's drag holds what it picked up: when the worker's bar changes the slot it left,
        // the drag ends without a change.
        public void CancelStaleDrag(AbilityBar bar)
        {
            if (!coordinator.IsDragging || !coordinator.ActivePayload.IsFromBar || bar == null)
            {
                return;
            }

            var payload = coordinator.ActivePayload;
            if (!string.Equals(bar[payload.SourceSlotIndex], payload.AbilityId, StringComparison.Ordinal))
            {
                coordinator.Cancel();
            }
        }

        public void Dispose()
        {
            coordinator.DragStarted -= OnDragStarted;
            coordinator.DragEnded -= OnDragEnded;
        }

        private bool DescribeSlot(int slotIndex, out AbilityDragPayload payload, out string initials, out Color color)
        {
            var ability = slotAbility(slotIndex);
            if (!canRearrange || ability == null)
            {
                payload = default(AbilityDragPayload);
                initials = null;
                color = default(Color);
                return false;
            }

            payload = AbilityDragPayload.ForBarSlot(slotIndex, ability.Id);
            initials = initialsOf(ability.Id);
            color = AbilityBarPresentation.StyleColor(ability.CombatStyle);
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
            for (var index = 0; index < AbilityBar.SlotCount; index++)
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

        // Every slot but the one the ability left takes the drop.
        private void ShowHighlights()
        {
            var source = coordinator.ActivePayload.SourceSlotIndex;
            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                barView[index].SetDropHighlight(
                    index == source
                        ? AbilityDropHighlight.None
                        : targets[index].IsHovered ? AbilityDropHighlight.Hovered : AbilityDropHighlight.Target);
            }
        }
    }
}
