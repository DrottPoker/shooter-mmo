using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The HUD's bars with the real inventory windows: the tooltip that a bar's slot shows stays
    // through an inventory change, an item dragged or carried from a window goes on the action
    // bar through the windows' own drag, a drag that ends any other way puts out the slot's
    // highlight, and the action bar's own slots drag only while a window is open.
    public sealed class ActionBarInventoryBridgeTests
    {
        private const string Healing = "potion.minor_healing";
        private const string Mana = "potion.minor_mana";
        private const string Ore = "fixture.ore";
        private const string HeavyStrike = "ability.heavy_strike";
        private const long KnownRevision = 5;

        private TextCatalog texts;
        private ClientAbilityCatalog abilityCatalog;
        private RealtimeHubHarness harness;
        private ApiClient api;
        private GameObject host;
        private GameObject eventSystemObject;
        private EventSystem eventSystem;
        private UiTheme theme;
        private AbilityClientController abilities;
        private InventoryClientController inventory;
        private InventoryWindows windows;
        private CombatHud hud;
        private GameMessageLog messages;
        private Guid characterId;
        private Guid healingId;
        private Guid oreId;
        private Guid bankManaId;

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            texts = FixtureTexts.CombatHud();
            abilityCatalog = AbilityBarTests.Load(texts);
        }

        [SetUp]
        public void SetUp()
        {
            theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
            harness = new RealtimeHubHarness();
            api = new ApiClient(5);
            harness.JoinSession();
            host = new GameObject("Interface", typeof(RectTransform));

            var manager = host.AddComponent<UiWindowManager>();
            manager.Initialize(theme, texts, null);
            var actionBarState = host.AddComponent<ActionBarClientController>();
            actionBarState.Initialize(harness.Hub.Combat, harness.Hub.Session);
            abilities = host.AddComponent<AbilityClientController>();
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);

            characterId = Guid.NewGuid();
            healingId = Guid.NewGuid();
            oreId = Guid.NewGuid();
            bankManaId = Guid.NewGuid();
            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Bar Holder" }, null);
            var session = harness.Hub.Session;
            var recovery = new ClientSessionRecovery(clientSession, session, new ClientNotices(() => 0f));
            inventory = host.AddComponent<InventoryClientController>();
            inventory.Initialize(api, harness.Hub.Items, session, clientSession, recovery, null, texts);
            inventory.State.SetCatalog(FixtureItemCatalog.Load());
            inventory.State.PrepareCharacter(characterId);
            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision, 3)), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            messages = new GameMessageLog();
            windows = host.AddComponent<InventoryWindows>();
            windows.Initialize(
                theme,
                manager,
                inventory,
                null,
                null,
                null,
                messages,
                null,
                texts,
                consumableSource: new ClientConsumables(abilityCatalog, abilities, null, null));
            windows.Begin();

            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { HeavyStrike, "", "", "", "", "", "", "", "", "" })));
            hud = host.AddComponent<CombatHud>();
            hud.Initialize(theme, null, null, abilities, abilityCatalog, inventory, null, null, null, null, null, null, null, windows, texts, actionBarState);
            hud.Begin();
            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                new[] { Healing, "", "", "", "", "", "", "", "", "" })));

            // The HUD's frame hands the windows' drag to the action bar's slots.
            hud.ActionBarHud.Update(default(CombatServerClock), abilities);
            harness.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            var sprites = new[] { hud.Bar.SweepSprite, hud.ActionBarRow.SweepSprite };
            Object.DestroyImmediate(host);
            foreach (var sprite in sprites.Where(sprite => sprite != null))
            {
                Object.DestroyImmediate(sprite);
            }

            Object.DestroyImmediate(eventSystemObject);
            api.Dispose();
            harness.Dispose();
        }

        // With every window closed, an inventory change, such as a use, keeps the tooltip of the
        // action slot under the pointer and gives it the new carried count; a slot of a window
        // gives up its own tooltip when the windows close.
        [Test]
        public void AnActionSlotKeepsItsTooltipThroughAnInventoryChange()
        {
            var slot = hud.ActionBarRow[0];
            slot.OnPointerEnter(Pointer());
            var tooltip = windows.Tooltip;
            Assert.That(tooltip.IsShownBy(slot), Is.True);
            Assert.That(tooltip.Text, Does.Contain("Carried 3"));
            Assert.That(windows.IsAnyOpen, Is.False);

            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision + 1, 1)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            hud.ActionBarHud.Update(default(CombatServerClock), abilities);

            Assert.That(tooltip.IsShownBy(slot), Is.True);
            Assert.That(tooltip.Text, Does.Contain("Carried 1"));
            Assert.That(tooltip.Text, Does.Not.Contain("Carried 3"));
            slot.OnPointerExit(Pointer());
            Assert.That(tooltip.IsShownBy(slot), Is.False);

            // A window's slot shows its tooltip through its trigger, which the closed windows hide.
            windows.SetInventoryOpen(true);
            var trigger = HealingSlot().GetComponent<InventoryTooltipTrigger>();
            Assert.That(trigger, Is.Not.Null);
            trigger.OnPointerEnter(Pointer());
            Assert.That(tooltip.IsShownBy(trigger), Is.True);
            windows.SetInventoryOpen(false);
            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision + 2, 2)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(tooltip.IsShownBy(trigger), Is.False);
        }

        // The tooltip of an ability slot stays through an inventory change too.
        [Test]
        public void AnAbilitySlotKeepsItsTooltipThroughAnInventoryChange()
        {
            var slot = hud.Bar[0];
            slot.OnPointerEnter(Pointer());
            var tooltip = windows.Tooltip;
            Assert.That(tooltip.IsShownBy(slot), Is.True);
            var text = tooltip.Text;
            Assert.That(text, Does.Contain("Heavy Strike"));

            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision + 1, 1)), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            Assert.That(tooltip.IsShownBy(slot), Is.True);
            Assert.That(tooltip.Text, Is.EqualTo(text));
        }

        // A consumable dragged from the Permanent Inventory goes on the slot it is dropped on as
        // one bar change; the stack stays where it was, and the drag ends without the question
        // whether to destroy it.
        [Test]
        public void AConsumableDraggedFromTheInventoryGoesOnTheSlot()
        {
            windows.SetInventoryOpen(true);
            var source = HealingSlot().GetComponent<InventoryDragSource>();
            var target = hud.ActionBarHud.ItemTarget(4);
            var droppedOutside = 0;
            windows.DragCoordinator.DroppedOutside += _ => droppedOutside++;
            var pointer = Pointer();

            source.OnBeginDrag(pointer);
            Assert.That(windows.DragCoordinator.IsDragging, Is.True);
            target.OnPointerEnter(pointer);
            Assert.That((target.ShowsValidDrop, hud.ActionBarRow[4].ItemDropHighlight.enabled), Is.EqualTo(((bool?)true, true)));
            target.OnDrop(pointer);
            source.OnEndDrag(pointer);

            Assert.That(SentBarIntents().Single().Slots, Is.EqualTo(new[] { Healing, "", "", "", Healing, "", "", "", "", "" }));
            Assert.That(windows.DragCoordinator.IsDragging, Is.False);
            Assert.That(droppedOutside, Is.Zero);
            Assert.That(windows.Dialog.IsOpen, Is.False, "No question whether to destroy the stack.");
            Assert.That(hud.ActionBarRow[4].ItemDropHighlight.enabled, Is.False);
            Assert.That(inventory.State.TryFindItem(healingId, out var item, out _), Is.True);
            Assert.That(item.Quantity, Is.EqualTo(3), "The stack stays where it was.");
            Assert.That(SentItemIntentCount(), Is.Zero);
            Assert.That(messages.Messages, Is.Empty);
        }

        // Any other item is refused with the reason on the windows' message log, and nothing is
        // sent.
        [Test]
        public void AnItemThatIsNoConsumableIsRefused()
        {
            windows.SetInventoryOpen(true);
            var source = windows.GetComponentsInChildren<ItemSlotView>(true)
                .Single(view => view.Spec.Item != null && view.Spec.Item.ItemInstanceId == oreId)
                .GetComponent<InventoryDragSource>();
            var target = hud.ActionBarHud.ItemTarget(4);
            var pointer = Pointer();

            source.OnBeginDrag(pointer);
            target.OnPointerEnter(pointer);
            Assert.That(target.ShowsValidDrop, Is.False);
            target.OnDrop(pointer);
            source.OnEndDrag(pointer);

            Assert.That(SentBarIntents(), Is.Empty);
            Assert.That(messages.Messages.Select(message => message.Text), Is.EqualTo(new[] { "That item cannot be placed on the action bar." }));
            Assert.That(windows.DragCoordinator.IsDragging, Is.False);
        }

        // A dragged payload names its definition wherever the item lies, so a consumable of the
        // Bank goes on the bar as one of the Permanent Inventory does; an unknown item names none.
        [Test]
        public void ADraggedItemOfTheBankNamesItsDefinition()
        {
            Assert.That(windows.TryGetDraggedDefinition(InventoryDragPayload.ForItem(bankManaId), out var definitionId), Is.True);
            Assert.That(definitionId, Is.EqualTo(Mana));
            Assert.That(windows.TryGetDraggedDefinition(InventoryDragPayload.ForItem(Guid.NewGuid()), out _), Is.False);

            var target = hud.ActionBarHud.ItemTarget(7);
            Assert.That(windows.DragCoordinator.TryBegin(InventoryDragPayload.ForItem(bankManaId), "Mana", null, "9", Pointer()), Is.True);
            target.OnDrop(Pointer());

            Assert.That(SentBarIntents().Single().Slots, Is.EqualTo(new[] { Healing, "", "", "", "", "", "", Mana, "", "" }));
            Assert.That(windows.DragCoordinator.IsDragging, Is.False);
        }

        // A click on a slot while a part of a stack rides the pointer puts it on that slot, as a
        // drop would, and uses nothing.
        [Test]
        public void AClickWhileAPartIsCarriedPutsItOnTheSlot()
        {
            Assert.That(windows.DragCoordinator.BeginCarry(InventoryDragPayload.ForItem(healingId).WithQuantity(1), "Healing", null, "1", Vector2.zero), Is.True);

            hud.ActionBarRow[2].OnPointerClick(Pointer());

            Assert.That(SentBarIntents().Single().Slots, Is.EqualTo(new[] { Healing, "", Healing, "", "", "", "", "", "", "" }));
            Assert.That(SentItemIntentCount(), Is.Zero, "The click used nothing.");
            Assert.That(windows.DragCoordinator.IsCarrying, Is.False);
        }

        // A slot's highlight goes out when the drag or the carry under the pointer ends without
        // it, as Escape or a right click ends them.
        [Test]
        public void TheSlotHighlightGoesOutWhenTheDragEndsElsewhere()
        {
            var target = hud.ActionBarHud.ItemTarget(3);
            var highlight = hud.ActionBarRow[3].ItemDropHighlight;
            Assert.That(windows.DragCoordinator.TryBegin(InventoryDragPayload.ForItem(healingId), "Healing", null, "3", Pointer()), Is.True);
            target.OnPointerEnter(Pointer());
            Assert.That(highlight.enabled, Is.True);

            windows.DragCoordinator.Cancel();
            Assert.That(highlight.enabled, Is.False);

            Assert.That(windows.DragCoordinator.BeginCarry(InventoryDragPayload.ForItem(healingId).WithQuantity(1), "Healing", null, "1", Vector2.zero), Is.True);
            target.OnPointerEnter(Pointer());
            Assert.That(highlight.enabled, Is.True);
            hud.ActionBarRow[3].OnPointerClick(new PointerEventData(eventSystem) { button = PointerEventData.InputButton.Right });
            Assert.That(windows.DragCoordinator.IsCarrying, Is.True, "Only the windows' slots cancel a carry on a right click.");
            windows.DragCoordinator.Cancel();
            Assert.That(highlight.enabled, Is.False);
            Assert.That(SentBarIntents(), Is.Empty);
        }

        // The action bar's slots drag only while an inventory window is open, so a fight never
        // rearranges the bar by accident; a drag that runs ends without a change when the last
        // window closes, and goes on while another window stays open.
        [Test]
        public void TheSlotsDragOnlyWhileAnInventoryWindowIsOpen()
        {
            var source = hud.ActionBarRow[0].GetComponent<AbilityDragSource>();
            Assert.That(windows.IsAnyOpen, Is.False);
            var pointer = Pointer();
            pointer.pointerDrag = source.gameObject;
            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.Null, "Every window is closed, so the slot has no drag.");
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False);

            windows.SetInventoryOpen(true);
            windows.SetEquipmentOpen(true);
            hud.ActionBarHud.Update(default(CombatServerClock), abilities);
            pointer = Pointer();
            pointer.pointerDrag = source.gameObject;
            source.OnInitializePotentialDrag(pointer);
            Assert.That(pointer.pointerDrag, Is.SameAs(source.gameObject));
            source.OnBeginDrag(pointer);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True);
            Assert.That(hud.AbilityDrag.ActivePayload.Bar, Is.EqualTo(SlotBarKind.Action));

            windows.SetEquipmentOpen(false);
            hud.ActionBarHud.Update(default(CombatServerClock), abilities);
            Assert.That(hud.AbilityDrag.IsDragging, Is.True, "The Inventory window is still open.");

            windows.SetInventoryOpen(false);
            hud.ActionBarHud.Update(default(CombatServerClock), abilities);
            Assert.That(hud.AbilityDrag.IsDragging, Is.False, "The last window closed.");
            source.OnEndDrag(pointer);
            Assert.That(SentBarIntents(), Is.Empty);
        }

        private PointerEventData Pointer()
        {
            return new PointerEventData(eventSystem) { button = PointerEventData.InputButton.Left };
        }

        private ItemSlotView HealingSlot()
        {
            return windows.GetComponentsInChildren<ItemSlotView>(true)
                .Single(view => view.Spec.Item != null && view.Spec.Item.ItemInstanceId == healingId);
        }

        private CharacterInventorySnapshot Snapshot(long revision, int healing)
        {
            var bagItem = new InventoryItem(Guid.NewGuid(), "fixture.pack", 1, 1, Array.Empty<InventoryPolicy>());
            return new CharacterInventorySnapshot(
                characterId,
                inventory.State.Catalog.Revision,
                revision,
                Container(
                    "permanent_inventory",
                    (0, new InventoryItem(healingId, Healing, healing, 1, Array.Empty<InventoryPolicy>())),
                    (1, new InventoryItem(oreId, Ore, 3, 1, Array.Empty<InventoryPolicy>()))),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, bagItem)
                },
                new EquippedBagInventory(bagItem, Container("bag_contents")),
                Container("bank", (0, new InventoryItem(bankManaId, Mana, 9, 1, Array.Empty<InventoryPolicy>()))),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                100,
                200,
                InventorySnapshotMapper.CalculateLoadRatioBasisPoints(100, 200),
                EncumbranceRules.CalculateMovementMultiplierBasisPoints(100, 200),
                75);
        }

        private static InventoryContainer Container(string type, params (int SlotIndex, InventoryItem Item)[] items)
        {
            return new InventoryContainer(
                Guid.NewGuid(),
                type,
                1,
                8,
                Enumerable.Range(0, 8)
                    .Select(index => new InventorySlot(
                        index,
                        "general",
                        Array.Empty<string>(),
                        items.FirstOrDefault(entry => entry.SlotIndex == index).Item))
                    .ToArray());
        }

        private int SentItemIntentCount()
        {
            return harness.Transport.Sent.Count(sent =>
                RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                && type == RealtimeMessageType.ItemOperationIntent);
        }

        private IReadOnlyList<RealtimeActionBarIntent> SentBarIntents()
        {
            var intents = new List<RealtimeActionBarIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.ActionBarIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeActionBarIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
        }
    }
}
