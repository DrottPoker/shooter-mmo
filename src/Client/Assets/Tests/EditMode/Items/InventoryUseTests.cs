using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Items;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The use of a consumable through the inventory controller, by a stack or, from the action bar,
    // by its definition. A use shows nothing ahead, so the worker's refusal leaves the operations
    // behind it as they are, sets no inventory error, and reaches only the HUD line, which
    // UseCompleted feeds. The carried count of a definition adds up the inventory and the
    // equipped Bag as the windows show them.
    public sealed class InventoryUseTests
    {
        private const long KnownRevision = 5;
        private const long Weight = 100;

        private Guid characterId;
        private RealtimeHubHarness harness;
        private GameObject owner;
        private ApiClient api;
        private InventoryClientController controller;
        private InventoryItem potion;
        private InventoryItem ore;
        private Guid inventoryId;
        private readonly List<RealtimeItemOperationResult> useResults = new List<RealtimeItemOperationResult>();
        private int rollbacks;

        [SetUp]
        public void SetUp()
        {
            useResults.Clear();
            rollbacks = 0;
            harness = new RealtimeHubHarness();
            owner = new GameObject(nameof(InventoryUseTests));
            api = new ApiClient(5);
            harness.JoinSession();
            characterId = Guid.NewGuid();
            var clientSession = new ClientSession(RealtimeHubHarness.Settings);
            clientSession.SignIn(new AuthResponse { accountId = Guid.NewGuid().ToString() });
            clientSession.Select(new CharacterResponse { id = characterId.ToString(), name = "Potion Drinker" }, null);
            var session = harness.Hub.Session;
            var recovery = new ClientSessionRecovery(clientSession, session, new ClientNotices(() => 0f));
            controller = owner.AddComponent<InventoryClientController>();
            controller.Initialize(api, harness.Hub.Items, session, clientSession, recovery, null, FixtureTexts.Messages());
            var catalog = FixtureItemCatalog.Load();
            controller.State.SetCatalog(catalog);
            controller.State.PrepareCharacter(characterId);
            potion = new InventoryItem(Guid.NewGuid(), "fixture.potion", 2, 1, Array.Empty<InventoryPolicy>());
            ore = new InventoryItem(Guid.NewGuid(), "fixture.ore", 3, 1, Array.Empty<InventoryPolicy>());
            inventoryId = Guid.NewGuid();
            Assert.That(
                controller.State.ApplyFull(Snapshot(characterId, catalog.Revision)),
                Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(controller.State.Status, Is.EqualTo(InventoryClientStatus.Ready));
            controller.UseCompleted += useResults.Add;
            controller.State.PredictionRolledBack += _ => rollbacks++;
            harness.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(owner);
            api.Dispose();
            harness.Dispose();
        }

        // A refused use alone leaves no error in the state and hands the refusal to the HUD.
        [Test]
        public void ARefusedUseSetsNoInventoryError()
        {
            Assert.That(controller.TryUse(potion, out var error), Is.True, error);
            var use = SentIntents().Single();
            Assert.That((use.OperationKind, use.DefinitionId, use.ExpectedCharacterRevision), Is.EqualTo((RealtimeItemOperationKind.Use, "fixture.potion", KnownRevision)));

            Deliver(Refused(use.OperationId, RealtimeConsumableErrorCodes.OnCooldown, false));

            Assert.That(controller.State.Error, Is.Null);
            Assert.That(controller.State.Status, Is.EqualTo(InventoryClientStatus.Ready));
            Assert.That(controller.State.HasPendingOperations, Is.False);
            Assert.That(rollbacks, Is.Zero);
            Assert.That(useResults.Single().Error.Code, Is.EqualTo(RealtimeConsumableErrorCodes.OnCooldown));
            Assert.That(harness.TakeFailures(), Is.Empty);
        }

        // A move queued behind a refused use stays shown, is sent next with the revision it builds
        // on, and completes when the worker commits it.
        [Test]
        public void AMoveQueuedBehindARefusedUseIsSentAndCommits()
        {
            Assert.That(controller.TryUse(potion, out var error), Is.True, error);
            Assert.That(controller.TryRelocate(ore, inventoryId, 5, out error), Is.True, error);
            var use = SentIntents().Single();

            Deliver(Refused(use.OperationId, RealtimeConsumableErrorCodes.OnCooldown, false));

            Assert.That(controller.State.Error, Is.Null);
            Assert.That(rollbacks, Is.Zero);
            Assert.That(SlotOf(ore), Is.EqualTo(5));
            var move = SentIntents().Last();
            Assert.That(
                (move.OperationKind, move.ItemInstanceId, move.ExpectedCharacterRevision, move.DestinationSlotIndex),
                Is.EqualTo((RealtimeItemOperationKind.Relocate, ore.ItemInstanceId, KnownRevision, 5)));

            Deliver(new RealtimeItemOperationResult(
                move.OperationId,
                RealtimeItemOperationKind.Relocate,
                true,
                false,
                new RealtimeCarryState(KnownRevision, Weight, 200),
                null,
                Array.Empty<RealtimeItemRevision>(),
                Array.Empty<RealtimeContainerRevision>(),
                Array.Empty<Guid>()));

            Assert.That(controller.State.HasPendingOperations, Is.False);
            Assert.That(controller.State.Error, Is.Null);
            Assert.That(rollbacks, Is.Zero);
            Assert.That(harness.TakeFailures(), Is.Empty);
        }

        // A refused use that asks for a refresh reloads the inventory as an operation refresh, still
        // without an error or an undo for the use.
        [Test]
        public void ARefusedUseThatAsksForARefreshReloadsWithoutAnError()
        {
            Assert.That(controller.TryUse(potion, out var error), Is.True, error);
            var use = SentIntents().Single();

            Deliver(Refused(use.OperationId, RealtimeConsumableErrorCodes.NotCarried, true));

            Assert.That(controller.State.Status, Is.EqualTo(InventoryClientStatus.Busy));
            Assert.That(controller.State.Error, Is.Null);
            Assert.That(controller.State.HasPendingOperations, Is.False);
            Assert.That(rollbacks, Is.Zero);
            Assert.That(useResults.Single().RequiresInventoryRefresh, Is.True);
        }

        // A use from the action bar names the definition and lets the worker pick the stack; its
        // refusal completes through the same path as any other use and reaches UseCompleted.
        [Test]
        public void AUseByDefinitionSendsTheDefinitionAndCompletesLikeAnyUse()
        {
            Assert.That(controller.TryUseDefinition("fixture.potion", out var error), Is.True, error);
            var use = SentIntents().Single();
            Assert.That((use.OperationKind, use.DefinitionId, use.ExpectedCharacterRevision), Is.EqualTo((RealtimeItemOperationKind.Use, "fixture.potion", KnownRevision)));

            Deliver(Refused(use.OperationId, RealtimeConsumableErrorCodes.OnCooldown, false));

            Assert.That(controller.State.Error, Is.Null);
            Assert.That(controller.State.HasPendingOperations, Is.False);
            Assert.That(rollbacks, Is.Zero);
            Assert.That(useResults.Single().Error.Code, Is.EqualTo(RealtimeConsumableErrorCodes.OnCooldown));
            Assert.That(harness.TakeFailures(), Is.Empty);
        }

        // A definition the character carries none of, or no definition, is refused at once with
        // the not-carried text and sends nothing.
        [Test]
        public void AUseByDefinitionOfAnItemNotCarriedSendsNothing()
        {
            Assert.That(controller.TryUseDefinition("fixture.letter", out var error), Is.False);
            Assert.That(error, Is.Not.Empty);
            Assert.That(error, Is.EqualTo(FixtureTexts.Messages().Get("ui/items/use-not-carried")), "The controller's own text for an item not carried.");
            Assert.That(controller.TryUseDefinition(null, out _), Is.False);
            Assert.That(controller.TryUseDefinition(" ", out _), Is.False);
            Assert.That(SentIntents(), Is.Empty);
            Assert.That(useResults, Is.Empty);
        }

        // The count adds up the stacks of the inventory and of the equipped Bag, never the Bank,
        // and follows a shown change at once.
        [Test]
        public void TheCarriedCountAddsUpTheInventoryAndTheEquippedBag()
        {
            var bagItem = new InventoryItem(Guid.NewGuid(), "fixture.pack", 1, 1, Array.Empty<InventoryPolicy>());
            var inBag = new InventoryItem(Guid.NewGuid(), "fixture.potion", 4, 1, Array.Empty<InventoryPolicy>());
            var inBank = new InventoryItem(Guid.NewGuid(), "fixture.potion", 7, 1, Array.Empty<InventoryPolicy>());
            var snapshot = Snapshot(characterId, controller.State.Catalog.Revision);
            var withBag = new CharacterInventorySnapshot(
                snapshot.CharacterId,
                snapshot.CatalogRevision,
                snapshot.ItemStateRevision + 1,
                snapshot.PermanentInventory,
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, bagItem)
                },
                new EquippedBagInventory(bagItem, Container(Guid.NewGuid(), "bag_contents", (3, inBag))),
                Container(Guid.NewGuid(), "bank", (0, inBank)),
                snapshot.RecoveryStorage,
                snapshot.CarriedWeight,
                snapshot.CarryCapacity,
                snapshot.LoadRatioBasisPoints,
                snapshot.MovementMultiplierBasisPoints,
                75);
            var changes = 0;
            controller.State.Changed += () => changes++;
            Assert.That(controller.State.ApplyFull(withBag), Is.EqualTo(InventorySnapshotApplyResult.Applied));

            Assert.That(changes, Is.GreaterThan(0));
            Assert.That(controller.State.CarriedCount("fixture.potion"), Is.EqualTo(2 + 4), "The Bank's 7 are not carried.");
            Assert.That(controller.State.CarriedCount("fixture.ore"), Is.EqualTo(3));
            Assert.That(controller.State.CarriedCount("fixture.letter"), Is.Zero);
            Assert.That(controller.State.CarriedCount(null), Is.Zero);
        }

        private void Deliver(RealtimeItemOperationResult result)
        {
            harness.Deliver(RealtimeProtocol.EncodeItemOperationResult(result));
        }

        private static RealtimeItemOperationResult Refused(Guid operationId, string code, bool refresh)
        {
            return new RealtimeItemOperationResult(
                operationId,
                RealtimeItemOperationKind.Use,
                false,
                refresh,
                new RealtimeCarryState(KnownRevision, Weight, 200),
                new RealtimeError(code, "Refused."),
                Array.Empty<RealtimeItemRevision>(),
                Array.Empty<RealtimeContainerRevision>(),
                Array.Empty<Guid>());
        }

        private IReadOnlyList<RealtimeItemOperationIntent> SentIntents()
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

        private int SlotOf(InventoryItem item)
        {
            Assert.That(controller.State.TryFindItem(item.ItemInstanceId, out _, out var location), Is.True);
            return location.SlotIndex;
        }

        private CharacterInventorySnapshot Snapshot(Guid characterId, string catalogRevision)
        {
            return new CharacterInventorySnapshot(
                characterId,
                catalogRevision,
                KnownRevision,
                Container(inventoryId, "permanent_inventory", (0, potion), (1, ore)),
                new[]
                {
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.MainHand, 2, null),
                    new InventoryEquipmentSlot(ItemEquipmentSlotIds.Bag, 9, null)
                },
                null,
                Container(Guid.NewGuid(), "bank"),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                Weight,
                200,
                InventorySnapshotMapper.CalculateLoadRatioBasisPoints(Weight, 200),
                EncumbranceRules.CalculateMovementMultiplierBasisPoints(Weight, 200),
                75);
        }

        private static InventoryContainer Container(Guid containerId, string type, params (int SlotIndex, InventoryItem Item)[] items)
        {
            return new InventoryContainer(
                containerId,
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
    }
}
