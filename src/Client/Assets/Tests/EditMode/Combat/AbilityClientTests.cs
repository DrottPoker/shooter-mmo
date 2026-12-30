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
    // with a new session. It follows the character's cast from the worker's ability events.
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
        // of the session, so the bar draws it unavailable, until the worker uses it; another
        // answer or another ability does not, and a new session forgets it.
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

            // A use the worker accepts later wins over the earlier answer.
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(G(3), "ability.mend", true, null)));
            Assert.That(abilities.IsKnownNotAvailable("ability.mend"), Is.False);
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                G(4),
                "ability.mend",
                false,
                new RealtimeError(RealtimeAbilityErrorCodes.NotAvailable, "The ability is not available."))));
            Assert.That(abilities.IsKnownNotAvailable("ability.mend"), Is.True);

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
                },
                new[] { new RealtimeConsumableCooldown("potion", 1900) });

            var remaining = AbilityClientController.RemainingCooldowns(state, new CombatServerClock(1300, 0.5f, 30), "global");

            Assert.That(remaining.Select(cooldown => cooldown.Key), Is.EqualTo(new[] { "global", "ability.heavy_strike" }));
            Assert.That(remaining[0].Value, Is.EqualTo(1f).Within(0.001f));
            Assert.That(remaining[1].Value, Is.EqualTo(11.5f).Within(0.001f));
            Assert.That(AbilityClientController.RemainingCooldowns(state, default(CombatServerClock), "global"), Is.Empty);
            Assert.That(AbilityClientController.RemainingCooldowns(null, new CombatServerClock(1300, 0f, 30), "global"), Is.Empty);
        }

        // The sweep over the slots starts full for the short global cooldown of an attack as for the
        // longer one of an ability: its length counts from the state that brought its end, also
        // across the wrap, and a later state with the same end changes nothing.
        [Test]
        public void TheLengthOfTheGlobalCooldownCountsFromItsStart()
        {
            harness.JoinSession();
            Assert.That(abilities.GlobalCooldownLength(30), Is.Zero);

            DeliverGlobalCooldown(1300, 1324);
            Assert.That(abilities.GlobalCooldownLength(30), Is.EqualTo(0.8f).Within(0.0001f));
            DeliverGlobalCooldown(1310, 1324);
            Assert.That(abilities.GlobalCooldownLength(30), Is.EqualTo(0.8f).Within(0.0001f));
            DeliverGlobalCooldown(1312, 1357);
            Assert.That(abilities.GlobalCooldownLength(30), Is.EqualTo(1.5f).Within(0.0001f));
            Assert.That(abilities.GlobalCooldownLength(0), Is.Zero);
            DeliverGlobalCooldown(uint.MaxValue - 9, 14);
            Assert.That(abilities.GlobalCooldownLength(30), Is.EqualTo(0.8f).Within(0.0001f));
        }

        private void DeliverGlobalCooldown(uint serverTick, uint endTick)
        {
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                serverTick,
                endTick,
                new RealtimeAbilityCooldown[0],
                new RealtimeConsumableCooldown[0])));
        }

        // The consumable groups count down by the same clock, apart from the ability cooldowns: the
        // potion group ends at 1900, 20 s after tick 1300, and an elixir group that ended at 1310
        // is over.
        [Test]
        public void TheConsumableCooldownsCountDownByTheServerClock()
        {
            var state = new RealtimeOwnerAbilityState(
                1300,
                1300,
                new RealtimeAbilityCooldown[0],
                new[] { new RealtimeConsumableCooldown("elixir", 1310), new RealtimeConsumableCooldown("potion", 1900) });
            var clock = new CombatServerClock(1300, 0.5f, 30);

            var remaining = AbilityClientController.RemainingConsumableCooldowns(state, clock);

            Assert.That(remaining.Select(cooldown => cooldown.Key), Is.EqualTo(new[] { "potion" }));
            Assert.That(remaining[0].Value, Is.EqualTo(19.5f).Within(0.001f));
            Assert.That(AbilityClientController.ConsumableCooldownSecondsLeft(state, clock, "potion"), Is.EqualTo(19.5f).Within(0.001f));
            Assert.That(AbilityClientController.ConsumableCooldownSecondsLeft(state, clock, "elixir"), Is.Zero);
            Assert.That(AbilityClientController.ConsumableCooldownSecondsLeft(state, default(CombatServerClock), "potion"), Is.Zero);
            Assert.That(AbilityClientController.RemainingCooldowns(state, clock, "global"), Is.Empty);
            Assert.That(AbilityClientController.RemainingConsumableCooldowns(null, clock), Is.Empty);
        }

        // The character's AbilityStarted starts its cast with the release tick and the batch's
        // tick; another character's cast is not this client's. Its AbilityReleased ends it, and
        // an event of another ability does not.
        [Test]
        public void TheOwnCastRunsFromItsStartUntilItsRelease()
        {
            harness.JoinSession();
            Assert.That(abilities.IsCasting, Is.False);

            DeliverAbilityEvent(1300, RealtimeCombatEventKind.AbilityStarted, OtherPlayerEntityId, FireBolt, 1360);
            Assert.That(abilities.IsCasting, Is.False, "Another character's cast is not shown.");

            DeliverAbilityEvent(1300, RealtimeCombatEventKind.AbilityStarted, ControlledEntityId, FireBolt, 1360);
            Assert.That(abilities.IsCasting, Is.True);
            Assert.That(
                (abilities.Cast.AbilityId, abilities.Cast.TargetEntityId, abilities.Cast.StartTick, abilities.Cast.ReleaseTick),
                Is.EqualTo((FireBolt, ActorEntityId, 1300u, 1360u)));

            DeliverAbilityEvent(1310, RealtimeCombatEventKind.AbilityReleased, ControlledEntityId, "ability.heavy_strike", 1310);
            DeliverAbilityEvent(1310, RealtimeCombatEventKind.AbilityReleased, OtherPlayerEntityId, FireBolt, 1310);
            Assert.That(abilities.IsCasting, Is.True, "Only the release of the cast ends it.");

            DeliverAbilityEvent(1360, RealtimeCombatEventKind.AbilityReleased, ControlledEntityId, FireBolt, 1360);
            Assert.That(abilities.IsCasting, Is.False);
        }

        // Mend casts on the character itself like any cast: its AbilityStarted names the caster
        // as the target, and its release, followed by the Healed of the same batch, ends it. The
        // intent of a heal on itself names no target.
        [Test]
        public void MendOnTheCharacterItselfRunsAsACast()
        {
            harness.JoinSession();
            Assert.That(abilities.TryUseAbility(Mend, 0, out _, out var error), Is.True, error);
            Assert.That(SentAbilityIntents().Single().TargetEntityId, Is.Zero);

            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                1300,
                new[] { MendEvent(RealtimeCombatEventKind.AbilityStarted, 1360, 0, 0, Mend) })));
            Assert.That(abilities.IsCasting, Is.True);
            Assert.That(
                (abilities.Cast.AbilityId, abilities.Cast.TargetEntityId, abilities.Cast.ReleaseTick),
                Is.EqualTo((Mend, ControlledEntityId, 1360u)));

            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                1360,
                new[]
                {
                    MendEvent(RealtimeCombatEventKind.AbilityReleased, 1360, 0, 0, Mend),
                    MendEvent(RealtimeCombatEventKind.Healed, 0, 25, 65, string.Empty)
                })));
            Assert.That(abilities.IsCasting, Is.False);
        }

        // A cancel of the cast ends it and tells the HUD which cast it was.
        [Test]
        public void ACancelEndsTheCastAndIsReported()
        {
            harness.JoinSession();
            var cancelled = new List<AbilityCast>();
            abilities.CastCancelled += cancelled.Add;

            DeliverAbilityEvent(1300, RealtimeCombatEventKind.AbilityStarted, ControlledEntityId, FireBolt, 1360);
            DeliverAbilityEvent(1320, RealtimeCombatEventKind.AbilityCancelled, ControlledEntityId, FireBolt, 0);

            Assert.That(abilities.IsCasting, Is.False);
            Assert.That(cancelled.Select(cast => cast.AbilityId), Is.EqualTo(new[] { FireBolt }));

            DeliverAbilityEvent(1330, RealtimeCombatEventKind.AbilityCancelled, ControlledEntityId, FireBolt, 0);
            Assert.That(cancelled, Has.Count.EqualTo(1), "Without a cast there is nothing to cancel.");
        }

        // The character's death, by its Died event or by its owner state, ends the cast, and so
        // does a new or ended session.
        [Test]
        public void DeathAndTheSessionEndTheCast()
        {
            harness.JoinSession();
            DeliverAbilityEvent(1300, RealtimeCombatEventKind.AbilityStarted, ControlledEntityId, FireBolt, 1360);
            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                1310,
                new[]
                {
                    new RealtimeCombatEvent(
                        RealtimeCombatEventKind.Died, ActorEntityId, ControlledEntityId, 0, 0, RealtimeCombatDamageType.Normal, 0,
                        RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, string.Empty)
                })));
            Assert.That(abilities.IsCasting, Is.False, "Died");

            DeliverAbilityEvent(1320, RealtimeCombatEventKind.AbilityStarted, ControlledEntityId, FireBolt, 1380);
            harness.Deliver(RealtimeProtocol.EncodeOwnerCombatState(DeadOwnerState()));
            Assert.That(abilities.IsCasting, Is.False, "Dead owner state");

            // The worker sends the dead owner state before the batch with the cancel of the
            // cast, so a death raises no cancel.
            var cancelled = 0;
            abilities.CastCancelled += _ => cancelled++;
            DeliverAbilityEvent(1325, RealtimeCombatEventKind.AbilityCancelled, ControlledEntityId, FireBolt, 0);
            Assert.That(cancelled, Is.Zero, "A death ends the cast silently.");

            DeliverAbilityEvent(1330, RealtimeCombatEventKind.AbilityStarted, ControlledEntityId, FireBolt, 1390);
            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
            Assert.That(abilities.IsCasting, Is.False, "Session left");
        }

        // The worker answers a use before the owner state and the events that start its cast, so
        // from the accepted answer of an ability with a cast time a walk would cancel the cast:
        // the hold lasts until the character's AbilityStarted, AbilityReleased, or
        // AbilityCancelled of that ability. Another caster's event or another ability's event
        // leaves it. IsCasting stays what the worker reported.
        [Test]
        public void AnAcceptedCastHoldsAWalkUntilItsCastIsKnown()
        {
            UseCatalogAndClock();
            harness.JoinSession();
            Assert.That(abilities.HoldsWalk, Is.False);

            var operation = 10;
            foreach (var kind in new[]
                     {
                         RealtimeCombatEventKind.AbilityStarted,
                         RealtimeCombatEventKind.AbilityReleased,
                         RealtimeCombatEventKind.AbilityCancelled
                     })
            {
                Accept(FireBolt, operation++);
                Assert.That(
                    (abilities.IsCastPending, abilities.HoldsWalk, abilities.IsCasting),
                    Is.EqualTo((true, true, false)),
                    kind.ToString());

                DeliverAbilityEvent(1300, kind, OtherPlayerEntityId, FireBolt, EventTick(kind, 1300));
                DeliverAbilityEvent(1300, RealtimeCombatEventKind.AbilityReleased, ControlledEntityId, HeavyStrike, 1300);
                Assert.That(abilities.IsCastPending, Is.True, kind + ": another caster or another ability");

                DeliverAbilityEvent(1301, kind, ControlledEntityId, FireBolt, EventTick(kind, 1301));
                Assert.That(abilities.IsCastPending, Is.False, kind.ToString());
                var started = kind == RealtimeCombatEventKind.AbilityStarted;
                Assert.That(abilities.IsCasting, Is.EqualTo(started), kind.ToString());
                Assert.That(abilities.HoldsWalk, Is.EqualTo(started), kind + ": a started cast holds as a cast");
                if (started)
                {
                    DeliverAbilityEvent(1360, RealtimeCombatEventKind.AbilityReleased, ControlledEntityId, FireBolt, 1360);
                    Assert.That(abilities.HoldsWalk, Is.False, "released");
                }
            }
        }

        // The character's death, by its Died event or by its owner state, a session that ends,
        // and the guard time each end the hold of an accepted cast whose events never came.
        [Test]
        public void DeathTheSessionAndTheGuardTimeEndTheHold()
        {
            UseCatalogAndClock();
            harness.JoinSession();

            Accept(FireBolt, 1);
            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                1310,
                new[]
                {
                    new RealtimeCombatEvent(
                        RealtimeCombatEventKind.Died, ActorEntityId, ControlledEntityId, 0, 0, RealtimeCombatDamageType.Normal, 0,
                        RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, string.Empty)
                })));
            Assert.That(abilities.HoldsWalk, Is.False, "Died");

            Accept(Mend, 2);
            Assert.That(abilities.HoldsWalk, Is.True, "Mend has a cast time too");
            harness.Deliver(RealtimeProtocol.EncodeOwnerCombatState(DeadOwnerState()));
            Assert.That(abilities.HoldsWalk, Is.False, "Dead owner state");

            Accept(FireBolt, 3);
            harness.Now += AbilityClientController.PendingCastGuardSeconds - 0.1f;
            Assert.That(abilities.HoldsWalk, Is.True, "within the guard time");
            harness.Now += 0.1f;
            Assert.That(abilities.HoldsWalk, Is.False, "the guard time passed");

            Accept(FireBolt, 4);
            Assert.That(abilities.HoldsWalk, Is.True);
            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
            Assert.That(abilities.HoldsWalk, Is.False, "Session left");
        }

        // An instant ability, a refused use, and a controller without a catalog start no hold.
        [Test]
        public void OnlyAnAcceptedCastStartsTheHold()
        {
            UseCatalogAndClock();
            harness.JoinSession();

            Accept(HeavyStrike, 1);
            Assert.That(abilities.HoldsWalk, Is.False, "instant");

            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                G(2),
                FireBolt,
                false,
                new RealtimeError(RealtimeAbilityErrorCodes.OutOfRange, "The target is out of range."))));
            Assert.That(abilities.HoldsWalk, Is.False, "refused");

            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
            Accept(FireBolt, 3);
            Assert.That(abilities.HoldsWalk, Is.False, "no catalog");
        }

        // The cast's progress and seconds left come from the server clock: a 60-tick cast at 30
        // ticks a second is two seconds long. Before the clock is known the bar stands empty.
        [Test]
        public void TheCastCountsDownByTheServerClock()
        {
            var cast = new AbilityCast(FireBolt, ActorEntityId, 1300, 1360);
            Assert.That(cast.DurationSeconds(30), Is.EqualTo(2f).Within(0.001f));

            var halfway = new CombatServerClock(1330, 0f, 30);
            Assert.That(cast.SecondsLeft(halfway), Is.EqualTo(1f).Within(0.001f));
            Assert.That(cast.Progress(halfway), Is.EqualTo(0.5f).Within(0.001f));

            var past = new CombatServerClock(1400, 0f, 30);
            Assert.That(cast.SecondsLeft(past), Is.Zero);
            Assert.That(cast.Progress(past), Is.EqualTo(1f));

            Assert.That(cast.Progress(default(CombatServerClock)), Is.Zero);
            Assert.That(AbilityClientController.CastText(false, cast, halfway), Is.EqualTo("none"));
            Assert.That(AbilityClientController.CastText(true, cast, halfway), Is.EqualTo(FireBolt + " until tick 1360, 1.0 s left"));
            Assert.That(AbilityClientController.CastText(true, cast, default(CombatServerClock)), Is.EqualTo(FireBolt + " until tick 1360"));
        }

        // A cast that crosses the wrap of the worker's tick counts down across it.
        [Test]
        public void ACastAcrossTheTickWrapCountsDown()
        {
            var cast = new AbilityCast(FireBolt, ActorEntityId, uint.MaxValue - 29, 30);
            var clock = new CombatServerClock(uint.MaxValue, 0f, 30);

            Assert.That(cast.DurationSeconds(30), Is.EqualTo(2f).Within(0.001f));
            Assert.That(cast.SecondsLeft(clock), Is.EqualTo(31f / 30f).Within(0.001f));
        }

        private const string FireBolt = "ability.fire_bolt";
        private const string Mend = "ability.mend";
        private const string HeavyStrike = "ability.heavy_strike";

        // The client's catalog tells which abilities have a cast time, and the harness's clock
        // counts the guard of a pending cast.
        private void UseCatalogAndClock()
        {
            abilities.Initialize(
                harness.Hub.Combat,
                harness.Hub.Session,
                harness.Hub.Movement,
                AbilityBarTests.Load(FixtureTexts.CombatHud()),
                () => harness.Now);
        }

        // The tick an ability event names in a batch: a start its release 60 ticks on, a release
        // the batch's own, and a cancel none.
        private static uint EventTick(RealtimeCombatEventKind kind, uint batchTick)
        {
            return kind switch
            {
                RealtimeCombatEventKind.AbilityStarted => batchTick + 60,
                RealtimeCombatEventKind.AbilityReleased => batchTick,
                _ => 0
            };
        }

        // The worker accepted a use of the ability.
        private void Accept(string abilityId, int operation)
        {
            harness.Deliver(RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(G(operation), abilityId, true, null)));
        }

        private static RealtimeCombatEvent MendEvent(RealtimeCombatEventKind kind, uint tick, int damage, int healthAfter, string abilityId)
        {
            return new RealtimeCombatEvent(
                kind, ControlledEntityId, ControlledEntityId, tick, damage, RealtimeCombatDamageType.Normal, healthAfter,
                RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, abilityId);
        }

        private void DeliverAbilityEvent(uint batchTick, RealtimeCombatEventKind kind, ulong caster, string abilityId, uint tick)
        {
            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                batchTick,
                new[]
                {
                    new RealtimeCombatEvent(
                        kind, caster, ActorEntityId, tick, 0, RealtimeCombatDamageType.Normal, 0,
                        RealtimeCombatAttackStyle.Magic, RealtimeCombatAttackHand.MainHand, false, false, false, abilityId)
                })));
        }

        private static RealtimeOwnerCombatState DeadOwnerState()
        {
            return new RealtimeOwnerCombatState(
                12,
                1320,
                0,
                100,
                40,
                100,
                RealtimeCombatLifeState.Dead,
                3,
                1400,
                false,
                0,
                RealtimeCombatAttackStatus.Dead,
                0,
                0,
                System.Guid.Empty,
                0,
                fallsForward: false);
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
