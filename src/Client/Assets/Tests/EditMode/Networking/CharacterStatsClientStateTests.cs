using System.Collections.Generic;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The stat sheet state holds the worker's latest sheet of the controlled character: every
    // sheet replaces it with one change event, it forgets the sheet when the session leaves the
    // World, and an unreadable sheet fails the session.
    public sealed class CharacterStatsClientStateTests
    {
        private RealtimeHubHarness harness;
        private CharacterStatsClientState state;
        private List<RealtimeOwnerCharacterStats> changes;

        [SetUp]
        public void SetUp()
        {
            harness = new RealtimeHubHarness();
            state = new CharacterStatsClientState(harness.Hub.CharacterStats, harness.Hub.Session);
            changes = new List<RealtimeOwnerCharacterStats>();
            state.Changed += changes.Add;
        }

        [TearDown]
        public void TearDown()
        {
            state.Dispose();
            harness.Dispose();
        }

        [Test]
        public void EverySheetReplacesTheStateWithOneEvent()
        {
            harness.JoinSession();
            Assert.That(state.CharacterStats, Is.Null, "A joined session has none before the first.");

            harness.Deliver(RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats(0)));
            harness.Deliver(RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats(440)));

            Assert.That(changes.Count, Is.EqualTo(2));
            Assert.That(changes[1], Is.SameAs(state.CharacterStats));
            Assert.That(state.CharacterStats.GearPowerTenths, Is.EqualTo(440));
            Assert.That(harness.Hub.CharacterStats.CharacterStats.GearPowerTenths, Is.EqualTo(440));
        }

        [Test]
        public void TheSheetIsForgottenWhenTheSessionLeaves()
        {
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats()));
            changes.Clear();

            Assert.That(harness.BeginLeave(), Is.True);
            harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));

            Assert.That(state.CharacterStats, Is.Null);
            Assert.That(harness.Hub.CharacterStats.CharacterStats, Is.Null);
            Assert.That(changes, Is.EqualTo(new RealtimeOwnerCharacterStats[] { null }));
        }

        [Test]
        public void TheSheetIsForgottenWhenTheSessionIsAborted()
        {
            harness.JoinSession();
            harness.Deliver(RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats()));

            harness.Hub.Session.Abort();

            Assert.That(state.CharacterStats, Is.Null);
            Assert.That(harness.Hub.CharacterStats.CharacterStats, Is.Null);
        }

        // The sheet that overtook JoinAccepted on the owner channel waits for it, so the join's
        // reset of the session state keeps it.
        [Test]
        public void ASheetThatOvertookTheJoinAnswerIsKeptAfterTheJoin()
        {
            harness.BeginJoinAndConnect();
            harness.Deliver(RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats(440)));
            Assert.That(state.CharacterStats, Is.Null);

            harness.Deliver(RealtimeProtocol.EncodeJoinAccepted(RealtimeHubHarness.JoinAccepted()));

            Assert.That(harness.StepJoin(), Is.False);
            Assert.That(harness.Hub.Session.State, Is.EqualTo(RealtimeConnectionState.Joined));
            Assert.That(state.CharacterStats.GearPowerTenths, Is.EqualTo(440));
        }

        // A sheet without stats is no sheet.
        [Test]
        public void AnUnreadableSheetFailsTheSession()
        {
            harness.JoinSession();
            var packet = RealtimeProtocol.EncodeOwnerCharacterStats(CharacterStats());
            packet[7] = 0;

            harness.Deliver(packet);

            Assert.That(harness.Hub.Session.State, Is.EqualTo(RealtimeConnectionState.Disconnected));
            Assert.That(state.CharacterStats, Is.Null);
            Assert.That(harness.TakeFailures(), Is.EqualTo(new[] { "CLIENT invalid_owner_character_stats" }));
        }

        [Test]
        public void AStateWithoutASourceTakesAndForgetsSheetsByHand()
        {
            var plain = new CharacterStatsClientState();
            var seen = new List<RealtimeOwnerCharacterStats>();
            plain.Changed += seen.Add;

            plain.Reset();
            plain.Apply(CharacterStats(440));
            plain.Reset();
            plain.Dispose();

            Assert.That(seen.Count, Is.EqualTo(2));
            Assert.That(seen[0].GearPowerTenths, Is.EqualTo(440));
            Assert.That(seen[1], Is.Null);
            Assert.That(plain.CharacterStats, Is.Null);
            Assert.Throws<System.ArgumentNullException>(() => plain.Apply(null));
        }
    }
}
