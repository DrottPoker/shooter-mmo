using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The action bar controller keeps the action bar the worker sent last, asks the worker to
    // change it one change at a time, as the ability bar's does, and empties it with a new
    // session. Its key labels name Shift and the digit.
    public sealed class ActionBarClientTests
    {
        private const string Healing = "potion.minor_healing";
        private const string Mana = "potion.minor_mana";

        private RealtimeHubHarness harness;
        private GameObject owner;
        private ActionBarClientController actionBar;

        [SetUp]
        public void SetUp()
        {
            harness = new RealtimeHubHarness();
            owner = new GameObject("Action bar controller");
            actionBar = owner.AddComponent<ActionBarClientController>();
            actionBar.Initialize(harness.Hub.Combat, harness.Hub.Session);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(owner);
            harness.Dispose();
        }

        // The bar is empty until the worker sends one; it is then what the worker sent, and a
        // change asks for the whole bar with one slot replaced, which only the worker's next bar
        // shows. While a change waits for its answer, the next is refused and sends nothing.
        [Test]
        public void TheBarIsWhatTheWorkerSentAndAChangeAsksForTheWholeBar()
        {
            var changes = 0;
            actionBar.BarChanged += () => changes++;
            harness.JoinSession();
            Assert.That(actionBar.HasBar, Is.False);
            Assert.That(Slots(actionBar.Bar), Has.All.Null);
            Assert.That(actionBar.TrySetBarSlot(0, Healing, out _, out var error), Is.False, "No bar has come yet.");
            Assert.That(error, Does.Contain("action bar requires an active simulation connection"));

            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                new[] { Healing, "", "", "", "", "", "", "", "", "" })));
            Assert.That(actionBar.HasBar, Is.True);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(actionBar.Bar.Kind, Is.EqualTo(SlotBarKind.Action));
            Assert.That(Slots(actionBar.Bar), Is.EqualTo(new[] { Healing, null, null, null, null, null, null, null, null, null }));

            Assert.That(actionBar.TrySetBarSlot(9, Mana, out var operationId, out error), Is.True, error);
            Assert.That(actionBar.IsBarChangePending, Is.True);
            Assert.That(actionBar.TrySetBar(actionBar.Bar.Swapped(0, 1), out var refused, out error), Is.False, "The first change waits for its answer.");
            Assert.That(refused, Is.EqualTo(System.Guid.Empty));
            Assert.That(error, Does.Contain("last action bar change still waits"));
            var intents = SentBarIntents();
            Assert.That(intents, Has.Count.EqualTo(1), "A refused change sends nothing.");
            Assert.That(intents[0].OperationId, Is.EqualTo(operationId));
            Assert.That(intents[0].Slots, Is.EqualTo(new[] { Healing, "", "", "", "", "", "", "", "", Mana }));
            Assert.That(actionBar.Bar[9], Is.Null, "The bar waits for the worker.");

            // An answer to another operation leaves the change waiting.
            harness.Deliver(RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(G(7), true, null)));
            Assert.That(actionBar.IsBarChangePending, Is.True);

            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(intents[0].Slots)));
            harness.Deliver(RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(operationId, true, null)));
            Assert.That(actionBar.IsBarChangePending, Is.False);
            Assert.That(actionBar.Bar[9], Is.EqualTo(Mana));

            Assert.That(actionBar.TrySetBar(actionBar.Bar.Swapped(0, 9), out _, out error), Is.True, error);
            Assert.That(SentBarIntents()[1].Slots, Is.EqualTo(new[] { Mana, "", "", "", "", "", "", "", "", Healing }));
            Assert.That(actionBar.TrySetBarSlot(10, Mana, out _, out _), Is.False);
            Assert.That(actionBar.TrySetBarSlot(-1, Mana, out _, out _), Is.False);
            Assert.That(SentBarIntents(), Has.Count.EqualTo(2));
        }

        // A refusal ends the wait and is kept as the last answer; the end of the session empties
        // the bar and forgets the answer and a change that never got one.
        [Test]
        public void ARefusalOrTheEndOfTheSessionEndsTheWait()
        {
            var answers = new List<RealtimeActionBarIntentResult>();
            var changes = 0;
            actionBar.BarChangeCompleted += answers.Add;
            actionBar.BarChanged += () => changes++;
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                new[] { Healing, "", "", "", "", "", "", "", "", "" })));
            Assert.That(actionBar.TrySetBarSlot(1, "item.iron_sword", out var operationId, out var error), Is.True, error);
            harness.Deliver(RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(
                operationId,
                false,
                new RealtimeError(RealtimeActionBarErrorCodes.Invalid, "That item cannot be placed on the action bar."))));
            Assert.That(actionBar.IsBarChangePending, Is.False);
            Assert.That(answers.Single().Error.Code, Is.EqualTo(RealtimeActionBarErrorCodes.Invalid));
            Assert.That(actionBar.LastBarResult, Is.SameAs(answers[0]));
            Assert.That(actionBar.Bar[1], Is.Null);

            Assert.That(actionBar.TrySetBarSlot(1, Mana, out _, out error), Is.True, error);
            Assert.That(actionBar.IsBarChangePending, Is.True);
            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
            Assert.That(actionBar.IsBarChangePending, Is.False);
            Assert.That(actionBar.HasBar, Is.False);
            Assert.That(Slots(actionBar.Bar), Has.All.Null);
            Assert.That(actionBar.LastBarResult, Is.Null);
            Assert.That(changes, Is.EqualTo(2), "The bar came and went.");
        }

        // The keys are Shift and the digits of the ability bar, S1 to S9 and S0, since the HUD's
        // font has no Shift glyph; the two bars are different kinds that never take each other's
        // slots.
        [Test]
        public void TheKeysAreShiftAndTheAbilityBarsDigits()
        {
            for (var index = 0; index < ActionBar.SlotCount; index++)
            {
                Assert.That(ActionBar.KeyLabel(index), Is.EqualTo("S" + AbilityBar.KeyLabel(index)));
            }

            Assert.That(new AbilityBar().Kind, Is.EqualTo(SlotBarKind.Ability));
            Assert.That(new ActionBar().Kind, Is.EqualTo(SlotBarKind.Action));
        }

        private static string[] Slots(ActionBar bar)
        {
            return Enumerable.Range(0, ActionBar.SlotCount).Select(index => bar[index]).ToArray();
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
