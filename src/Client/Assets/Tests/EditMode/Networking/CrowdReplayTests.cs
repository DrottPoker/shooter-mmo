using System.Collections.Generic;
using System.IO;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    [Category("BenchmarkInputs")]
    public sealed class CrowdReplayTests
    {
        private string file;

        [SetUp]
        public void SetUp()
        {
            file = Path.GetTempFileName();
        }

        [TearDown]
        public void TearDown()
        {
            File.Delete(file);
        }

        [Test]
        public void OnlyPresentationPacketsSurviveAndEachPassHasTheSameOrder()
        {
            var trace = new CrowdReplay();
            trace.Capture(RealtimeProtocol.EncodeEntitySpawn(RealtimeHubMessages.EntitySpawn(11)), -1);
            trace.Capture(RealtimeProtocol.EncodeOwnerSimulationSnapshot(RealtimeHubMessages.OwnerSnapshot(1, 2)), 0);
            trace.Capture(RealtimeProtocol.EncodeSimulationSnapshot(RealtimeHubMessages.RemoteSnapshot(1, 2)), 0.1f);
            trace.Capture(RealtimeProtocol.EncodeCombatEventBatch(RealtimeHubMessages.CombatEvents()), 0.1f);
            trace.Save(file, 1);
            for (var pass = 0; pass < 2; pass++)
            {
                var copy = CrowdReplay.Read(file);
                var seen = new List<RealtimeMessageType>();
                void Receive(byte[] packet)
                {
                    Assert.That(RealtimeProtocol.TryReadMessageType(packet, out var type), Is.True);
                    seen.Add(type);
                }
                var cursor = copy.DispatchThrough(0, -1, Receive);
                Assert.That(cursor, Is.EqualTo(1));
                Assert.That(copy.DispatchThrough(cursor, 0.05f, Receive), Is.EqualTo(1));
                Assert.That(copy.DispatchThrough(cursor, 0.1f, Receive), Is.EqualTo(3));
                Assert.That(seen, Is.EqualTo(new[] { RealtimeMessageType.EntitySpawn,
                    RealtimeMessageType.SimulationSnapshot, RealtimeMessageType.CombatEventBatch }));
            }
        }

        [Test]
        public void RejectsUnknownVersionsAndIncompleteWindows()
        {
            var trace = new CrowdReplay();
            trace.Capture(RealtimeProtocol.EncodeSimulationSnapshot(RealtimeHubMessages.RemoteSnapshot(1, 2)), 0.1f);
            trace.Save(file, 1);
            Assert.Throws<InvalidDataException>(() => CrowdReplay.Read(file));
            trace.Capture(RealtimeProtocol.EncodeCombatEventBatch(RealtimeHubMessages.CombatEvents()), 0.2f);
            trace.Save(file, 1);
            using (var stream = File.OpenWrite(file))
            {
                stream.WriteByte(99);
            }
            Assert.Throws<InvalidDataException>(() => CrowdReplay.Read(file));
            Assert.Throws<InvalidDataException>(() =>
                trace.Capture(RealtimeProtocol.EncodeSimulationSnapshot(RealtimeHubMessages.RemoteSnapshot(1, 2)), 0.1f));
            Assert.That(CrowdReplay.IsPresentation(RealtimeMessageType.JoinRequest), Is.False);
            Assert.That(CrowdReplay.IsPresentation(RealtimeMessageType.OwnerCombatState), Is.True);
            Assert.That(CrowdReplay.IsPresentation(RealtimeMessageType.JoinAccepted), Is.False);
            Assert.That(CrowdReplay.IsPresentation(RealtimeMessageType.ChatMessage), Is.False);
        }
    }
}
