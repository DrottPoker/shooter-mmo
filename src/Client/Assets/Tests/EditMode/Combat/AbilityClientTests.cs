using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The ability controller sends an ability intent on the selected target of the scene's target
    // source, keeps the worker's newest answer and ability state, and forgets both when the session
    // ends. The cooldowns it shows count down by the client's server clock. It keeps the ability
    // bar the worker sent last, asks the worker to change it one change at a time, and empties it
    // with a new session.
    public sealed class AbilityClientTests
    {
        private RealtimeHubHarness harness;
        private GameObject owner;
        private CombatClientController combat;
        private AbilityClientController abilities;

        [SetUp]
        public void SetUp()
        {
            harness = new RealtimeHubHarness();
            owner = new GameObject("Ability controllers");
            combat = owner.AddComponent<CombatClientController>();
            combat.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement, harness.Hub.Players, harness.Hub.WorldActors);
            abilities = owner.AddComponent<AbilityClientController>();
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(owner);
            harness.Dispose();
        }

        [Test]
        public void AnAbilityGoesToTheSelectedTarget()
        {
            harness.JoinSession();
            Assert.That(abilities.TargetEntityId, Is.Zero, "Outside a World scene there is no target.");

            // The attack target of the owner state is not what an ability uses.
            harness.Deliver(RealtimeProtocol.EncodeOwnerCombatState(OwnerCombatState()));
            var source = new FixedTargetSource { TargetEntityId = ActorEntityId + 1 };
            abilities.SetTargetSource(source);
            Assert.That(abilities.TargetEntityId, Is.EqualTo(ActorEntityId + 1));

            Assert.That(abilities.TryUseAbility("ability.heavy_strike", out var operationId, out var error), Is.True, error);

            var intent = SentAbilityIntents().Single();
            Assert.That(
                (intent.OperationId, intent.AbilityId, intent.TargetEntityId),
                Is.EqualTo((operationId, "ability.heavy_strike", ActorEntityId + 1)));

            abilities.SetTargetSource(null);
            Assert.That(abilities.TargetEntityId, Is.Zero);
        }

        // A source of a scene that was unloaded is a destroyed component and names no target.
        [Test]
        public void ADestroyedTargetSourceNamesNoTarget()
        {
            var targeting = owner.AddComponent<CombatTargetingController>();
            abilities.SetTargetSource(targeting);
            Assert.That(abilities.TargetEntityId, Is.Zero);

            Object.DestroyImmediate(targeting);
            Assert.That(abilities.TargetEntityId, Is.Zero);
        }

        // The client checks nothing of an ability: the worker answers every use, also of an id
        // the client has never heard of.
        [Test]
        public void TheWorkerAnswersEveryUseAndTheControllerKeepsTheNewestAnswer()
        {
            harness.JoinSession();
            var answers = new List<RealtimeAbilityIntentResult>();
            abilities.AbilityCompleted += answers.Add;

            Assert.That(abilities.TryUseAbility("ability.unknown", 0, out _, out var error), Is.True, error);
            Assert.That(SentAbilityIntents().Single().TargetEntityId, Is.Zero);
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(AbilityIntentResult()));

            Assert.That(answers.Count, Is.EqualTo(1));
            Assert.That(abilities.LastResult, Is.SameAs(answers[0]));
            Assert.That(abilities.LastResult.Error.Code, Is.EqualTo(RealtimeAbilityErrorCodes.OnCooldown));
        }

        // An ability that the worker answered as not available stays known as such for the rest
        // of the session, so the bar draws it unavailable; another answer or another ability does
        // not, and a new session forgets it.
        [Test]
        public void AnAbilityTheWorkerCannotRunYetIsRememberedForTheSession()
        {
            harness.JoinSession();
            Assert.That(abilities.IsKnownNotAvailable("ability.mend"), Is.False);

            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                G(2),
                "ability.mend",
                false,
                new RealtimeError(RealtimeAbilityErrorCodes.NotAvailable, "The ability is not available."))));
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(AbilityIntentResult()));

            Assert.That(abilities.IsKnownNotAvailable("ability.mend"), Is.True);
            Assert.That(abilities.IsKnownNotAvailable("ability.heavy_strike"), Is.False, "Its cooldown says nothing of it.");
            Assert.That(abilities.IsKnownNotAvailable(null), Is.False);

            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
            Assert.That(abilities.IsKnownNotAvailable("ability.mend"), Is.False);
        }

        [Test]
        public void NoAbilityIsSentWithoutAJoinedSessionOrAnId()
        {
            Assert.That(abilities.TryUseAbility("ability.heavy_strike", out _, out var error), Is.False);
            Assert.That(error, Does.Contain("active simulation connection"));

            harness.JoinSession();
            Assert.That(abilities.TryUseAbility(" ", out _, out error), Is.False);
            Assert.That(SentAbilityIntents(), Is.Empty);
        }

        [Test]
        public void TheAbilityStateIsKeptUntilTheSessionLeaves()
        {
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityState(OwnerAbilityState()));
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(AbilityIntentResult()));
            Assert.That(abilities.State.Cooldowns.Single().AbilityId, Is.EqualTo("ability.heavy_strike"));

            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));

            Assert.That(abilities.State, Is.Null);
            Assert.That(abilities.LastResult, Is.Null);
        }

        // The bar is empty until the worker sends one; it is then what the worker sent, and a
        // change asks for the whole bar with one slot replaced, which only the worker's next bar
        // shows. While a change waits for its answer, the next is refused and sends nothing; after
        // the answer, the next starts from the bar the worker sent.
        [Test]
        public void TheBarIsWhatTheWorkerSentAndAChangeAsksForTheWholeBar()
        {
            var changes = 0;
            abilities.BarChanged += () => changes++;
            harness.JoinSession();
            Assert.That(abilities.HasBar, Is.False);
            Assert.That(Slots(abilities.Bar), Has.All.Null);
            Assert.That(abilities.TrySetBarSlot(0, "ability.mend", out _, out var error), Is.False, "No bar has come yet.");
            Assert.That(error, Does.Contain("active simulation connection"));

            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { "ability.fire_bolt", "ability.heavy_strike", "", "", "", "", "", "", "", "" })));
            Assert.That(abilities.HasBar, Is.True);
            Assert.That(changes, Is.EqualTo(1));
            Assert.That(
                Slots(abilities.Bar),
                Is.EqualTo(new[] { "ability.fire_bolt", "ability.heavy_strike", null, null, null, null, null, null, null, null }));

            Assert.That(abilities.TrySetBarSlot(9, "ability.mend", out var operationId, out error), Is.True, error);
            Assert.That(abilities.IsBarChangePending, Is.True);
            Assert.That(abilities.TrySetBarSlot(0, null, out var refused, out error), Is.False, "The first change waits for its answer.");
            Assert.That(refused, Is.EqualTo(System.Guid.Empty));
            Assert.That(error, Does.Contain("waits for the worker"));
            var intents = SentBarIntents();
            Assert.That(intents, Has.Count.EqualTo(1), "A refused change sends nothing.");
            Assert.That(intents[0].OperationId, Is.EqualTo(operationId));
            Assert.That(
                intents[0].Slots,
                Is.EqualTo(new[] { "ability.fire_bolt", "ability.heavy_strike", "", "", "", "", "", "", "", "ability.mend" }));
            Assert.That(abilities.Bar[9], Is.Null, "The bar waits for the worker.");

            // An answer to another operation leaves the change waiting.
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(G(7), true, null)));
            Assert.That(abilities.IsBarChangePending, Is.True);

            // The worker sends the stored bar before its answer, which ends the wait.
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(intents[0].Slots)));
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(operationId, true, null)));
            Assert.That(abilities.IsBarChangePending, Is.False);
            Assert.That(abilities.Bar[9], Is.EqualTo("ability.mend"));

            Assert.That(abilities.TrySetBarSlot(0, null, out _, out error), Is.True, error);
            Assert.That(
                SentBarIntents()[1].Slots,
                Is.EqualTo(new[] { "", "ability.heavy_strike", "", "", "", "", "", "", "", "ability.mend" }),
                "The next change starts from the bar the worker sent.");
            Assert.That(abilities.TrySetBarSlot(10, "ability.mend", out _, out _), Is.False);
            Assert.That(abilities.TrySetBarSlot(-1, "ability.mend", out _, out _), Is.False);
            Assert.That(SentBarIntents(), Has.Count.EqualTo(2));
        }

        // A whole bar, such as one where two slots traded places, is one change with one intent,
        // under the same rules as a change of one slot: it needs a bar from the worker, and while
        // a change waits for its answer, the next is refused and sends nothing.
        [Test]
        public void AWholeBarIsOneChangeWithOneIntent()
        {
            harness.JoinSession();
            var swapped = AbilityBar.FromSlots(new[] { "ability.mend", "", "", "", "", "", "", "", "", "ability.fire_bolt" });
            Assert.That(abilities.TrySetBar(swapped, out _, out var error), Is.False, "No bar has come yet.");
            Assert.That(error, Does.Contain("active simulation connection"));
            Assert.That(abilities.TrySetBar(null, out _, out _), Is.False);

            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { "ability.fire_bolt", "", "", "", "", "", "", "", "", "ability.mend" })));
            var bar = abilities.Bar.Swapped(0, 9);
            Assert.That(Slots(bar), Is.EqualTo(Slots(swapped)));
            Assert.That(abilities.Bar[0], Is.EqualTo("ability.fire_bolt"), "Swapped makes a copy.");
            Assert.That(abilities.TrySetBar(bar, out var operationId, out error), Is.True, error);
            Assert.That(abilities.IsBarChangePending, Is.True);
            Assert.That(abilities.TrySetBar(bar, out var refused, out error), Is.False);
            Assert.That(refused, Is.EqualTo(System.Guid.Empty));
            Assert.That(error, Does.Contain("waits for the worker"));

            var intents = SentBarIntents();
            Assert.That(intents, Has.Count.EqualTo(1));
            Assert.That(intents[0].OperationId, Is.EqualTo(operationId));
            Assert.That(intents[0].Slots, Is.EqualTo(new[] { "ability.mend", "", "", "", "", "", "", "", "", "ability.fire_bolt" }));
            Assert.That(abilities.Bar[0], Is.EqualTo("ability.fire_bolt"), "The bar waits for the worker.");
        }

        // A refused change also ends the wait, and a new session forgets a change that never got
        // its answer.
        [Test]
        public void ARefusalOrANewSessionEndsTheWaitForABarChange()
        {
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { "ability.mend", "", "", "", "", "", "", "", "", "" })));
            Assert.That(abilities.TrySetBarSlot(1, "ability.fire_bolt", out var operationId, out var error), Is.True, error);
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                operationId,
                false,
                new RealtimeError(RealtimeAbilityBarErrorCodes.Unavailable, "The ability bar cannot be changed."))));
            Assert.That(abilities.IsBarChangePending, Is.False);

            Assert.That(abilities.TrySetBarSlot(1, "ability.fire_bolt", out _, out error), Is.True, error);
            Assert.That(abilities.IsBarChangePending, Is.True);
            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
            Assert.That(abilities.IsBarChangePending, Is.False);
        }

        // The worker's answer is kept until the session ends, which also empties the bar.
        [Test]
        public void TheBarAndItsAnswerAreForgottenWhenTheSessionEnds()
        {
            var answers = new List<RealtimeAbilityBarIntentResult>();
            var changes = 0;
            abilities.BarChangeCompleted += answers.Add;
            abilities.BarChanged += () => changes++;
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { "ability.mend", "", "", "", "", "", "", "", "", "" })));
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                G(3),
                false,
                new RealtimeError(RealtimeAbilityBarErrorCodes.Busy, "The ability bar is still being saved."))));
            Assert.That(answers.Single().Error.Code, Is.EqualTo(RealtimeAbilityBarErrorCodes.Busy));
            Assert.That(abilities.LastBarResult, Is.SameAs(answers[0]));

            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));

            Assert.That(abilities.HasBar, Is.False);
            Assert.That(Slots(abilities.Bar), Has.All.Null);
            Assert.That(abilities.LastBarResult, Is.Null);
            Assert.That(changes, Is.EqualTo(2), "The bar came and went.");
        }

        // Half a second after tick 1300 at 30 ticks per second: the global cooldown ends at 1345 and
        // Heavy Strike's at 1660, while a cooldown that ended at 1310 is over.
        [Test]
        public void TheCooldownsCountDownByTheServerClock()
        {
            var state = new RealtimeOwnerAbilityState(
                1300,
                1345,
                new[]
                {
                    new RealtimeAbilityCooldown("ability.heavy_strike", 1660),
                    new RealtimeAbilityCooldown("ability.quick", 1310)
                });

            var remaining = AbilityClientController.RemainingCooldowns(state, new CombatServerClock(1300, 0.5f, 30), "global");

            Assert.That(remaining.Select(cooldown => cooldown.Key), Is.EqualTo(new[] { "global", "ability.heavy_strike" }));
            Assert.That(remaining[0].Value, Is.EqualTo(1f).Within(0.001f));
            Assert.That(remaining[1].Value, Is.EqualTo(11.5f).Within(0.001f));
            Assert.That(AbilityClientController.RemainingCooldowns(state, default(CombatServerClock), "global"), Is.Empty);
            Assert.That(AbilityClientController.RemainingCooldowns(null, new CombatServerClock(1300, 0f, 30), "global"), Is.Empty);
        }

        private IReadOnlyList<RealtimeAbilityIntent> SentAbilityIntents()
        {
            var intents = new List<RealtimeAbilityIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.AbilityIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeAbilityIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
        }

        private static string[] Slots(AbilityBar bar)
        {
            return Enumerable.Range(0, AbilityBar.SlotCount).Select(index => bar[index]).ToArray();
        }

        private IReadOnlyList<RealtimeAbilityBarIntent> SentBarIntents()
        {
            var intents = new List<RealtimeAbilityBarIntent>();
            foreach (var sent in harness.Transport.Sent)
            {
                if (RealtimeProtocol.TryReadMessageType(sent.Packet, out var type)
                    && type == RealtimeMessageType.AbilityBarIntent)
                {
                    Assert.That(RealtimeProtocol.TryDecodeAbilityBarIntent(sent.Packet, out var intent, out var error), Is.True, error);
                    intents.Add(intent);
                }
            }

            return intents;
        }

        private sealed class FixedTargetSource : ICombatTargetSource
        {
            public ulong TargetEntityId { get; set; }
        }
    }
}
