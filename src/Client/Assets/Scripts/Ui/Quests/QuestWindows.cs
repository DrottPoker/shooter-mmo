using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Quests;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Quests;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The quest windows: the quest dialog that a quest NPC opens, the quest log that L opens, and
    // the tracker at the right edge of the screen. The dialog shows what the NPC can do for the
    // player now, and for the chosen entry its text, objectives, and rewards with the action that
    // answers it; it closes with the interaction. They read the quest state, the inventory, and
    // the open interaction, send every action through the interaction or the quest controller,
    // and own no quest rule. A QuestNoticeFeed writes the notices of every committed quest change
    // into the game messages. The dialog and the log stand on the window manager's stack in the
    // Windows layer; the quest canvas itself draws only the tracker, in the QuestTracker layer.
    // Each grows down at most to the bottom that HudWindowRoom gives its place, for the canvas
    // size of the moment, and its body scrolls beyond that.
    [DisallowMultipleComponent]
    public sealed class QuestWindows : MonoBehaviour
    {
        public const string DialogWindowName = "QuestDialogWindow";

        public const float DialogWidth = 460f;

        private UiTheme theme;
        private UiWindowManager windowManager;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private QuestClientController quests;
        private InventoryClientController inventory;
        private WorldInteractionClientController interaction;
        private GameMessageLog messages;
        private InventoryWindows inventoryWindows;
        private QuestNoticeFeed notices;
        private UiWindow dialog;
        private QuestLogWindow log;
        private QuestTracker tracker;
        private readonly Dictionary<string, int> trackedItems = new Dictionary<string, int>(StringComparer.Ordinal);
        private UiDialog confirmation;
        private RectTransform root;
        private Vector2 fittedSize = new Vector2(-1f, -1f);
        private bool placedBesideEquipment;
        private string npcActorId = string.Empty;
        private Guid dialogInteractionSessionId;
        private QuestDialogEntry selected;
        private string rewardChoice = string.Empty;

        public UiWindow Dialog
        {
            get { return dialog; }
        }

        public bool IsDialogOpen
        {
            get { return dialog != null && dialog.IsOpen; }
        }

        public UiWindow Log
        {
            get { return log?.Window; }
        }

        public bool IsLogOpen
        {
            get { return log != null && log.IsOpen; }
        }

        // The tracker's lines as it shows them, empty without active quests.
        public string TrackerText
        {
            get { return tracker != null && tracker.Panel.gameObject.activeSelf ? tracker.Text : string.Empty; }
        }

        // The window manager's dialog, which asks whether to abandon a quest.
        public UiDialog Confirmation
        {
            get { return confirmation; }
        }

        // Called by the composition root before the component is activated. The inventory
        // windows tell where the Equipment window stands, which the dialog and the log keep clear.
        public void Initialize(
            UiTheme uiTheme,
            UiWindowManager manager,
            QuestClientController questController,
            InventoryClientController inventoryController,
            WorldInteractionClientController worldInteraction,
            GameMessageLog gameMessages,
            TextCatalog uiTexts,
            InventoryWindows inventoryWindowsBeside = null)
        {
            theme = uiTheme;
            windowManager = manager != null ? manager : throw new ArgumentNullException(nameof(manager));
            texts = uiTexts ?? throw new ArgumentNullException(nameof(uiTexts));
            quests = questController;
            inventory = inventoryController;
            interaction = worldInteraction;
            messages = gameMessages;
            inventoryWindows = inventoryWindowsBeside;
        }

        public void SetLogOpen(bool open)
        {
            if (log == null)
            {
                return;
            }

            log.Window.SetOpen(open);
            if (open)
            {
                FitWhenResized();
                quests?.EnsureLoaded();
                RefreshLog();
            }
        }

        // Opens the dialog for the NPC of the open interaction.
        public void OpenDialog()
        {
            var active = interaction?.State.ActiveInteraction;
            if (dialog == null || active == null || !interaction.TryGetActiveActor(out var actor))
            {
                return;
            }

            npcActorId = actor.ActorDefinitionId;
            dialogInteractionSessionId = active.InteractionSessionId;
            selected = null;
            rewardChoice = string.Empty;

            // A message of an earlier action belongs to that action, not to this dialog.
            interaction.State.ClearMessage();
            dialog.SetTitle(actor.DisplayName);
            dialog.SetOpen(true);
            dialog.Focus();
            FitWhenResized();
            quests?.EnsureLoaded();
            Refresh();
        }

        public void CloseDialog()
        {
            selected = null;
            rewardChoice = string.Empty;
            if (dialog != null)
            {
                dialog.SetOpen(false);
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
            BuildUi();
            windowManager.SetCommand(UiCommand.ToggleQuestLog, ToggleLog);
            if (quests != null)
            {
                // The quest log may have loaded before the windows, so the notices start from
                // it now.
                notices = new QuestNoticeFeed(quests.State, inventory?.State, Say);
                quests.State.Changed += OnQuestStateChanged;
                quests.IntentChanged += RefreshLog;
                quests.QuestDropped += OnQuestDropped;
            }

            if (inventory != null)
            {
                inventory.State.Changed += OnInventoryChanged;
            }

            if (interaction != null)
            {
                interaction.State.Changed += OnInteractionChanged;
                interaction.QuestCapabilityOpened += OnQuestCapabilityOpened;
            }
        }

        private void OnDestroy()
        {
            notices?.Dispose();
            if (windowManager != null)
            {
                windowManager.ClearCommand(UiCommand.ToggleQuestLog, ToggleLog);
            }

            if (confirmation != null)
            {
                confirmation.CloseFor(this);
            }

            if (quests != null)
            {
                quests.State.Changed -= OnQuestStateChanged;
                quests.IntentChanged -= RefreshLog;
                quests.QuestDropped -= OnQuestDropped;
            }

            if (inventory != null)
            {
                inventory.State.Changed -= OnInventoryChanged;
            }

            if (interaction != null)
            {
                interaction.State.Changed -= OnInteractionChanged;
                interaction.QuestCapabilityOpened -= OnQuestCapabilityOpened;
            }
        }

        private void Update()
        {
            if (dialog == null)
            {
                return;
            }

            if (IsEquipmentOpen != placedBesideEquipment)
            {
                PlaceWindows();
            }
            else if (IsDialogOpen || IsLogOpen)
            {
                // A window that is open while the screen changes its size fits the new room.
                FitWhenResized();
            }
        }

        // L.
        private void ToggleLog()
        {
            SetLogOpen(!IsLogOpen);
        }

        private void Abandon(QuestLogActiveEntry entry)
        {
            if (entry == null || confirmation == null)
            {
                return;
            }

            var questId = entry.Quest.Id;
            confirmation.AskConfirmation(
                this,
                T("ui/quests/abandon-heading"),
                T("ui/quests/abandon-question", MessageArgument.Text("quest", entry.Quest.Title)),
                T("ui/quests/abandon"),
                () =>
                {
                    if (!quests.TryAbandon(questId, out var error))
                    {
                        Say(new[] { error });
                    }
                });
        }

        private void RefreshLog()
        {
            if (log == null || quests == null)
            {
                return;
            }

            log.Refresh(
                quests.State,
                QuestCarriedItems.Counter(inventory?.State),
                quests.HasPendingIntent,
                quests.LastAbandonError);
        }

        private void RefreshTracker()
        {
            if (tracker != null && quests != null)
            {
                // The tracker reads the log's entire active list, including quests beyond its visible limit.
                trackedItems.Clear();
                tracker.Refresh(quests.State, TrackCarriedCount);
            }
        }

        private void OnQuestCapabilityOpened(RealtimeWorldActorCapability capability)
        {
            OpenDialog();
        }

        // The dialog belongs to one interaction and closes when it ends.
        private void OnInteractionChanged()
        {
            if (!IsDialogOpen)
            {
                return;
            }

            var active = interaction.State.ActiveInteraction;
            if (active == null || active.InteractionSessionId != dialogInteractionSessionId)
            {
                CloseDialog();
                return;
            }

            Refresh();
        }

        private void OnQuestStateChanged()
        {
            Refresh();
            RefreshLog();
            RefreshTracker();
        }

        private void OnQuestDropped(RealtimeQuestDropInCorpse drop)
        {
            Say(new[] { QuestNotices.ForDrop(drop, quests.State.Catalog, ItemName) });
        }

        private int TrackCarriedCount(string itemId)
        {
            var count = CarriedCount(itemId);
            trackedItems[itemId] = count;
            return count;
        }

        private int CarriedCount(string itemId)
        {
            var state = inventory?.State;
            return QuestCarriedItems.Count(state?.ConfirmedSnapshot, state?.Catalog, itemId);
        }

        private void OnInventoryChanged()
        {
            // Offers and reward capacity in the NPC dialog depend on the whole inventory.
            Refresh();
            foreach (var item in trackedItems)
            {
                if (CarriedCount(item.Key) != item.Value)
                {
                    RefreshLog();
                    RefreshTracker();
                    return;
                }
            }
        }

        private bool IsEquipmentOpen
        {
            get { return inventoryWindows != null && inventoryWindows.IsEquipmentOpen && inventoryWindows.Equipment != null; }
        }

        // The dialog stands at the left screen edge, or beside the Equipment window while that is
        // open, since the Equipment window stands there too and draws over this canvas; the log
        // stands beside the dialog.
        private void PlaceWindows()
        {
            placedBesideEquipment = IsEquipmentOpen;
            var left = theme.ScreenMargin
                + (placedBesideEquipment ? inventoryWindows.Equipment.Rect.sizeDelta.x + theme.WindowGap : 0f);
            dialog.Place(new Vector2(0f, 1f), new Vector2(left, -theme.WindowTop));
            log.Window.Place(new Vector2(0f, 1f), new Vector2(left + DialogWidth + theme.WindowGap, -theme.WindowTop));

            // A window's bottom depends on where it stands.
            FitToCanvas();
        }

        // Fits the windows again when the canvas size changed since the last fit.
        private void FitWhenResized()
        {
            if (root.rect.size != fittedSize)
            {
                FitToCanvas();
            }
        }

        // Gives the dialog and the log the room between the top at which they start and the
        // bottom each keeps at its place, for the canvas size of now; an open one fits its body
        // to it, and the body scrolls beyond it.
        private void FitToCanvas()
        {
            fittedSize = root.rect.size;
            HudWindowRoom.Fit(dialog, fittedSize, theme);
            HudWindowRoom.Fit(log.Window, fittedSize, theme);
        }

        private void Say(IReadOnlyList<string> notices)
        {
            if (messages == null)
            {
                return;
            }

            foreach (var notice in notices)
            {
                messages.Add(notice, Time.unscaledTime);
            }
        }

        private void Refresh()
        {
            if (!IsDialogOpen || quests == null || interaction == null)
            {
                return;
            }

            UiFactory.ClearChildren(dialog.Body);
            UiFactory.ClearChildren(dialog.Footer);
            var state = quests.State;
            if (!state.IsReady)
            {
                AddParagraph(QuestLogWindow.StatusText(state, texts), theme.MutedTextColor);
                dialog.FitBody();
                return;
            }

            var carried = QuestCarriedItems.Counter(inventory?.State);
            var entries = QuestDialogEntries.For(
                npcActorId,
                state,
                carried,
                QuestCarriedItems.OwnedQuestGrantCounter(inventory?.State));
            if (selected != null)
            {
                selected = entries.FirstOrDefault(entry => IsSameEntry(entry, selected));
                if (selected == null)
                {
                    rewardChoice = string.Empty;
                }
            }

            if (selected == null)
            {
                BuildList(entries);
            }
            else
            {
                BuildDetail(selected, carried);
            }

            var interactionState = interaction.State;
            if (!string.IsNullOrEmpty(interactionState.LastErrorCode) && !string.IsNullOrWhiteSpace(interactionState.LastMessage))
            {
                AddParagraph(interactionState.LastMessage, theme.DangerColor);
            }

            dialog.FitBody();
        }

        private void BuildList(IReadOnlyList<QuestDialogEntry> entries)
        {
            if (entries.Count == 0)
            {
                AddParagraph(T("ui/quests/dialog-nothing"), theme.MutedTextColor);
                return;
            }

            foreach (var entry in entries)
            {
                var chosen = entry;
                UiFactory.Button(
                    theme,
                    dialog.Body,
                    MarkerOf(entry.Kind) + "  " + LabelOf(entry),
                    () => Select(chosen),
                    entry.Kind == QuestDialogEntryKind.InProgress ? UiButtonTone.Normal : UiButtonTone.Primary);
            }
        }

        private void BuildDetail(QuestDialogEntry entry, Func<string, int> carried)
        {
            var quest = entry.Quest;
            UiFactory.SectionHeading(theme, dialog.Body, quest.Title, null, out _);
            AddParagraph(TextOf(entry, carried), theme.TextColor);

            // Read before the objectives, so a player sees it before accepting; AddParagraph
            // adds nothing for a quest without a recommendation.
            AddParagraph(QuestDialogEntries.RecommendedGearPowerText(quest, texts), theme.MutedTextColor);

            var objectives = entry.Kind == QuestDialogEntryKind.Offer
                ? QuestProgress.OfferedObjectives(quest, carried)
                : QuestProgress.CurrentObjectives(quest, entry.Active, carried);
            if (objectives.Count > 0)
            {
                UiFactory.SectionHeading(theme, dialog.Body, T("ui/quests/objectives"), null, out _);
                foreach (var line in objectives)
                {
                    AddParagraph(line.Text, line.IsComplete ? theme.MutedTextColor : theme.TextColor);
                }
            }

            if (entry.Kind is QuestDialogEntryKind.Offer or QuestDialogEntryKind.TurnIn or QuestDialogEntryKind.InProgress)
            {
                BuildRewards(quest, entry.Kind == QuestDialogEntryKind.TurnIn);
            }

            var idle = interaction.State.PendingOperationId == Guid.Empty;
            UiFactory.Button(theme, dialog.Footer, T("ui/quests/back"), Back);
            switch (entry.Kind)
            {
                case QuestDialogEntryKind.Offer:
                    AddAction(T("ui/quests/accept"), idle, () => Send(RealtimeCapabilityActionKind.AcceptQuest, string.Empty, string.Empty));
                    break;
                case QuestDialogEntryKind.TurnIn:
                    var needsChoice = quest.RewardChoiceItems != null && quest.RewardChoiceItems.Length > 0;
                    var rewardsFit = QuestRewardFit.Fits(
                        quest,
                        rewardChoice,
                        inventory?.State.ConfirmedSnapshot,
                        inventory?.State.Catalog,
                        out var noRoom);
                    if (!rewardsFit)
                    {
                        AddParagraph(noRoom, theme.DangerColor);
                    }

                    AddAction(
                        T("ui/quests/complete"),
                        idle && rewardsFit && (!needsChoice || !string.IsNullOrEmpty(rewardChoice)),
                        () => Send(RealtimeCapabilityActionKind.TurnInQuest, string.Empty, needsChoice ? rewardChoice : string.Empty));
                    break;
                case QuestDialogEntryKind.TalkTo:
                    AddAction(T("ui/quests/continue"), idle, () => Send(RealtimeCapabilityActionKind.TalkToQuestNpc, entry.Objective.Id, string.Empty));
                    break;
                case QuestDialogEntryKind.Deliver:
                    AddAction(
                        T("ui/quests/hand-over"),
                        idle && QuestDialogEntries.CanHandOver(entry, carried),
                        () => Send(RealtimeCapabilityActionKind.DeliverQuestItems, entry.Objective.Id, string.Empty));
                    break;
                case QuestDialogEntryKind.LostStartItems:
                    AddAction(T("ui/quests/ask-again"), idle, () => Send(RealtimeCapabilityActionKind.RegrantQuestItems, string.Empty, string.Empty));
                    break;
            }
        }

        private void BuildRewards(QuestDefinition quest, bool choosing)
        {
            var items = quest.RewardItems ?? Array.Empty<QuestItemQuantityDefinition>();
            var choices = quest.RewardChoiceItems ?? Array.Empty<QuestItemQuantityDefinition>();
            if (quest.RewardGold <= 0 && items.Length == 0 && choices.Length == 0)
            {
                return;
            }

            UiFactory.SectionHeading(theme, dialog.Body, T("ui/quests/rewards"), null, out _);
            if (quest.RewardGold > 0)
            {
                AddParagraph(
                    T(
                        "ui/common/currency-amount",
                        MessageArgument.Text("amount", quest.RewardGold.ToString()),
                        MessageArgument.TextKey("currency", TextKeys.CurrencyName())),
                    theme.GoldTextColor);
            }

            foreach (var item in items)
            {
                AddParagraph(ItemText(item), theme.TextColor);
            }

            if (choices.Length == 0)
            {
                return;
            }

            AddParagraph(T("ui/quests/choose-one"), theme.MutedTextColor);
            foreach (var choice in choices)
            {
                var definitionId = choice.DefinitionId;
                if (!choosing)
                {
                    AddParagraph(ItemText(choice), theme.TextColor);
                    continue;
                }

                var chosen = string.Equals(rewardChoice, definitionId, StringComparison.Ordinal);
                UiFactory.Button(
                    theme,
                    dialog.Body,
                    (chosen ? "> " : string.Empty) + ItemText(choice),
                    () =>
                    {
                        rewardChoice = definitionId;
                        Refresh();
                    },
                    chosen ? UiButtonTone.Primary : UiButtonTone.Normal);
            }
        }

        private void Select(QuestDialogEntry entry)
        {
            selected = entry;
            rewardChoice = string.Empty;
            interaction.State.ClearMessage();
            Refresh();
        }

        private void Back()
        {
            selected = null;
            rewardChoice = string.Empty;
            interaction.State.ClearMessage();
            Refresh();
        }

        private void Send(RealtimeCapabilityActionKind action, string objectiveId, string choice)
        {
            if (selected == null)
            {
                return;
            }

            if (!interaction.TryExecuteQuestAction(action, selected.Quest.Id, objectiveId, choice, out var error))
            {
                interaction.State.SetLocalError("quest_action_unavailable", error);
            }
        }

        private void AddAction(string label, bool enabled, Action onClick)
        {
            var button = UiFactory.Button(theme, dialog.Footer, label, onClick, UiButtonTone.Primary);
            button.interactable = enabled;
        }

        private void AddParagraph(string text, Color color)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var paragraph = UiFactory.BodyText(theme, dialog.Body, "Text", theme.BodySize, color, TextAlignmentOptions.TopLeft, text);
            paragraph.textWrappingMode = TextWrappingModes.Normal;
        }

        private string TextOf(QuestDialogEntry entry, Func<string, int> carried)
        {
            switch (entry.Kind)
            {
                case QuestDialogEntryKind.Offer:
                    return entry.Quest.OfferText;
                case QuestDialogEntryKind.TurnIn:
                    return entry.Quest.CompletionText;
                case QuestDialogEntryKind.TalkTo:
                    return string.IsNullOrWhiteSpace(entry.Objective.Line) ? entry.Quest.ProgressText : entry.Objective.Line;
                case QuestDialogEntryKind.Deliver:
                    return T(
                        "ui/quests/deliver-text",
                        MessageArgument.Text(
                            "items",
                            ItemText(new QuestItemQuantityDefinition
                            {
                                DefinitionId = entry.Objective.ItemId,
                                Quantity = QuestDialogEntries.RemainingDelivery(entry)
                            })),
                        MessageArgument.Text("carried", carried(entry.Objective.ItemId).ToString()));
                case QuestDialogEntryKind.LostStartItems:
                    return T(
                        "ui/quests/lost-items-text",
                        MessageArgument.Text("items", string.Join(", ", entry.Quest.StartItems.Select(ItemText))));
                default:
                    return entry.Quest.ProgressText;
            }
        }

        private string LabelOf(QuestDialogEntry entry)
        {
            switch (entry.Kind)
            {
                case QuestDialogEntryKind.TurnIn:
                    return T("ui/quests/label-complete", MessageArgument.Text("quest", entry.Quest.Title));
                case QuestDialogEntryKind.TalkTo:
                case QuestDialogEntryKind.Deliver:
                    return T(
                        "ui/quests/label-objective",
                        MessageArgument.Text("quest", entry.Quest.Title),
                        MessageArgument.Text("objective", entry.Objective.Text));
                case QuestDialogEntryKind.LostStartItems:
                    return T("ui/quests/label-lost-items", MessageArgument.Text("quest", entry.Quest.Title));
                case QuestDialogEntryKind.InProgress:
                    return T("ui/quests/label-in-progress", MessageArgument.Text("quest", entry.Quest.Title));
                default:
                    return entry.Quest.Title;
            }
        }

        // The marker that the quest windows and the NPC markers share: ! for a quest to accept,
        // ? for something to finish here.
        private static string MarkerOf(QuestDialogEntryKind kind)
        {
            return kind is QuestDialogEntryKind.Offer or QuestDialogEntryKind.LostStartItems ? "!" : "?";
        }

        private string ItemText(QuestItemQuantityDefinition item)
        {
            var name = ItemName(item.DefinitionId);
            return item.Quantity > 1
                ? T(
                    "ui/common/item-quantity",
                    MessageArgument.Text("quantity", item.Quantity.ToString()),
                    MessageArgument.Text("item", name))
                : name;
        }

        // A text of the client's own, with its named values filled in.
        private string T(string key, params MessageArgument[] arguments)
        {
            return texts.Format(key, arguments);
        }

        private string ItemName(string definitionId)
        {
            var catalog = inventory?.State.Catalog;
            return catalog != null ? catalog.GetDisplayName(definitionId) : definitionId;
        }

        private static bool IsSameEntry(QuestDialogEntry entry, QuestDialogEntry other)
        {
            return entry.Kind == other.Kind
                && string.Equals(entry.Quest.Id, other.Quest.Id, StringComparison.Ordinal)
                && string.Equals(entry.Objective?.Id, other.Objective?.Id, StringComparison.Ordinal);
        }

        private void BuildUi()
        {
            if (theme == null)
            {
                theme = UiTheme.Load(out _);
            }

            // The canvas draws the tracker, which takes no clicks; the dialog and the log have
            // canvases of their own in the Windows layer.
            var canvas = UiCanvas.Create(transform, "QuestCanvas", UiLayer.QuestTracker, false);

            // The root only groups the windows and draws nothing, so a click beside them still
            // reaches the world.
            root = UiFactory.Create("QuestRoot", canvas.transform);
            UiFactory.Fill(root);
            tracker = new QuestTracker(theme, texts, root);
            dialog = UiWindow.Create(theme, root, DialogWindowName, null, T("ui/quests/dialog-title"), DialogWidth);
            dialog.CloseRequested += CloseDialog;
            dialog.SetOpen(false);
            dialog.Attach(windowManager, UiLayer.Windows);
            // The log stands beside the dialog, so both show at once.
            log = new QuestLogWindow(theme, texts, root, Abandon, RefreshLog);
            log.Window.CloseRequested += () => SetLogOpen(false);
            log.Window.Attach(windowManager, UiLayer.Windows);
            PlaceWindows();
            confirmation = windowManager.Dialog;
            RefreshTracker();
        }
    }
}
