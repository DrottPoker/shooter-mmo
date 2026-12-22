#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // One instance per standalone player. No disk I/O in the measured packet path.
    public sealed class BenchmarkProbe
    {
        public readonly List<string> Lines = new List<string>();
        public readonly Dictionary<string, string> Requests = new Dictionary<string, string>();
        public readonly HashSet<string> Confirmed = new HashSet<string>();
        // The error code of every ability that the worker refused, by its operation.
        public readonly Dictionary<string, string> Refused = new Dictionary<string, string>();
        public ulong Fighter;
        public ulong Actor;
        public string Ack;
        private readonly string role;
        private readonly Func<long> ticks;
        private readonly BenchmarkPacketTrace trace;
        private bool sending;
        private long previousSnapshot;

        // Tests pass their own clock.
        public BenchmarkProbe(string role, Func<long> ticks = null)
        {
            this.role = role;
            this.ticks = ticks ?? (() => DateTime.UtcNow.Ticks);
            trace = new BenchmarkPacketTrace(Record);
        }

        public void Mark(string stage, string action, string key = "-")
        {
            Lines.Add($"{ticks()} {role} {stage} {action} {key}");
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
                long now = ticks();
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
            if (type == RealtimeMessageType.AbilityIntentResult
                && RealtimeProtocol.TryDecodeAbilityIntentResult(packet, out var ability, out _) && !ability.Succeeded)
            {
                Refused[ability.OperationId.ToString("N")] = ability.Error?.Code ?? string.Empty;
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
