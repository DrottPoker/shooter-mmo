using System;
using System.Buffers.Binary;

namespace Mmorpg.GameProtocol
{
    public static partial class RealtimeProtocol
    {
        internal static ushort FrameVersion(ReadOnlySpan<byte> packet)
        {
            return packet.Length >= HeaderSize && BinaryPrimitives.ReadUInt32LittleEndian(packet) == Magic
                ? BinaryPrimitives.ReadUInt16LittleEndian(packet.Slice(sizeof(uint)))
                : (ushort)0;
        }

        // The combatant state of version 63, with every number at its full width.
        internal static int WritePreviousCombatantState(ReadOnlySpan<byte> current, Span<byte> destination)
        {
            var reader = new PacketReader(current);
            var writer = new PacketWriter(destination);
            for (var index = 0; index < HeaderSize; index++)
            {
                reader.TryReadByte(out var value, out _);
                writer.WriteByte(value);
            }

            if (!TryReadCombatantState(ref reader, out var state, out var error) || !reader.TryFinish(out error))
            {
                throw new ArgumentException(error, nameof(current));
            }

            writer.WriteUInt64(state.EntityId);
            writer.WriteInt64(state.StateRevision);
            writer.WriteInt32(state.Health);
            writer.WriteInt32(state.MaximumHealth);
            writer.WriteByte((byte)state.LifeState);
            writer.WriteBoolean(state.InCombat);
            writer.WriteUInt64(state.TargetEntityId);
            writer.WriteUInt64(state.TaggedByEntityId);
            writer.WriteInt32(state.HealthRegenerationAmount);
            writer.WriteUInt32(state.HealthRegenerationTick);
            writer.WriteBoolean(state.TagIncludesViewer);
            writer.WriteBoolean(state.FallsForward);
            return writer.Position;
        }
    }

    // 63 and 64 differ in the records of SimulationSnapshot, which 63 carries in 14 bytes each and
    // without an origin, in CombatantState, whose numbers have their full width in 63, and in
    // EntityToolChanged, which 63 does not know: the worker sends such a client the whole look.
    // Pin both ends. A new schema needs a new review, never a sliding
    // version range.
    public static class RealtimeCompatibility
    {
        public const ushort Previous = 63;

        public static bool CanServe(int worker, int client)
        {
            return worker == client || (worker == 64 && RealtimeProtocol.Version == 64 && client == Previous);
        }

        // The connection owns the incoming buffer. The regular decoder checks the entire body.
        public static bool NormalizeClientPacket(byte[] packet, ref ushort wireVersion, out RealtimeMessageType type)
        {
            type = default;
            var version = RealtimeProtocol.FrameVersion(packet);
            if (version == 0 || !CanServe(RealtimeProtocol.Version, version)
                || (wireVersion != 0 && wireVersion != version))
            {
                return false;
            }

            if (version != RealtimeProtocol.Version)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(sizeof(uint)), RealtimeProtocol.Version);
            }

            if (!RealtimeProtocol.TryReadMessageType(packet, out type)
                || (wireVersion == 0 && type != RealtimeMessageType.JoinRequest && version == Previous))
            {
                return false;
            }

            wireVersion = version;
            return true;
        }

        // How many packets of the previous version carry this one: a snapshot chunk holds more
        // records than one of the previous version.
        public static int PreviousPacketCount(ReadOnlySpan<byte> current)
        {
            return RealtimeProtocol.TryReadMessageType(current, out var type) && type == RealtimeMessageType.SimulationSnapshot
                ? RealtimeProtocol.PreviousSnapshotPacketCount(current)
                : 1;
        }

        // What snapshot chunks of this version cost at most in the version of a client. A record of
        // the previous one is 14 bytes in place of at least 8, and its header grows by less.
        public static int SnapshotBytes(ushort wireVersion, int bytes)
        {
            return wireVersion == Previous ? ((bytes * 14) + 7) / 8 : bytes;
        }

        // The bytes of this version that stay within a budget in the version of a client.
        public static int SnapshotBudget(ushort wireVersion, int budget)
        {
            return wireVersion == Previous ? budget * 8 / 14 : budget;
        }

        // Outgoing packets can be shared by peers and retries. Only write a private copy.
        public static int WritePrevious(ReadOnlySpan<byte> current, Span<byte> destination, int packetIndex = 0)
        {
            if (!CanServe(RealtimeProtocol.Version, Previous)
                || !RealtimeProtocol.TryReadMessageType(current, out var type))
            {
                throw new ArgumentException("Cannot translate this frame.", nameof(current));
            }

            var length = current.Length;
            if (type == RealtimeMessageType.SimulationSnapshot)
            {
                length = RealtimeProtocol.WritePreviousSnapshot(current, destination, packetIndex);
            }
            else if (type == RealtimeMessageType.CombatantState)
            {
                length = RealtimeProtocol.WritePreviousCombatantState(current, destination);
            }
            else if (type == RealtimeMessageType.EntityToolChanged)
            {
                throw new ArgumentException("The previous version has no such message.", nameof(current));
            }
            else
            {
                current.CopyTo(destination);
            }

            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(sizeof(uint)), Previous);
            return length;
        }
    }

    public sealed partial class RealtimeJoinRequest
    {
        // Transport metadata, covered by the proof and outside the encoded message body.
        public ushort WireVersion { get; set; } = RealtimeProtocol.Version;
    }
}
