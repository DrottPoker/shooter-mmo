#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // One instance per standalone player. No disk I/O in the measured packet path.
    public sealed class BenchmarkProbe
    {
        public static BenchmarkProbe Current { get; set; }
        public readonly List<string> Lines = new List<string>();
        public readonly Dictionary<string, string> Requests = new Dictionary<string, string>();
        public readonly HashSet<string> Confirmed = new HashSet<string>();
        public ulong Fighter;
        public ulong Actor;
        public string Ack;
        private readonly string role;
        private readonly BenchmarkPacketTrace trace;
        private bool sending;
        private long previousSnapshot;

        public BenchmarkProbe(string role)
        {
            this.role = role;
            trace = new BenchmarkPacketTrace(Record);
        }

        public void Mark(string stage, string action, string key = "-")
        {
            Lines.Add($"{DateTime.UtcNow.Ticks} {role} {stage} {action} {key}");
        }

        internal void Sent(byte[] packet)
        {
            sending = true;
            trace.Request(packet);
        }

        internal void Received(byte[] packet)
        {
            sending = false;
            if (RealtimeProtocol.TryReadMessageType(packet, out var message) && message == RealtimeMessageType.OwnerSimulationSnapshot)
            {
                long now = DateTime.UtcNow.Ticks;
                if (previousSnapshot != 0 && now - previousSnapshot > TimeSpan.TicksPerSecond)
                {
                    Mark("resumed", "snapshots", previousSnapshot.ToString());
                }
                previousSnapshot = now;
            }
            if (RealtimeProtocol.TryReadMessageType(packet, out var type) && type == RealtimeMessageType.JoinAccepted
                && RealtimeProtocol.TryDecodeJoinAccepted(packet, out var join, out _))
            {
                Actor = join.ControlledEntityId;
                previousSnapshot = 0;
                Mark("delivered", "login", Actor.ToString());
            }
            trace.Response(packet, Fighter);
        }

        private void Record(string action, string key)
        {
            if (sending)
            {
                Requests[action] = key;
            }
            else
            {
                Confirmed.Add(key);
                if (action == "ack")
                {
                    Ack ??= key;
                }
            }
            Mark(sending ? "sent" : "delivered", action, key);
        }
    }
}
#endif
