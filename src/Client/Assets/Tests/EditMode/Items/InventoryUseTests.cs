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
    // The use of a consumable through the inventory controller. A use shows nothing ahead, so the
    // worker's refusal leaves the operations behind it as they are, sets no inventory error, and
    // reaches only the HUD line, which UseCompleted feeds.
    public sealed class InventoryUseTests
    {
        private const long KnownRevision = 5;
        private const long Weight = 100;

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
            var characterId = Guid.NewGuid();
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
