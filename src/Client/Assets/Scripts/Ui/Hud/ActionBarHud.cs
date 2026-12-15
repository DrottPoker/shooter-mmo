using System;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Items;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The action bar of the combat HUD, the row of ten slots directly above the ability bar. Each
    // slot shows the item that the worker's stored bar names there: its icon, its key S1 to S0,
    // how many of it the character carries, which counts the inventory and the equipped Bag as
    // the windows show them, and the running cooldown of the item's cooldown group, so every item
    // of a group sweeps together. A slot whose item the character carries none of is dimmed and
    // keeps its item. Shift and a digit, or a left click, uses the slot's item through the
    // inventory's use: an item the character carries none of says so on the message line and
    // sends nothing, and every other refusal, such as a running cooldown, comes from the worker.
    // A dragged inventory item that is a consumable puts its definition on the slot it lands on
    // and stays where it was; any other item is refused with a reason in the game messages. The
    // slots move, swap, and empty by their own drag while an inventory window is open, as
    // SlotBarDragDrop describes. A hover with a mouse shows the item's tooltip above the bars.
    internal sealed class ActionBarHud : IDisposable
    {
        private readonly HudSlotBarView row;
        private readonly ActionBarClientController controller;
        private readonly InventoryClientController inventory;
        private readonly ClientConsumables consumables;
        private readonly InventoryWindows windows;
        private readonly TextCatalog texts;
        private readonly Action<string> say;
        private readonly Func<RectTransform> tooltipFloor;
        private readonly Func<bool> isDead;
        private readonly SlotBarDragDrop<ActionBar> dragDrop;
        private readonly InventoryDropTarget[] itemTargets = new InventoryDropTarget[ActionBar.SlotCount];
        private readonly string[] slotItems = new string[ActionBar.SlotCount];
        private readonly ConsumableDefinition[] slotConsumables = new ConsumableDefinition[ActionBar.SlotCount];
        private readonly int[] counts = new int[ActionBar.SlotCount];
        private readonly AbilitySlotState[] states = new AbilitySlotState[ActionBar.SlotCount];

        // The seconds left of each slot's cooldown group, whatever the slot shows, such as while
        // the character is dead.
        private readonly float[] groupSecondsLeft = new float[ActionBar.SlotCount];
        private InventoryDragCoordinator itemDrag;
        private HudSlotView hoveredSlot;
        private int shownTooltipCount = -1;
        private int shownTooltipSeconds = -1;

        public ActionBarHud(
            HudSlotBarView row,
            ActionBarClientController controller,
            InventoryClientController inventory,
            ClientConsumables consumables,
            InventoryWindows windows,
            AbilityDragCoordinator slotDrag,
            TextCatalog texts,
            Action<string> say,
            Func<RectTransform> tooltipFloor,
            Func<bool> isDead)
        {
            this.row = row != null ? row : throw new ArgumentNullException(nameof(row));
            this.controller = controller;
            this.inventory = inventory;
            this.consumables = consumables;
            this.windows = windows;
            this.texts = texts ?? TextCatalog.Empty(TextTableFormat.SourceLocale);
            this.say = say ?? throw new ArgumentNullException(nameof(say));
            this.tooltipFloor = tooltipFloor ?? throw new ArgumentNullException(nameof(tooltipFloor));
            this.isDead = isDead ?? throw new ArgumentNullException(nameof(isDead));
            for (var index = 0; index < ActionBar.SlotCount; index++)
            {
                var slot = row[index];
                slot.Clicked += OnSlotClicked;
                slot.HoverStarted += OnHoverStarted;
                slot.HoverEnded += OnHoverEnded;
                itemTargets[index] = slot.gameObject.AddComponent<InventoryDropTarget>();
                counts[index] = -1;
            }

            dragDrop = new SlotBarDragDrop<ActionBar>(
                row,
                slotDrag,
                SlotBarKind.Action,
                () => controller != null ? controller.Bar : null,
                TryStoreBar,
                () => controller != null && controller.IsBarChangePending,
                RealtimeActionBarErrorCodes.Busy,
                RealtimeActionBarErrorCodes.Unavailable,
                this.texts,
                DescribeSlot,
                say);
            if (controller != null)
            {
                controller.BarChanged += OnBarChanged;
                controller.BarChangeCompleted += OnBarChangeCompleted;
            }

            if (inventory != null)
            {
                inventory.State.Changed += RefreshCounts;
            }

            Fill(true);
        }

        public HudSlotBarView Row
        {
            get { return row; }
        }

        public SlotBarDragDrop<ActionBar> DragDrop
        {
            get { return dragDrop; }
        }

        internal AbilitySlotState SlotState(int slotIndex)
        {
            return states[slotIndex];
        }

        internal InventoryDropTarget ItemTarget(int slotIndex)
        {
            return itemTargets[slotIndex];
        }

        // Every frame of a joined World: the slots' states by the client's server clock, the
        // item drops once the inventory's drag exists, the rearranging while an inventory window
        // is open, and the shown tooltip.
        public void Update(CombatServerClock clock, AbilityClientController abilities)
        {
            var dead = isDead();
            ConfigureItemDrops();
            dragDrop.CanRearrange = windows != null && windows.IsAnyOpen;
            var abilityState = abilities != null ? abilities.State : null;
            for (var index = 0; index < states.Length; index++)
            {
                var consumable = slotConsumables[index];
                var left = consumable != null
                    ? AbilityClientController.ConsumableCooldownSecondsLeft(abilityState, clock, consumable.CooldownGroup)
                    : 0f;
                groupSecondsLeft[index] = left;
                states[index] = ActionSlotRules.Evaluate(
                    slotItems[index],
                    dead,
                    counts[index],
                    left,
                    consumable != null ? consumable.CooldownSeconds : 0f);
                row[index].ApplyState(states[index]);
            }

            UpdateTooltip();
        }

        // Uses the item of the slot, from its key or a click. An empty slot, and any slot while
        // the character is dead or outside a joined World, does nothing.
        public void Press(int slotIndex)
        {
            var definitionId = slotItems[slotIndex];
            if (definitionId == null || inventory == null || isDead())
            {
                return;
            }

            if (inventory.State.CarriedCount(definitionId) == 0)
            {
                say(HudMessageLine.TextFor(texts, RealtimeConsumableErrorCodes.NotCarried, null, null));
                return;
            }

            if (!inventory.TryUseDefinition(definitionId, out var error))
            {
                ClientLog.Warning(ClientLogCategory.Client, "The item use was not sent: " + error);
                say(error);
            }
        }

        // Hides what the bar shows over the world: the tooltip.
        public void Hide()
        {
            var tooltip = Tooltip;
            if (hoveredSlot != null && tooltip != null)
            {
                tooltip.Hide(hoveredSlot);
            }

            hoveredSlot = null;
        }

        // No tooltip stays up while a slot or an item is dragged.
        public void OnDragStarted()
        {
            Hide();
        }

        public void Dispose()
        {
            dragDrop.Dispose();
            if (itemDrag != null)
            {
                itemDrag.DragStarted -= OnItemDragStarted;
            }

            if (controller != null)
            {
                controller.BarChanged -= OnBarChanged;
                controller.BarChangeCompleted -= OnBarChangeCompleted;
            }

            if (inventory != null)
            {
                inventory.State.Changed -= RefreshCounts;
            }
        }

        private ClientItemCatalog Catalog
        {
            get { return inventory != null ? inventory.State.Catalog : null; }
        }

        private InventoryTooltipView Tooltip
        {
            get { return windows != null ? windows.Tooltip : null; }
        }

        // Shows the bar that the worker sent last in the slots. Only the slots whose item changed
        // are drawn again, unless every slot is asked for.
        private void Fill(bool everySlot)
        {
            var bar = controller != null ? controller.Bar : new ActionBar();
            var catalog = Catalog;
            for (var index = 0; index < ActionBar.SlotCount; index++)
            {
                var definitionId = bar[index];
                if (!everySlot && string.Equals(definitionId, slotItems[index], StringComparison.Ordinal))
                {
                    continue;
                }

                slotItems[index] = definitionId;
                slotConsumables[index] = null;
                if (definitionId != null && consumables != null)
                {
                    consumables.TryGet(definitionId, out slotConsumables[index]);
                }

                var icon = definitionId != null && catalog != null ? catalog.LoadIcon(definitionId) : null;
                row[index].SetItem(
                    icon,
                    definitionId != null ? AbilityBarPresentation.Initials(DisplayName(definitionId)) : null);
                if (hoveredSlot != null && hoveredSlot.SlotIndex == index)
                {
                    RefreshHoveredTooltip();
                }
            }

            RefreshCounts();
        }

        // The carried counts change only with the inventory or the bar, never per frame.
        private void RefreshCounts()
        {
            for (var index = 0; index < ActionBar.SlotCount; index++)
            {
                var definitionId = slotItems[index];
                counts[index] = definitionId != null && inventory != null ? inventory.State.CarriedCount(definitionId) : -1;
                row[index].SetCount(counts[index]);
            }
        }

        private string DisplayName(string definitionId)
        {
            var catalog = Catalog;
            return catalog != null ? catalog.GetDisplayName(definitionId) : definitionId;
        }

        private bool TryStoreBar(ActionBar bar, out string error)
        {
            if (controller == null)
            {
                error = "The action bar requires an active simulation connection.";
                return false;
            }

            return controller.TrySetBar(bar, out _, out error);
        }

        private bool DescribeSlot(int slotIndex, out string id, out string initials, out Color color, out Sprite icon)
        {
            id = slotItems[slotIndex];
            initials = id != null ? row[slotIndex].Initials : null;
            color = AbilityBarPresentation.OtherColor;
            icon = row[slotIndex].IconSprite;
            return id != null;
        }

        // The inventory windows build their drag in their own Start, which may run after the HUD's.
        private void ConfigureItemDrops()
        {
            if (itemDrag != null || windows == null || windows.DragCoordinator == null)
            {
                return;
            }

            itemDrag = windows.DragCoordinator;
            itemDrag.DragStarted += OnItemDragStarted;
            var theme = windows.Theme;
            for (var index = 0; index < itemTargets.Length; index++)
            {
                var slotIndex = index;
                itemTargets[index].Configure(
                    itemDrag,
                    row[index].ItemDropHighlight,
                    theme != null ? theme.DropValidColor : Color.green,
                    theme != null ? theme.DropInvalidColor : Color.red,
                    AcceptsItem,
                    payload => OnItemDropped(slotIndex, payload),
                    windows.Say);
            }
        }

        private void OnItemDragStarted(InventoryDragPayload payload)
        {
            Hide();
        }

        private bool AcceptsItem(InventoryDragPayload payload, out ClientText reason)
        {
            windows.TryGetDraggedDefinition(payload, out var definitionId);
            return AcceptsDefinition(definitionId, out reason);
        }

        private void OnItemDropped(int slotIndex, InventoryDragPayload payload)
        {
            if (windows.TryGetDraggedDefinition(payload, out var definitionId))
            {
                PlaceDefinition(slotIndex, definitionId);
            }
        }

        // A consumable of any window goes on the bar; anything else is refused with a reason.
        internal bool AcceptsDefinition(string definitionId, out ClientText reason)
        {
            if (!string.IsNullOrEmpty(definitionId) && consumables != null && consumables.TryGet(definitionId, out _))
            {
                reason = ClientText.None;
                return true;
            }

            reason = ClientText.Of("ui/action-bar/not-consumable");
            return false;
        }

        // Asks the worker to put the definition on the slot of the bar it sent last; the item
        // stays where it was.
        internal void PlaceDefinition(int slotIndex, string definitionId)
        {
            var bar = controller != null ? controller.Bar : null;
            if (bar == null || string.Equals(bar[slotIndex], definitionId, StringComparison.Ordinal))
            {
                return;
            }

            if (!TryStoreBar(bar.With(slotIndex, definitionId), out var error))
            {
                say(HudMessageLine.TextFor(
                    texts,
                    controller != null && controller.IsBarChangePending ? RealtimeActionBarErrorCodes.Busy : RealtimeActionBarErrorCodes.Unavailable,
                    error,
                    null));
            }
        }

        // A click while the inventory carries a part of a stack on the pointer puts it on the
        // slot, as a click on an inventory slot does; any other click uses the slot.
        private void OnSlotClicked(int slotIndex)
        {
            if (itemDrag != null && itemDrag.IsCarrying)
            {
                itemTargets[slotIndex].DropCarried();
                return;
            }

            Press(slotIndex);
        }

        private void OnHoverStarted(HudSlotView slot)
        {
            var tooltip = Tooltip;
            if (tooltip == null
                || slotItems[slot.SlotIndex] == null
                || (itemDrag != null && itemDrag.IsDragging))
            {
                return;
            }

            hoveredSlot = slot;
            ShowTooltip(slot);
        }

        private void OnHoverEnded(HudSlotView slot)
        {
            var tooltip = Tooltip;
            if (tooltip != null)
            {
                tooltip.Hide(slot);
            }

            if (hoveredSlot == slot)
            {
                hoveredSlot = null;
            }
        }

        // The text changes only when the count or the whole seconds of the cooldown do.
        private void UpdateTooltip()
        {
            var tooltip = Tooltip;
            if (hoveredSlot == null || tooltip == null || !tooltip.IsShownBy(hoveredSlot))
            {
                return;
            }

            var index = hoveredSlot.SlotIndex;
            if (counts[index] != shownTooltipCount || TooltipSeconds(index) != shownTooltipSeconds)
            {
                tooltip.Replace(hoveredSlot, TooltipText(index));
            }

            // The bars can move with the canvas size while the tooltip shows.
            tooltip.PlaceAbove(hoveredSlot, hoveredSlot.Rect, tooltipFloor(), CombatHud.TooltipGap);
        }

        private void RefreshHoveredTooltip()
        {
            var tooltip = Tooltip;
            if (tooltip == null)
            {
                return;
            }

            if (slotItems[hoveredSlot.SlotIndex] == null)
            {
                tooltip.Hide(hoveredSlot);
                hoveredSlot = null;
                return;
            }

            ShowTooltip(hoveredSlot);
        }

        private void ShowTooltip(HudSlotView slot)
        {
            Tooltip.ShowAbove(slot, TooltipText(slot.SlotIndex), slot.Rect, tooltipFloor(), CombatHud.TooltipGap);
        }

        private string TooltipText(int slotIndex)
        {
            shownTooltipCount = counts[slotIndex];
            shownTooltipSeconds = TooltipSeconds(slotIndex);
            var definitionId = slotItems[slotIndex];
            return InventorySlotPresentation.BuildDefinitionTooltip(
                Catalog,
                definitionId,
                Math.Max(0, counts[slotIndex]),
                windows != null ? windows.UseLines(definitionId) : null);
        }

        // The whole seconds left of the cooldown group of the slot's item, the time that the
        // tooltip's use lines count down, whatever the slot shows: a dead character's slot shows
        // Unavailable while its group still runs.
        internal int TooltipSeconds(int slotIndex)
        {
            return Mathf.CeilToInt(groupSecondsLeft[slotIndex]);
        }

        private void OnBarChanged()
        {
            Fill(false);
            if (controller != null)
            {
                dragDrop.CancelStaleDrag(controller.Bar);
            }
        }

        // A bar change that the worker refused says why on the line; the bar stays as the worker
        // stored it.
        private void OnBarChangeCompleted(RealtimeActionBarIntentResult result)
        {
            if (result == null || result.Succeeded)
            {
                return;
            }

            say(HudMessageLine.TextFor(texts, result.Error?.Code, result.Error?.Message, null));
        }
    }
}
