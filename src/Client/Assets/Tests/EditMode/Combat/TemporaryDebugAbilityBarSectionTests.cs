using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The ability bar editor of the Debug menu's Abilities tab: it shows the bar the worker sent,
    // steps through the ten slots, asks the worker to place an ability in the chosen slot or to
    // empty it, refuses a change while the last one waits for its answer, and shows the worker's
    // answer with the player's text for a refusal.
    public sealed class TemporaryDebugAbilityBarSectionTests
    {
        private RealtimeHubHarness harness;
        private GameObject owner;
        private GameObject canvasObject;
        private RectTransform page;
        private AbilityClientController abilities;
        private List<string> statuses;

        [SetUp]
        public void SetUp()
        {
            harness = new RealtimeHubHarness();
            owner = new GameObject("Ability controller");
            abilities = owner.AddComponent<AbilityClientController>();
            abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
            canvasObject = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            page = TemporaryUiKit.CreateUiObject("AbilitiesPage", canvasObject.transform).GetComponent<RectTransform>();
            statuses = new List<string>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(canvasObject);
            Object.DestroyImmediate(owner);
            harness.Dispose();
        }

        [Test]
        public void TheSectionShowsTheBarAndPlacesAnAbilityInTheChosenSlot()
        {
            var section = Create(abilities);
            Assert.That(section.SlotsText, Is.EqualTo("not received"));
            Assert.That(section.ResultText, Is.EqualTo("none yet"));
            Assert.That(section.SlotText, Is.EqualTo("1 (key 1)"));

            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                new[] { "ability.fire_bolt", "", "", "", "", "", "", "", "", "ability.mend" })));
            section.Refresh();
            Assert.That(section.SlotsText, Is.EqualTo("1: ability.fire_bolt\n10: ability.mend"));

            // The slots wrap around both ways.
            section.Step(-1);
            Assert.That((section.SlotIndex, section.SlotText), Is.EqualTo((9, "10 (key 0)")));
            section.Step(1);
            section.Step(1);
            Assert.That(section.SlotIndex, Is.EqualTo(1));

            section.Place("ability.heavy_strike");
            section.Step(-1);

            // The first change waits for its answer, so the next is refused with the busy text.
            section.Place(null);
            Assert.That(
                statuses,
                Is.EqualTo(new[] { "Placing ability.heavy_strike in slot 2.", "Your ability bar is still being saved." }));
            Assert.That(SentBarIntents(), Has.Count.EqualTo(1));

            var first = SentBarIntents()[0];
            harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(first.Slots)));
            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(first.OperationId, true, null)));
            section.Refresh();
            Assert.That(section.ResultText, Is.EqualTo("stored"));
            Assert.That(section.SlotsText, Is.EqualTo("1: ability.fire_bolt\n2: ability.heavy_strike\n10: ability.mend"));

            section.Place(null);
            Assert.That(statuses[statuses.Count - 1], Is.EqualTo("Clearing slot 1."));
            var intents = SentBarIntents();
            Assert.That(
                intents.Select(intent => intent.Slots),
                Is.EqualTo(new[]
                {
                    new[] { "ability.fire_bolt", "ability.heavy_strike", "", "", "", "", "", "", "", "ability.mend" },
                    new[] { "", "ability.heavy_strike", "", "", "", "", "", "", "", "ability.mend" }
                }));
        }

        // A refusal shows its code and the sentence a player reads; without a bar or a session
        // nothing is sent and the status says why.
        [Test]
        public void ARefusalShowsItsTextAndNothingIsSentWithoutABar()
        {
            var section = Create(abilities);
            harness.JoinSession();
            section.Place("ability.mend");
            Assert.That(statuses.Single(), Does.Contain("active simulation connection"));
            Assert.That(SentBarIntents(), Is.Empty);

            harness.Deliver(RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                G(4),
                false,
                new RealtimeError(RealtimeAbilityBarErrorCodes.Invalid, "The ability does not exist."))));
            section.Refresh();
            Assert.That(section.ResultText, Is.EqualTo("ability_bar_invalid: That ability cannot go on your bar."));

            var detached = Create(null);
            detached.Place("ability.mend");
            Assert.That(statuses[statuses.Count - 1], Is.EqualTo("The ability bar needs a realtime session."));
            Assert.That(detached.SlotsText, Is.EqualTo("-"));
        }

        [Test]
        public void TheBarTextListsTheFilledSlots()
        {
            Assert.That(TemporaryDebugAbilityBarSection.BarText(new AbilityBar()), Is.EqualTo("empty"));
            Assert.That(
                TemporaryDebugAbilityBarSection.BarText(AbilityBar.FromSlots(new[] { "", "ability.mend" })),
                Is.EqualTo("2: ability.mend"));
        }

        private TemporaryDebugAbilityBarSection Create(AbilityClientController controller)
        {
            return new TemporaryDebugAbilityBarSection(
                page,
                controller,
                FixtureTexts.CombatHud(),
                (text, _) => statuses.Add(text),
                "ability.heavy_strike",
                "ability.mend");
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
    }
}
