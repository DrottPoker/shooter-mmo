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
    }

    // 63 and 64 differ only in the records of SimulationSnapshot, which 63 carries in 14 bytes
    // each and without an origin. Pin both ends. A new schema needs a new review, never a sliding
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
