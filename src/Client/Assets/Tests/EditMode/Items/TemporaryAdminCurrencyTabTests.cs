using System;
using System.Collections.Generic;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The Admin menu's Gold tab reads out the balance the inventory holds, checks an amount of gold
    // against the protocol's bounds before it sends, and shows the answer to its own last intent.
    public sealed class TemporaryAdminCurrencyTabTests
    {
        private GameObject canvasObject;
        private RectTransform page;
        private InventoryClientState inventory;
        private Guid characterId;
        private List<(RealtimeAdminIntent Intent, string Description)> sent;
        private bool sendSucceeds;

        [SetUp]
        public void SetUp()
        {
            canvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            page = TemporaryUiKit.CreateUiObject("GoldPage", canvasObject.transform).GetComponent<RectTransform>();
            characterId = Guid.NewGuid();
            inventory = new InventoryClientState();
            inventory.PrepareCharacter(characterId);
            sent = new List<(RealtimeAdminIntent, string)>();
            sendSucceeds = true;
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(canvasObject);
        }

        [Test]
        public void TheReadoutFollowsTheBalance()
        {
            var tab = CreateTab();
            Assert.That(tab.ReadoutText, Is.EqualTo("Shows once your inventory loaded."));

            Assert.That(inventory.ApplyFull(Snapshot(1, 12500)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(tab.ReadoutText, Is.EqualTo("12,500 gold"));

            Assert.That(inventory.ApplyFull(Snapshot(2, 262500)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(tab.ReadoutText, Is.EqualTo("262,500 gold"));

            // A disposed tab no longer follows the inventory.
            tab.Dispose();
            Assert.That(inventory.ApplyFull(Snapshot(3, 7)), Is.EqualTo(InventorySnapshotApplyResult.Applied));
            Assert.That(tab.ReadoutText, Is.EqualTo("262,500 gold"));
        }

        [Test]
        public void TheInputIsCheckedAgainstTheProtocolBounds()
        {
            Assert.That(TemporaryAdminCurrencyTab.TryParseAmount(" 1 ", out var least, out _), Is.True);
            Assert.That(least, Is.EqualTo(1));
            Assert.That(TemporaryAdminCurrencyTab.TryParseAmount("1000000000", out var most, out _), Is.True);
            Assert.That(most, Is.EqualTo(TemporaryAdminCurrencyTab.MaximumGrantedCurrency));
            foreach (var invalid in new[] { "0", "-1", "1000000001", "99999999999999999999", "", "lots", "2.5", null })
            {
                Assert.That(TemporaryAdminCurrencyTab.TryParseAmount(invalid, out _, out var error), Is.False, invalid);
                Assert.That(error, Is.EqualTo("Enter an amount of gold from 1 to 1,000,000,000."));
            }

            // The bounds are the protocol's: the encoder takes the edges and refuses beyond them.
            Assert.DoesNotThrow(() => RealtimeProtocol.EncodeAdminIntent(RealtimeAdminIntent.CreateGrantCurrency(Guid.NewGuid(), least)));
            Assert.DoesNotThrow(() => RealtimeProtocol.EncodeAdminIntent(RealtimeAdminIntent.CreateGrantCurrency(Guid.NewGuid(), most)));
            Assert.Throws<ArgumentException>(() => RealtimeProtocol.EncodeAdminIntent(
                RealtimeAdminIntent.CreateGrantCurrency(Guid.NewGuid(), TemporaryAdminCurrencyTab.MaximumGrantedCurrency + 1)));
        }

        [Test]
        public void ValidInputSendsTheIntentAndInvalidInputSendsNothing()
        {
            using (var tab = CreateTab())
            {
                Assert.That(tab.RequestGrant("0"), Is.False);
                Assert.That(sent, Is.Empty);
                Assert.That(tab.ResultText, Is.EqualTo("Enter an amount of gold from 1 to 1,000,000,000."));

                Assert.That(tab.RequestGrant("250000"), Is.True);

                Assert.That(sent.Count, Is.EqualTo(1));
                Assert.That((sent[0].Intent.Kind, sent[0].Intent.Currency), Is.EqualTo((RealtimeAdminIntentKind.GrantCurrency, 250000L)));
                Assert.That(sent[0].Description, Is.EqualTo("Grant 250,000 gold"));
                Assert.That(tab.ResultText, Is.EqualTo("Grant 250,000 gold..."));
            }
        }

        // The tab shows the answer to its own intents: done, the worker's error, or that the
        // session ended first.
        [Test]
        public void TheAnswerToTheLastIntentShows()
        {
            using (var tab = CreateTab())
            {
                Assert.That(tab.RequestGrant("100"), Is.True);
                tab.OnIntentCompleted(new RealtimeAdminIntentResult(Guid.NewGuid(), RealtimeAdminIntentKind.GrantCurrency, true, null));
                Assert.That(tab.ResultText, Is.EqualTo("Grant 100 gold..."), "Another intent's answer is not the tab's.");

                tab.OnIntentCompleted(new RealtimeAdminIntentResult(sent[0].Intent.OperationId, RealtimeAdminIntentKind.GrantCurrency, true, null));
                Assert.That(tab.ResultText, Is.EqualTo("Done."));

                Assert.That(tab.RequestGrant("1000000000"), Is.True);
                tab.OnIntentCompleted(new RealtimeAdminIntentResult(
                    sent[1].Intent.OperationId,
                    RealtimeAdminIntentKind.GrantCurrency,
                    false,
                    new RealtimeError("currency_limit_exceeded", "The grant would exceed the maximum balance.")));
                Assert.That(tab.ResultText, Is.EqualTo("The grant would exceed the maximum balance."));

                Assert.That(tab.RequestGrant("5"), Is.True);
                tab.ForgetPending();
                Assert.That(tab.ResultText, Is.EqualTo(TemporaryAdminIntentResultLine.NoAnswerText));

                sendSucceeds = false;
                Assert.That(tab.RequestGrant("3"), Is.False);
                Assert.That(tab.ResultText, Is.EqualTo("Grant 3 gold could not be sent."));
            }
        }

        private TemporaryAdminCurrencyTab CreateTab()
        {
            return new TemporaryAdminCurrencyTab(page, inventory, (intent, description) =>
            {
                if (!sendSucceeds)
                {
                    return false;
                }

                sent.Add((intent, description));
                return true;
            });
        }

        private CharacterInventorySnapshot Snapshot(long itemStateRevision, long currency)
        {
            return new CharacterInventorySnapshot(
                characterId,
                "catalog",
                itemStateRevision,
                Container("permanent_inventory"),
                Array.Empty<InventoryEquipmentSlot>(),
                null,
                Container("bank"),
                new RecoveryStorageInventory(Guid.NewGuid(), 1, Array.Empty<RecoveryDelivery>()),
                0,
                200,
                0,
                10_000,
                currency);
        }

        private static InventoryContainer Container(string type)
        {
            return new InventoryContainer(Guid.NewGuid(), type, 1, 1, new[] { new InventorySlot(0, "general", Array.Empty<string>(), null) });
        }
    }
}
