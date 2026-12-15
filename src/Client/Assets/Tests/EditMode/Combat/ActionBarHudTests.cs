using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The action bar of the HUD: its slots show the items of the bar the worker sent, with the
    // carried count of each, dim an item the character carries none of, and sweep with the
    // cooldown of the item's group. A press uses the slot's item through the inventory, says on
    // the message line when the character carries none of it, and sends nothing for an empty
    // slot or a dead character. A consumable dropped from the inventory goes on the slot it lands
    // on, any other item is refused with a reason, and the slots move, swap, and empty by their
    // own drag, which never takes a payload of the ability bar.
    public sealed class ActionBarHudTests
    {
        private const string Healing = "potion.minor_healing";
        private const string Mana = "potion.minor_mana";
        private const long KnownRevision = 5;
        private const int TickRate = 30;

        private TextCatalog texts;
        private ClientAbilityCatalog abilityCatalog;
        private RealtimeHubHarness harness;
        private ApiClient api;
        private GameObject host;
        private UiTheme theme;
        private ActionBarClientController controller;
        private AbilityClientController abilities;
        private InventoryClientController inventory;
        private HudSlotBarView row;
        private ActionBarHud actionBar;
        private Guid characterId;
        private bool dead;
        private readonly List<string> said = new List<string>();

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            texts = FixtureTexts.CombatHud();
            abilityCatalog = AbilityBarTests.Load(texts);
        }

        [SetUp]
        public void SetUp()
        {
            said.Clear();
            dead = false;
            theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            harness = new RealtimeHubHarness();
            api = new ApiClient(5);
            harness.JoinSession();
            host = new GameObject("ActionBarHud", typeof(RectTransform));
            ((RectTransform)host.transform).sizeDelta = new Vector2(1920f, 1080f);

            controller = host.AddComponent<ActionBarClientController>();
            controller.Initialize(harness.Hub.Combat, harness.Hub.Session);
            abilities = host.AddComponent<AbilityClientController>();
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);

            characterId = Guid.NewGuid();
            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Bar Holder" }, null);
            var session = harness.Hub.Session;
            var recovery = new ClientSessionRecovery(clientSession, session, new ClientNotices(() => 0f));
            inventory = host.AddComponent<InventoryClientController>();
            inventory.Initialize(api, harness.Hub.Items, session, clientSession, recovery, null, texts);
            var itemCatalog = FixtureItemCatalog.Load();
            inventory.State.SetCatalog(itemCatalog);
            inventory.State.PrepareCharacter(characterId);
            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision, 3)), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            var drag = host.AddComponent<AbilityDragCoordinator>();
            drag.Configure(theme, () => (RectTransform)host.transform);
            row = HudSlotBarView.Create(theme, host.transform, CombatHud.ActionBarBottom, HudSlotBarView.ActionBarName, "ActionSlot", ActionBar.KeyLabel);
            actionBar = new ActionBarHud(
                row,
                controller,
                inventory,
                new ClientConsumables(abilityCatalog, abilities, null, null),
                null,
                drag,
                texts,
                said.Add,
                () => null,
                () => dead);
            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                new[] { Healing, "", Mana, "", "", "", "", "", "", "" })));
            harness.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            actionBar.Dispose();
            if (row != null && row.SweepSprite != null)
            {
                Object.DestroyImmediate(row.SweepSprite);
            }

            Object.DestroyImmediate(host);
            api.Dispose();
            harness.Dispose();
        }

        // A filled slot shows its key, its item, and the carried count, also 0, which dims it; an
        // empty slot shows no count; a death makes every filled slot unavailable.
        [Test]
        public void TheSlotsShowTheItemsTheirCountsAndTheirKeys()
        {
            Assert.That(
                Enumerable.Range(0, ActionBar.SlotCount).Select(index => row[index].KeyLabel),
                Is.EqualTo(new[] { "S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "S9", "S0" }));
            // The item's icon, or without one its initials.
            var icon = inventory.State.Catalog.LoadIcon(Healing);
            Assert.That(row[0].IconSprite, Is.SameAs(icon));
            Assert.That(row[0].Initials, icon != null ? Is.Empty : Is.Not.Empty);
            Assert.That((row[1].IconSprite, row[1].Initials), Is.EqualTo(((Sprite)null, string.Empty)));
            Assert.That((row[0].CountText, row[1].CountText, row[2].CountText), Is.EqualTo(("3", string.Empty, "0")));

            actionBar.Update(default(CombatServerClock), abilities);
            Assert.That(
                (actionBar.SlotState(0).Status, actionBar.SlotState(1).Status, actionBar.SlotState(2).Status),
                Is.EqualTo((AbilitySlotStatus.Ready, AbilitySlotStatus.Empty, AbilitySlotStatus.Unavailable)));
            Assert.That((row[0].IsDimmed, row[2].IsDimmed), Is.EqualTo((false, true)));

            // The count follows the inventory as the windows show it, without a new bar.
            Assert.That(inventory.State.ApplyFull(Snapshot(KnownRevision + 1, 1, manaInBag: 2)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That((row[0].CountText, row[2].CountText), Is.EqualTo(("1", "2")));
            actionBar.Update(default(CombatServerClock), abilities);
            Assert.That(actionBar.SlotState(2).Status, Is.EqualTo(AbilitySlotStatus.Ready));

            dead = true;
            actionBar.Update(default(CombatServerClock), abilities);
            Assert.That(
                (actionBar.SlotState(0).Status, actionBar.SlotState(1).Status),
                Is.EqualTo((AbilitySlotStatus.Unavailable, AbilitySlotStatus.Empty)));
        }

        // Both potions share their cooldown group, so both slots sweep with its seconds; the
        // states take no allocation per frame.
        [Test]
        public void EveryItemOfACooldownGroupSweepsTogether()
        {
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                1000,
                0,
                Array.Empty<RealtimeAbilityCooldown>(),
                new[] { new RealtimeConsumableCooldown("potion", 1000 + (30 * TickRate)) })));
            var clock = new CombatServerClock(1000, 0f, TickRate);

            actionBar.Update(clock, abilities);

            foreach (var slotIndex in new[] { 0, 2 })
            {
                var state = actionBar.SlotState(slotIndex);
                Assert.That(state.Status, Is.EqualTo(AbilitySlotStatus.OnCooldown), slotIndex.ToString());
                Assert.That(state.RemainingSeconds, Is.EqualTo(30f).Within(0.01f));
                Assert.That(state.Fraction, Is.EqualTo(0.5f).Within(0.01f), "30 of the potions' 60 seconds are left.");
                Assert.That(row[slotIndex].SecondsText, Is.EqualTo("30"));
            }

            Assert.That(actionBar.SlotState(1).Status, Is.EqualTo(AbilitySlotStatus.Empty));
            actionBar.Update(new CombatServerClock(1000, 0.5f, TickRate), abilities);
            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    // Within one whole second, which keeps its text.
                    for (var step = 0; step < 20; step++)
                    {
                        actionBar.Update(new CombatServerClock(1000, 0.1f + (step * 0.04f), TickRate), abilities);
                    }
                }),
                Is.Zero);
            actionBar.Update(new CombatServerClock(1000 + (31 * TickRate), 0f, TickRate), abilities);
            Assert.That(actionBar.SlotState(0).Status, Is.EqualTo(AbilitySlotStatus.Ready), "The group's cooldown ended.");
        }

        // The tooltip's use lines count down the cooldown group of the slot's item, so the seconds
        // that redraw the tooltip follow the group whatever the slot shows: a dead character's
        // slot, and one whose item the character carries none of, show Unavailable while the
        // group still runs.
        [Test]
        public void TheTooltipSecondsFollowTheCooldownWhileTheSlotShowsTheDeadState()
        {
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                1000,
                0,
                Array.Empty<RealtimeAbilityCooldown>(),
                new[] { new RealtimeConsumableCooldown("potion", 1000 + (30 * TickRate)) })));
            dead = true;

            actionBar.Update(new CombatServerClock(1000, 0f, TickRate), abilities);
            Assert.That(
                (actionBar.SlotState(0).Status, actionBar.SlotState(2).Status),
                Is.EqualTo((AbilitySlotStatus.Unavailable, AbilitySlotStatus.Unavailable)));
            Assert.That((actionBar.TooltipSeconds(0), actionBar.TooltipSeconds(2)), Is.EqualTo((30, 30)));
            Assert.That(actionBar.TooltipSeconds(1), Is.Zero, "An empty slot has no group.");

            actionBar.Update(new CombatServerClock(1000 + (10 * TickRate), 0f, TickRate), abilities);
            Assert.That(actionBar.SlotState(0).Status, Is.EqualTo(AbilitySlotStatus.Unavailable));
            Assert.That(actionBar.TooltipSeconds(0), Is.EqualTo(20), "It counts down while the character is dead.");

            dead = false;
            actionBar.Update(new CombatServerClock(1000 + (31 * TickRate), 0f, TickRate), abilities);
            Assert.That(actionBar.SlotState(0).Status, Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(actionBar.TooltipSeconds(0), Is.Zero, "The group's cooldown ended.");
        }

        // A press of a filled slot uses its item by its definition, also on a running cooldown,
        // which the worker refuses; an item the character carries none of says so and sends
        // nothing, as do an empty slot and a dead character.
        [Test]
        public void APressUsesTheItemOrSaysItIsNotCarried()
        {
            actionBar.Press(0);
            var use = SentItemIntents().Single();
            Assert.That((use.OperationKind, use.DefinitionId), Is.EqualTo((RealtimeItemOperationKind.Use, Healing)));
            Assert.That(said, Is.Empty);

            actionBar.Press(2);
            Assert.That(said, Is.EqualTo(new[] { "You do not carry that item." }));
            actionBar.Press(1);
            dead = true;
            actionBar.Press(0);
            Assert.That(SentItemIntents(), Has.Count.EqualTo(1));
            Assert.That(said, Has.Count.EqualTo(1));
        }

        // A consumable goes on the slot it is dropped on as one bar change; any other item is
        // refused with its reason, and a drop on the slot that already holds it sends nothing.
        [Test]
        public void AConsumableDropGoesOnTheSlotAndAnyOtherItemIsRefused()
        {
            Assert.That(actionBar.AcceptsDefinition(Mana, out _), Is.True);
            Assert.That(actionBar.AcceptsDefinition("fixture.ore", out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(ClientText.Of("ui/action-bar/not-consumable")));
            Assert.That(texts.Get("ui/action-bar/not-consumable"), Is.EqualTo("That item cannot be placed on the action bar."));
            Assert.That(actionBar.AcceptsDefinition(null, out _), Is.False);

            actionBar.PlaceDefinition(2, Mana);
            Assert.That(SentBarIntents(), Is.Empty, "The slot holds it already.");
            actionBar.PlaceDefinition(5, Mana);
            Assert.That(SentBarIntents().Single().Slots, Is.EqualTo(new[] { Healing, "", Mana, "", "", Mana, "", "", "", "" }));
            Assert.That((row[5].IconSprite, row[5].Initials), Is.EqualTo(((Sprite)null, string.Empty)), "The slot waits for the worker's bar.");

            actionBar.PlaceDefinition(6, Healing);
            Assert.That(SentBarIntents(), Has.Count.EqualTo(1));
            Assert.That(said.Single(), Is.EqualTo(texts.Get(TextKeys.Message(RealtimeActionBarErrorCodes.Busy))));
        }

        // A slot dragged onto another trades places with it and one dropped beside the bar
        // empties; a payload of the ability bar, or of a slot whose item changed, changes nothing.
        [Test]
        public void TheSlotsMoveSwapAndEmptyByTheirOwnDrag()
        {
            actionBar.DragDrop.Drop(AbilityDragPayload.ForBarSlot(0, Healing), 5);
            actionBar.DragDrop.Drop(AbilityDragPayload.ForWindowRow("ability.mend"), 5);
            actionBar.DragDrop.Drop(AbilityDragPayload.ForActionBarSlot(0, Mana), 5);
            Assert.That(SentBarIntents(), Is.Empty);

            actionBar.DragDrop.Drop(AbilityDragPayload.ForActionBarSlot(0, Healing), 2);
            var swap = SentBarIntents().Single();
            Assert.That(swap.Slots, Is.EqualTo(new[] { Mana, "", Healing, "", "", "", "", "", "", "" }));
            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(swap.Slots)));
            harness.Deliver(RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(swap.OperationId, true, null)));
            Assert.That((row[0].CountText, row[2].CountText), Is.EqualTo(("0", "3")), "The counts follow their items.");

            actionBar.DragDrop.Drop(AbilityDragPayload.ForActionBarSlot(2, Healing), AbilityBarDrop.Outside);
            Assert.That(SentBarIntents()[1].Slots, Is.EqualTo(new[] { Mana, "", "", "", "", "", "", "", "", "" }));
        }

        // A bar change that the worker refused says why on the message line.
        [Test]
        public void ARefusedBarChangeSaysWhy()
        {
            actionBar.PlaceDefinition(3, Healing);
            var intent = SentBarIntents().Single();
            harness.Deliver(RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(
                intent.OperationId,
                false,
                new RealtimeError(RealtimeActionBarErrorCodes.Invalid, "That item cannot be placed on the action bar."))));

            Assert.That(said.Single(), Is.EqualTo(texts.Get(TextKeys.Message(RealtimeActionBarErrorCodes.Invalid))));
            Assert.That((row[3].IconSprite, row[3].Initials), Is.EqualTo(((Sprite)null, string.Empty)));
        }

        private CharacterInventorySnapshot Snapshot(long revision, int healing, int manaInBag = 0)
        {
            var bagItem = new InventoryItem(Guid.NewGuid(), "fixture.pack", 1, 1, Array.Empty<InventoryPolicy>());
            var bagContents = manaInBag > 0
                ? Container("bag_contents", (0, new InventoryItem(Guid.NewGuid(), Mana, manaInBag, 1, Array.Empty<InventoryPolicy>())))
                : Container("bag_contents");
            return new CharacterInventorySnapshot(
                characterId,
                inventory.State.Catalog.Revision,
                revision,
                Container(
                    "permanent_inventory",
                    (0, new InventoryItem(Guid.NewGuid(), Healing, healing, 1, Array.Empty<InventoryPolicy>())),
                    (1, new InventoryItem(Guid.NewGuid(), "fixture.ore", 3, 1, Array.Empty<InventoryPolicy>()))),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, bagItem)
                },
                new EquippedBagInventory(bagItem, bagContents),
                Container("bank", (0, new InventoryItem(Guid.NewGuid(), Mana, 9, 1, Array.Empty<InventoryPolicy>()))),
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

        private IReadOnlyList<RealtimeItemOperationIntent> SentItemIntents()
        {
            var intents = new List<RealtimeItemOperationIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.ItemOperationIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeItemOperationIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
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
