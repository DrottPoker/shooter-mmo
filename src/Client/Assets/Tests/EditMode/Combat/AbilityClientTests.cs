using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The ability controller sends an ability intent on the combat target of the newest owner
    // state, keeps the worker's newest answer and ability state, and forgets both when the session
    // ends. The cooldowns it shows count down by the client's server clock.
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
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement, combat);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(owner);
            harness.Dispose();
        }

        [Test]
        public void AnAbilityGoesToTheCombatTargetOfTheOwnerState()
        {
            harness.JoinSession();
            Assert.That(abilities.TargetEntityId, Is.Zero);
            harness.Deliver(RealtimeProtocol.EncodeOwnerCombatState(OwnerCombatState()));
            Assert.That(abilities.TargetEntityId, Is.EqualTo(ActorEntityId));

            Assert.That(abilities.TryUseAbility("ability.heavy_strike", out var operationId, out var error), Is.True, error);

            var intent = SentAbilityIntents().Single();
            Assert.That(
                (intent.OperationId, intent.AbilityId, intent.TargetEntityId),
                Is.EqualTo((operationId, "ability.heavy_strike", ActorEntityId)));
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
    }
}
