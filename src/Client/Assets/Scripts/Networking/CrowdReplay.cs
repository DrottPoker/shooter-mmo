#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections.Generic;
using System.IO;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // One stationary observer. Exclude joins, chat, movement input and inventory.
    public sealed class CrowdReplay
    {
        public const int Version = 1;
        private const int MaximumPackets = 100000;
        private const int MaximumBytes = 64 * 1024 * 1024;
        private readonly List<(float time, byte[] packet)> packets = new List<(float, byte[])>();
        private int bytes;

        public int Count => packets.Count;
        public float Duration { get; private set; }

        public void SeedPlayer(RealtimeEntitySpawn player) => Capture(RealtimeProtocol.EncodeEntitySpawn(player), -1);

        public void SeedActor(RealtimeWorldActorSpawn actor) => Capture(RealtimeProtocol.EncodeWorldActorSpawn(actor), -1);

        public void SeedCombatants(IReadOnlyList<RealtimeCombatantState> combatants, RealtimeOwnerCombatState owner)
        {
            Capture(RealtimeProtocol.EncodeOwnerCombatState(owner), -1);
            foreach (var combatant in combatants)
            {
                Capture(RealtimeProtocol.EncodeCombatantState(combatant), -1);
            }
        }

        internal static bool IsPresentation(RealtimeMessageType type)
        {
            switch (type)
            {
                case RealtimeMessageType.EntitySpawn:
                case RealtimeMessageType.EntityDespawn:
                case RealtimeMessageType.EntityAppearanceChanged:
                case RealtimeMessageType.EntityToolChanged:
                case RealtimeMessageType.WorldActorSpawn:
                case RealtimeMessageType.WorldActorState:
                case RealtimeMessageType.WorldActorDespawn:
                case RealtimeMessageType.SimulationSnapshot:
                case RealtimeMessageType.CombatantState:
                case RealtimeMessageType.OwnerCombatState:
                case RealtimeMessageType.CombatEventBatch:
                    return true;
                default:
                    return false;
            }
        }

        internal void Capture(byte[] packet, float time)
        {
            if (RealtimeProtocol.TryReadMessageType(packet, out var type) && IsPresentation(type))
            {
                Add((byte[])packet.Clone(), time);
            }
        }

        private void Add(byte[] packet, float time)
        {
            if (packets.Count >= MaximumPackets || packet.Length > MaximumBytes - bytes ||
                !(time >= -1 && time <= 60) || (time < 0 && time != -1) ||
                (packets.Count > 0 && packets[packets.Count - 1].time > time))
            {
                throw new InvalidDataException("Invalid presentation replay size or timeline.");
            }

            bytes += packet.Length;
            packets.Add((time, packet));
        }

        public void Save(string file, float duration)
        {
            using var writer = new BinaryWriter(File.Create(file));
            writer.Write(Version);
            writer.Write(RealtimeProtocol.Version);
            writer.Write(duration);
            writer.Write(Count);
            foreach (var entry in packets)
            {
                writer.Write(entry.time);
                writer.Write(entry.packet.Length);
                writer.Write(entry.packet);
            }
        }

        public static CrowdReplay Read(string file)
        {
            using var reader = new BinaryReader(File.OpenRead(file));
            if (reader.ReadInt32() != Version || reader.ReadUInt16() != RealtimeProtocol.Version)
            {
                throw new InvalidDataException("Unsupported presentation replay or protocol.");
            }

            var trace = new CrowdReplay { Duration = reader.ReadSingle() };
            var count = reader.ReadInt32();
            if (!(trace.Duration > 0 && trace.Duration <= 60) || count < 1 || count > MaximumPackets)
            {
                throw new InvalidDataException("Invalid replay header.");
            }

            var snapshot = false;
            var combat = false;
            for (var i = 0; i < count; i++)
            {
                var time = reader.ReadSingle();
                var size = reader.ReadInt32();
                if (size <= 0 || size > 65535 || time > trace.Duration)
                {
                    throw new InvalidDataException("Invalid replay packet size or time.");
                }

                var packet = reader.ReadBytes(size);
                if (packet.Length != size || !RealtimeProtocol.TryReadMessageType(packet, out var type)
                    || !IsPresentation(type) || (time == -1 && type != RealtimeMessageType.EntitySpawn
                        && type != RealtimeMessageType.EntityAppearanceChanged
                        && type != RealtimeMessageType.WorldActorSpawn && type != RealtimeMessageType.CombatantState
                        && type != RealtimeMessageType.OwnerCombatState))
                {
                    throw new InvalidDataException("Unexpected replay input.");
                }

                snapshot |= type == RealtimeMessageType.SimulationSnapshot;
                combat |= type == RealtimeMessageType.CombatEventBatch;
                trace.Add(packet, time);
            }

            if (!snapshot || !combat || reader.BaseStream.Position != reader.BaseStream.Length)
            {
                throw new InvalidDataException("Incomplete presentation sequence or trailing data.");
            }
            return trace;
        }

        internal int DispatchThrough(int cursor, float time, Action<byte[]> dispatch)
        {
            while (cursor < Count && packets[cursor].time <= time)
            {
                dispatch(packets[cursor++].packet);
            }
            return cursor;
        }
    }
}
#endif
