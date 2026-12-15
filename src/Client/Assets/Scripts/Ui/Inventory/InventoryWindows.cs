using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // What opened the storage window, which decides its tabs and what closes it.
    public enum InventoryStorageSource
    {
        None,

        // The open interaction of an NPC that offers storage or trade.
        Npc,

        // An opened corpse.
        Corpse,

        // The Development Admin menu, while the development worker opens storage everywhere.
        Development
    }

    // Lets the Development Admin menu open the Bank or Recovery Storage without an NPC.
    public sealed class InventoryWindowRequests
    {
        public event Action<InventoryContextKind> StorageRequested;

        public void RequestStorage(InventoryContextKind context)
        {
            StorageRequested?.Invoke(context);
        }
    }

    // The inventory windows: Equipment, Inventory, and the storage window for a Bank, Recovery
    // Storage, a corpse, or a vendor. Each window opens and closes on its own and sits at a
    // fixed place: Equipment at the left edge, Inventory at the right edge, and storage to the
    // left of Inventory. A window above the HUD's centre column grows down at most to Bottom
    // above the bottom of the screen, and one beside that column to SideBottom, for the canvas
    // size of the moment; its body scrolls beyond that, so no window covers the HUD's bars on
    // any screen. The windows stand on the window manager's stack in the Windows layer;
    // the inventory canvas itself draws only the tooltip and the dragged item, in the Tooltips
    // layer above them. The windows read the persistent client state and send every action
    // through InventoryInteractions; they own no item rule.
    [DisallowMultipleComponent]
    public sealed partial class InventoryWindows : MonoBehaviour
    {
        public const string EquipmentWindowName = "EquipmentWindow";
        public const string InventoryWindowName = "InventoryWindow";
        public const string StorageWindowName = "StorageWindow";

        // The bottom above the bottom of the screen of a window that stands above the HUD's
        // centre column, as the Abilities window keeps it: the HUD's bars, message line, and cast
        // bar, and the gap above the highest point a gained experience label reaches.
        public const float BottomGap = 12f;
        public const float Bottom = CombatHud.ReservedBottom + ExperienceBar.GainReach + BottomGap;

        // The bottom of a window that stands beside that column, which covers none of it: above
        // the row of the experience bar, whose plate grows sideways with its texts.
        public const float SideBottom = ExperienceBar.ReservedBottom + BottomGap;

        // How long an undone item move stays marked in red.
        private const float RollbackMarkSeconds = 1.5f;

        private UiTheme theme;
        private UiWindowManager windowManager;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private InventoryClientController controller;
        private CorpseClientController corpseController;
        private WorldInteractionClientController worldInteractionController;
        private CombatClientController combatController;
        private ClientConsumables consumables;
        private int consumableCooldownSeconds;
        private GameMessageLog gameMessages;
        private InventoryWindowRequests requests;
        private PlayerBodyLookSetting bodyLook;
        private ProgressionClientState progression;
        private CharacterStatsClientState characterStats;
        private CharacterPreview characterPreview;
        private WorldInputFocus inputFocus;
        private Func<bool> pointerCapture;
        private InventoryInteractions interactions;
        private RectTransform root;
        private Vector2 fittedSize = new Vector2(-1f, -1f);
        private InventoryDragCoordinator dragCoordinator;
        private Func<bool> otherDragRuns;
        private Func<bool> otherDragHoldsPointer;
        private InventoryTooltipView tooltip;
        private UiDialog dialog;
        private EquipmentWindow equipment;
        private CharacterInventoryWindow inventory;
        private StorageWindow storage;
        private InventoryStorageSource storageSource;
        private InventoryContextKind storageContext = InventoryContextKind.None;
        private string searchQuery = string.Empty;
        private bool refreshDeferred;
        private readonly HashSet<Guid> rolledBackItemIds = new HashSet<Guid>();
        private float rollbackMarkUntil;

        public UiTheme Theme
        {
            get { return theme; }
        }

        public bool IsEquipmentOpen
        {
            get { return equipment != null && equipment.Window.IsOpen; }
        }

        // The Equipment window at the left screen edge, which the quest windows keep clear, or
        // null before the windows are built.
        public UiWindow Equipment
        {
            get { return equipment?.Window; }
        }

        public bool IsInventoryOpen
        {
            get { return inventory != null && inventory.Window.IsOpen; }
        }

        public bool IsStorageOpen
        {
            get { return storage != null && storage.Window.IsOpen; }
        }

        public bool IsAnyOpen
        {
            get { return IsEquipmentOpen || IsInventoryOpen || IsStorageOpen; }
        }

        public InventoryContextKind StorageContext
        {
            get { return storageContext; }
        }

        public InventoryStorageSource StorageSource
        {
            get { return storageSource; }
        }

        public string SearchQuery
        {
            get { return searchQuery; }
        }

        // The window manager's dialog, which the windows ask their questions in.
        public UiDialog Dialog
        {
            get { return dialog; }
        }

        public InventoryDragCoordinator DragCoordinator
        {
            get { return dragCoordinator; }
        }

        public InventoryTooltipView Tooltip
        {
            get { return tooltip; }
        }

        // The root of the canvas in the Tooltips layer, over every window, which draws the
        // tooltip and what a drag carries, such as a dragged ability's tile; null before the
        // windows are built.
        internal RectTransform OverlayRoot
        {
            get { return root; }
        }

        // Another drag of the interface, such as an ability dragged to the ability bar: while it
        // runs, no tooltip shows, and while it holds the pointer, no slot takes a click.
        internal void WatchOtherDrag(Func<bool> runs, Func<bool> holdsPointer)
        {
            otherDragRuns = runs;
            otherDragHoldsPointer = holdsPointer;
            if (dragCoordinator != null)
            {
                dragCoordinator.WatchOtherDrag(runs, holdsPointer);
            }
        }

        // The client's texts, which also name the items, slots, and the currency.
        internal TextCatalog Texts
        {
            get { return texts; }
        }

        internal InventoryInteractions Interactions
        {
            get { return interactions; }
        }

        internal InventoryClientState State
        {
            get { return controller != null ? controller.State : null; }
        }

        internal CorpseClientState CorpseState
        {
            get { return corpseController != null ? corpseController.State : null; }
        }

        internal WorldInteractionClientController WorldInteraction
        {
            get { return worldInteractionController; }
        }

        internal CombatClientController Combat
        {
            get { return combatController; }
        }

        internal PlayerBodyLookSetting BodyLook
        {
            get { return bodyLook; }
        }

        // The character's level that the Equipment window shows.
        internal int CharacterLevel
        {
            get { return progression != null ? progression.Level : State != null ? State.CharacterLevel : 1; }
        }

        // The worker's latest stat sheet of the character, which the Equipment window shows, or null.
        internal RealtimeOwnerCharacterStats CharacterStats
        {
            get { return characterStats?.CharacterStats; }
        }

        // The copy of the character that the Equipment window shows, or null without one.
        public CharacterPreview CharacterPreview
        {
            get { return characterPreview; }
        }

        // Called by the composition root before the component is activated.
        public void Initialize(
            UiTheme uiTheme,
            UiWindowManager manager,
            InventoryClientController inventoryController,
            CorpseClientController corpses,
            WorldInteractionClientController worldInteraction,
            CombatClientController combat,
            GameMessageLog messages,
            InventoryWindowRequests windowRequests,
            TextCatalog uiTexts,
            PlayerBodyLookSetting lookSetting = null,
            CharacterPreview preview = null,
            WorldInputFocus focus = null,
            ProgressionClientState progressionState = null,
            CharacterStatsClientState characterStatsState = null,
            ClientConsumables consumableSource = null)
        {
            texts = uiTexts ?? throw new ArgumentNullException(nameof(uiTexts));
            windowManager = manager != null ? manager : throw new ArgumentNullException(nameof(manager));
            characterPreview = preview;
            inputFocus = focus;
            theme = uiTheme;
            controller = inventoryController;
            corpseController = corpses;
            worldInteractionController = worldInteraction;
            combatController = combat;
            gameMessages = messages;
            requests = windowRequests;
            bodyLook = lookSetting;
            progression = progressionState;
            characterStats = characterStatsState;
            consumables = consumableSource;
            interactions = new InventoryInteractions(inventoryController, corpses, worldInteraction);
        }

        public void SetEquipmentOpen(bool open)
        {
            SetWindowOpen(equipment.Window, open);
        }

        public void SetInventoryOpen(bool open)
        {
            SetWindowOpen(inventory.Window, open);
        }

        // Opens the storage window on a context, and the Inventory window beside it, so a
        // transfer has its source and destination in view. The storage window comes to the top,
        // also when it was open already.
        public void OpenStorage(InventoryContextKind context, InventoryStorageSource source)
        {
            if (context == InventoryContextKind.None)
            {
                return;
            }

            storageSource = source;
            storageContext = context;
            if (context is InventoryContextKind.Bank or InventoryContextKind.RecoveryStorage)
            {
                controller?.EnsureFullState();
            }

            SetWindowOpen(inventory.Window, true);
            SetWindowOpen(storage.Window, true);
            storage.Window.Focus();
            Refresh();
        }

        // Switches the open storage window to another of its tabs.
        public void ShowStorageContext(InventoryContextKind context)
        {
            if (!StorageContexts().Contains(context))
            {
                return;
            }

            storageContext = context;
            if (context is InventoryContextKind.Bank or InventoryContextKind.RecoveryStorage)
            {
                controller?.EnsureFullState();
            }

            Refresh();
        }

        // Closes the storage window. An open corpse belongs to it, so closing it closes the
        // corpse unless the caller already closes the interaction itself.
        public void CloseStorage(bool closeCorpse = true)
        {
            if (closeCorpse
                && corpseController?.State.ActiveView != null
                && corpseController.State.PendingOperationId == Guid.Empty)
            {
                worldInteractionController?.TryCloseActive(out _);
            }

            storageSource = InventoryStorageSource.None;
            storageContext = InventoryContextKind.None;
            SetWindowOpen(storage.Window, false);
        }

        public void CloseAll()
        {
            CloseOwnQuestion();
            dragCoordinator.Cancel();
            CloseStorage();
            SetWindowOpen(equipment.Window, false);
            SetWindowOpen(inventory.Window, false);
        }

        public void SetSearch(string query)
        {
            var next = query ?? string.Empty;
            if (string.Equals(next, searchQuery, StringComparison.Ordinal))
            {
                return;
            }

            searchQuery = next;
            Refresh();
        }

        // The tabs the storage window offers: the capabilities of the open NPC interaction,
        // the corpse, or the Development storage.
        internal IReadOnlyList<InventoryContextKind> StorageContexts()
        {
            switch (storageSource)
            {
                case InventoryStorageSource.Corpse:
                    return new[] { InventoryContextKind.Corpse };
                case InventoryStorageSource.Development:
                    return new[] { InventoryContextKind.Bank, InventoryContextKind.RecoveryStorage };
                case InventoryStorageSource.Npc:
                {
                    var active = worldInteractionController?.State.ActiveInteraction;
                    if (active == null)
                    {
                        return Array.Empty<InventoryContextKind>();
                    }

                    var contexts = new List<InventoryContextKind>();
                    foreach (var capability in active.Capabilities)
                    {
                        var context = ContextOf(capability.Kind);
                        if (context != InventoryContextKind.None && !contexts.Contains(context))
                        {
                            contexts.Add(context);
                        }
                    }

                    return contexts;
                }

                default:
                    return Array.Empty<InventoryContextKind>();
            }
        }

        // The name of the NPC whose open interaction offers the shown storage or trade, or
        // empty.
        internal string StorageOwnerName()
        {
            var state = worldInteractionController?.State;
            return storageSource == InventoryStorageSource.Npc && state?.ActiveInteraction != null
                ? state.ActiveDisplayName
                : string.Empty;
        }

        // Tells the player what an action did when it did not send: why nothing moved.
        internal void Report(InventoryInteractionResult result)
        {
            if (!result.Sent)
            {
                Say(result.Message);
            }

            Refresh();
        }

        internal void Say(string message)
        {
            gameMessages?.Add(message, Time.unscaledTime);
        }

        // Says a text in the words of the client's text tables.
        internal void Say(ClientText message)
        {
            Say(message.Resolve(texts));
        }

        // The text of a ui key.
        internal string Text(string key)
        {
            return texts.Get(key);
        }

        // The text of a ui key with its named values.
        internal string Text(string key, params MessageArgument[] arguments)
        {
            return texts.Format(key, arguments);
        }

        // A text that rule code returned, in the words the player reads.
        internal string Text(ClientText text)
        {
            return text.Resolve(texts);
        }

        internal bool IsRolledBack(InventoryItem item)
        {
            return item != null && rolledBackItemIds.Contains(item.ItemInstanceId);
        }

        // Redraws the open windows from the current state, or after a held drag, so a
        // confirmation never cancels it. A part carried on the pointer leaves its slot alone,
        // so the windows redraw under it; it is put back when its stack is gone or no longer
        // larger than the part.
        internal void Refresh()
        {
            if (equipment == null)
            {
                return;
            }

            var carrying = dragCoordinator != null && dragCoordinator.IsCarrying;
            if (dragCoordinator != null && dragCoordinator.IsDragging && !carrying)
            {
                refreshDeferred = true;
                return;
            }

            var carried = dragCoordinator != null ? dragCoordinator.ActivePayload : null;
            if (carrying && (!TryFindStack(carried, out _, out var stack) || carried.Quantity >= stack))
            {
                dragCoordinator.Cancel();
            }

            // A closed window's slot gives up its tooltip; the HUD's slots share the view and
            // keep theirs. The windows redraw for the room of the canvas size of now.
            refreshDeferred = false;
            FitToCanvas();
            if (tooltip != null && !IsAnyOpen)
            {
                tooltip.HideTriggerTooltip();
            }

            if (equipment.Window.IsOpen)
            {
                equipment.Refresh();
                if (dragCoordinator != null && dragCoordinator.IsCarrying)
                {
                    equipment.ShowDropTargets(dragCoordinator.ActivePayload);
                }
            }

            if (inventory.Window.IsOpen)
            {
                inventory.Refresh();
            }

            if (storage.Window.IsOpen)
            {
                storage.Refresh();
            }
        }

        private void Start()
        {
            Begin();
        }

        // Start builds the windows and follows the states; a test that runs it by hand calls it
        // itself.
        internal void Begin()
        {
            if (controller != null)
            {
                controller.State.Changed += Refresh;
                controller.State.PredictionRolledBack += OnPredictionRolledBack;
            }

            if (corpseController != null)
            {
                corpseController.State.Changed += OnCorpseStateChanged;
            }

            if (worldInteractionController != null)
            {
                worldInteractionController.InventoryCapabilityOpened += OnInventoryCapabilityOpened;
                worldInteractionController.State.Changed += OnWorldInteractionStateChanged;
            }

            if (combatController != null)
            {
                combatController.State.Changed += OnCombatStateChanged;
            }

            if (bodyLook != null)
            {
                bodyLook.Changed += Refresh;
            }

            if (progression != null)
            {
                progression.Changed += OnProgressionChanged;
            }

            if (characterStats != null)
            {
                characterStats.Changed += OnCharacterStatsChanged;
            }

            if (requests != null)
            {
                requests.StorageRequested += OnStorageRequested;
            }

            BuildUi();
            windowManager.SetCommand(UiCommand.ToggleInventory, ToggleInventory);
            windowManager.SetCommand(UiCommand.ToggleEquipment, ToggleEquipment);
            windowManager.AddEscapeHandler(UiEscapeLevel.PointerMode, PutBackDraggedItem);
        }

        private void Update()
        {
            if (rolledBackItemIds.Count > 0 && Time.unscaledTime >= rollbackMarkUntil)
            {
                rolledBackItemIds.Clear();
                refreshDeferred = true;
            }

            // A running consumable cooldown redraws the open windows once a second, so the time
            // left in an item tooltip counts down.
            var cooldownSeconds = consumables != null && IsAnyOpen ? consumables.RunningWholeSeconds() : 0;
            if (cooldownSeconds != consumableCooldownSeconds)
            {
                consumableCooldownSeconds = cooldownSeconds;
                refreshDeferred = true;
            }

            if (refreshDeferred && !dragCoordinator.IsDragging)
            {
                Refresh();
            }

            // A window that is open while the screen changes its size fits the new room.
            if (IsAnyOpen && FitToCanvas())
            {
                FitOpenWindows();
            }
        }

        // A level-up changes the Equipment window's level line in place, so it never redraws the
        // window or cancels a drag.
        private void OnProgressionChanged(RealtimeOwnerProgressionChanged change)
        {
            equipment?.RefreshLevel();
        }

        // A new stat sheet changes the Equipment window's stats block in place, so it never redraws
        // the paper doll or cancels a drag.
        private void OnCharacterStatsChanged(RealtimeOwnerCharacterStats sheet)
        {
            equipment?.UpdateStats();
        }

        // B and I.
        private void ToggleInventory()
        {
            SetInventoryOpen(!IsInventoryOpen);
        }

        // C.
        private void ToggleEquipment()
        {
            SetEquipmentOpen(!IsEquipmentOpen);
        }

        // Escape puts back an item that rides on the pointer, held or carried, before it closes
        // a window.
        private bool PutBackDraggedItem()
        {
            if (dragCoordinator == null || (!dragCoordinator.IsCarrying && !dragCoordinator.IsDragging))
            {
                return false;
            }

            dragCoordinator.Cancel();
            return true;
        }

        private void OnDisable()
        {
            if (equipment != null && IsAnyOpen)
            {
                CloseAll();
            }
        }

        private void OnDestroy()
        {
            if (controller != null)
            {
                controller.State.Changed -= Refresh;
                controller.State.PredictionRolledBack -= OnPredictionRolledBack;
            }

            if (corpseController != null)
            {
                corpseController.State.Changed -= OnCorpseStateChanged;
            }

            if (worldInteractionController != null)
            {
                worldInteractionController.InventoryCapabilityOpened -= OnInventoryCapabilityOpened;
                worldInteractionController.State.Changed -= OnWorldInteractionStateChanged;
            }

            if (combatController != null)
            {
                combatController.State.Changed -= OnCombatStateChanged;
            }

            if (bodyLook != null)
            {
                bodyLook.Changed -= Refresh;
            }

            if (progression != null)
            {
                progression.Changed -= OnProgressionChanged;
            }

            if (characterStats != null)
            {
                characterStats.Changed -= OnCharacterStatsChanged;
            }

            if (requests != null)
            {
                requests.StorageRequested -= OnStorageRequested;
            }

            if (windowManager != null)
            {
                windowManager.ClearCommand(UiCommand.ToggleInventory, ToggleInventory);
                windowManager.ClearCommand(UiCommand.ToggleEquipment, ToggleEquipment);
                windowManager.RemoveEscapeHandler(PutBackDraggedItem);
            }

            CloseOwnQuestion();
            if (characterPreview != null)
            {
                characterPreview.Visible = false;
            }

            if (dragCoordinator != null)
            {
                dragCoordinator.DroppedOutside -= OnDroppedOutside;
                dragCoordinator.DragStarted -= OnDragStarted;
                dragCoordinator.DragEnded -= OnDragEnded;
            }

            if (inputFocus != null && pointerCapture != null)
            {
                inputFocus.RemoveCapture(pointerCapture);
            }
        }

        // The equipment slots that take a dragged item glow until the drag ends.
        private void OnDragStarted(InventoryDragPayload payload)
        {
            if (IsEquipmentOpen)
            {
                equipment.ShowDropTargets(payload);
            }
        }

        private void OnDragEnded()
        {
            equipment?.ClearDropTargets();
        }

        private void SetWindowOpen(UiWindow window, bool open)
        {
            if (window == null || window.IsOpen == open)
            {
                return;
            }

            if (!open)
            {
                dragCoordinator.Cancel();
                CloseOwnQuestion();
            }

            window.SetOpen(open);
            if (open)
            {
                controller?.EnsureFullState();
            }

            ShowPreviewWhileEquipmentIsOpen();
            Refresh();
        }

        // Closes the question the windows asked in the window manager's dialog, which another
        // window's question leaves open, and which may be gone first when the scene unloads.
        private void CloseOwnQuestion()
        {
            if (dialog != null)
            {
                dialog.CloseFor(this);
            }
        }

        // The preview draws only while the Equipment window shows it.
        private void ShowPreviewWhileEquipmentIsOpen()
        {
            if (characterPreview != null)
            {
                characterPreview.Visible = IsEquipmentOpen;
            }
        }

        // Every shot changes the live arrow count; the drawn slot updates in place, so a shot
        // never redraws the window or cancels a drag.
        private void OnCombatStateChanged()
        {
            if (equipment != null && equipment.Window.IsOpen)
            {
                equipment.UpdateLiveAmmunition();
            }
        }

        // The undone items flash red where they returned to, and the game says why. A use of a
        // consumable moved nothing, so undoing only uses says nothing.
        private void OnPredictionRolledBack(InventoryPredictionRollback rollback)
        {
            rolledBackItemIds.Clear();
            rolledBackItemIds.UnionWith(rollback.ItemInstanceIds);
            rollbackMarkUntil = Time.unscaledTime + RollbackMarkSeconds;
            var onlyUses = rollback.Operations.Count > 0
                && rollback.Operations.All(operation => !operation.IsExternal && operation.Kind == RealtimeItemOperationKind.Use);
            if (!onlyUses)
            {
                Say(Text("ui/inventory/item-move-undone", MessageArgument.Text("reason", rollback.Error.Message)));
            }

            Refresh();
        }

        // What a consumable does and its cooldown for an item tooltip, or null for an item that
        // cannot be used.
        internal string UseLines(string definitionId)
        {
            return consumables != null && consumables.TryGet(definitionId, out var consumable)
                ? InventorySlotPresentation.ConsumableLines(texts, consumable, consumables.SecondsLeft(consumable))
                : null;
        }

        private void OnCorpseStateChanged()
        {
            var corpseOpen = corpseController?.State.ActiveView != null;
            if (corpseOpen && storageSource != InventoryStorageSource.Corpse)
            {
                OpenStorage(InventoryContextKind.Corpse, InventoryStorageSource.Corpse);
                return;
            }

            // The corpse closed, by the player, the server, or its expiry. The window closes
            // with it, and the game says why, such as that the corpse is empty.
            if (!corpseOpen && storageSource == InventoryStorageSource.Corpse)
            {
                CloseStorage(false);
                var corpse = corpseController.State;
                Say(corpse.Error != null ? corpse.Error.ToDisplayMessage(Texts) : corpse.Notice);
            }

            Refresh();
        }

        private void OnInventoryCapabilityOpened(RealtimeWorldActorCapability capability)
        {
            var context = ContextOf(capability.Kind);
            if (context == InventoryContextKind.None)
            {
                return;
            }

            if (context == InventoryContextKind.Vendor)
            {
                storage.SelectVendorCapability(capability.Id);
            }

            OpenStorage(context, InventoryStorageSource.Npc);
        }

        // Trade results arrive through the interaction state, and the window an NPC opened
        // closes when its interaction ends.
        private void OnWorldInteractionStateChanged()
        {
            if (storageSource == InventoryStorageSource.Npc
                && worldInteractionController?.State.ActiveInteraction == null)
            {
                CloseStorage(false);
                return;
            }

            if (storage != null && storage.Window.IsOpen)
            {
                Refresh();
            }
        }

        private void OnStorageRequested(InventoryContextKind context)
        {
            OpenStorage(context, InventoryStorageSource.Development);
        }

        private void BuildUi()
        {
            if (theme == null)
            {
                theme = UiTheme.Load(out _);
            }

            // The canvas draws the tooltip and the dragged item over every window; each window
            // has a canvas of its own in the Windows layer below.
            var canvasObject = UiCanvas.Create(transform, "InventoryCanvas", UiLayer.Tooltips, false).gameObject;
            dragCoordinator = canvasObject.AddComponent<InventoryDragCoordinator>();
            dragCoordinator.Configure(canvasObject.GetComponent<RectTransform>(), theme);
            dragCoordinator.WatchOtherDrag(otherDragRuns, otherDragHoldsPointer);
            dragCoordinator.DroppedOutside += OnDroppedOutside;
            dragCoordinator.DragStarted += OnDragStarted;
            dragCoordinator.DragEnded += OnDragEnded;
            if (inputFocus != null)
            {
                pointerCapture = () => dragCoordinator != null && dragCoordinator.CapturesPointer;
                inputFocus.AddCapture(pointerCapture);
            }

            // The root only groups the windows and draws nothing, so a click beside or between
            // them still reaches the world.
            root = UiFactory.Create("InventoryRoot", canvasObject.transform);
            UiFactory.Fill(root);
            tooltip = InventoryTooltipView.Create(theme, root, dragCoordinator);
            equipment = new EquipmentWindow(this, root);
            equipment.ShowPreview(characterPreview);
            inventory = new CharacterInventoryWindow(this, root);
            storage = new StorageWindow(this, root);
            equipment.Window.Place(new Vector2(0f, 1f), new Vector2(theme.ScreenMargin, -theme.WindowTop));
            inventory.Window.Place(new Vector2(1f, 1f), new Vector2(-theme.ScreenMargin, -theme.WindowTop));
            storage.Window.Place(
                new Vector2(1f, 1f),
                new Vector2(-(theme.ScreenMargin + inventory.Window.Rect.sizeDelta.x + theme.WindowGap), -theme.WindowTop));
            FitToCanvas();
            equipment.Window.CloseRequested += () => SetEquipmentOpen(false);
            inventory.Window.CloseRequested += () => SetInventoryOpen(false);
            storage.Window.CloseRequested += () => CloseStorage();
            tooltip.transform.SetAsLastSibling();
            dialog = windowManager.Dialog;
            equipment.Window.SetOpen(false);
            inventory.Window.SetOpen(false);
            storage.Window.SetOpen(false);
            equipment.Window.Attach(windowManager, UiLayer.Windows);
            inventory.Window.Attach(windowManager, UiLayer.Windows);
            storage.Window.Attach(windowManager, UiLayer.Windows);
        }

        // Gives the windows the room between the top at which they start and the bottom each
        // keeps, for the canvas size of now; true when the size changed since the last fit. The
        // body of a window scrolls beyond it.
        private bool FitToCanvas()
        {
            var size = root.rect.size;
            if (size == fittedSize)
            {
                return false;
            }

            fittedSize = size;
            foreach (var window in new[] { equipment.Window, inventory.Window, storage.Window })
            {
                window.SetMaximumHeight(size.y - BottomOf(window.Rect, size.x, theme) - theme.WindowTop);
            }

            return true;
        }

        // The bottom that a window placed on a canvas of the width keeps: Bottom when it stands
        // above the HUD's centre column or closer to it than the gap between windows, and
        // SideBottom when it stands beside it, where it covers nothing of the HUD's bars. A
        // window is as wide as its sizeDelta and placed by one anchor, as UiWindow.Place does.
        internal static float BottomOf(RectTransform window, float canvasWidth, UiTheme theme)
        {
            var left = (window.anchorMin.x * canvasWidth) + window.anchoredPosition.x - (window.pivot.x * window.sizeDelta.x);
            var right = left + window.sizeDelta.x;
            var center = canvasWidth * 0.5f;
            var clear = CombatHud.ColumnHalfWidth(theme) + theme.WindowGap;
            return right <= center - clear || left >= center + clear ? SideBottom : Bottom;
        }

        // The open windows fit their bodies to the room again, after the canvas size changed.
        private void FitOpenWindows()
        {
            foreach (var window in new[] { equipment.Window, inventory.Window, storage.Window })
            {
                if (window.IsOpen)
                {
                    window.FitBody();
                }
            }
        }

        private static InventoryContextKind ContextOf(RealtimeWorldActorCapabilityKind kind)
        {
            return kind switch
            {
                RealtimeWorldActorCapabilityKind.Bank => InventoryContextKind.Bank,
                RealtimeWorldActorCapabilityKind.RecoveryStorage => InventoryContextKind.RecoveryStorage,
                RealtimeWorldActorCapabilityKind.Vendor => InventoryContextKind.Vendor,
                _ => InventoryContextKind.None
            };
        }
    }
}
