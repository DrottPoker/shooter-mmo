using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using static Mmorpg.Client.Tests.EditMode.RealtimeHubMessages;

namespace Mmorpg.Client.Tests.EditMode
{
    // The evidence that the integrated benchmark reads from each player.
    [Category("BenchmarkInputs")]
    public sealed class BenchmarkProbeTests
    {
        private RealtimeHubHarness harness;

        [SetUp]
        public void SetUp()
        {
            harness = new RealtimeHubHarness();
        }

        [TearDown]
        public void TearDown()
        {
            harness.Dispose();
        }

        [Test]
        public void ASendIsMarkedBeforeItReachesTheTransport()
        {
            harness.JoinSession();
            // The clock counts the packets that already left.
            var probe = new BenchmarkProbe("BenchA", () => harness.Transport.Sent.Count);
            harness.Hub.Session.Benchmark = probe;
            var before = harness.Transport.Sent.Count;

            Assert.That(harness.Hub.Items.TrySendItemOperation(ItemIntent()), Is.True);

            var key = ItemIntent().OperationId.ToString("N");
            Assert.That(probe.Lines, Is.EqualTo(new[] { $"{before} BenchA sent inventory {key}" }));
            Assert.That(probe.Requests["inventory"], Is.EqualTo(key));
            Assert.That(harness.Transport.Sent.Count, Is.EqualTo(before + 1));
        }

        [Test]
        public void OnlyASuccessfulResultConfirmsARequest()
        {
            var probe = new BenchmarkProbe("BenchA", () => 7);
            var refused = AbilityIntentResult();
            probe.Received(RealtimeProtocol.EncodeAbilityIntentResult(refused));
            Assert.That(probe.Lines, Is.Empty);
            Assert.That(probe.Refused, Is.EqualTo(new Dictionary<string, string>
            {
                [refused.OperationId.ToString("N")] = refused.Error.Code
            }));

            var id = Guid.NewGuid();
            probe.Received(RealtimeProtocol.EncodeAbilityIntentResult(
                new RealtimeAbilityIntentResult(id, "ability.heavy_strike", true, null)));
            Assert.That(probe.Confirmed, Is.EquivalentTo(new[] { id.ToString("N") }));
            Assert.That(probe.Refused, Has.Count.EqualTo(1));
            Assert.That(probe.Lines, Is.EqualTo(new[] { $"7 BenchA delivered ability {id:N}" }));
        }

        [Test]
        public void ASilenceOverASecondIsAGapUnlessTheSessionStartedAgain()
        {
            var now = 1L;
            var probe = new BenchmarkProbe("BenchB", () => now);
            void Snapshot(long at)
            {
                now = at;
                probe.Received(RealtimeProtocol.EncodeOwnerSimulationSnapshot(OwnerSnapshot(1, 2)));
            }

            Snapshot(10);
            Snapshot(10 + TimeSpan.TicksPerSecond);
            Assert.That(probe.Lines, Is.Empty);
            var resumed = 12 + (2 * TimeSpan.TicksPerSecond);
            Snapshot(resumed);
            Assert.That(probe.Lines.Single(),
                Is.EqualTo($"{resumed} BenchB resumed snapshots {10 + TimeSpan.TicksPerSecond}"));

            probe.Received(RealtimeProtocol.EncodeJoinAccepted(RealtimeHubHarness.JoinAccepted()));
            Assert.That(probe.Actor, Is.EqualTo(ControlledEntityId));
            Snapshot(resumed + (5 * TimeSpan.TicksPerSecond));
            Assert.That(probe.Lines.Count(line => line.Contains("resumed")), Is.EqualTo(1));
        }
    }
}
