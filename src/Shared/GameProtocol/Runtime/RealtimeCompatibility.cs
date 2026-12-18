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

    // 62 and 63 differ only by a final FallsForward byte on two server messages.
    // Pin both ends. A new schema needs a new review, never a sliding version range.
    public static class RealtimeCompatibility
    {
        public const ushort Previous = 62;

        public static bool CanServe(int worker, int client)
        {
            return worker == client || (worker == 63 && RealtimeProtocol.Version == 63 && client == Previous);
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

        // Outgoing packets can be shared by peers and retries. Only write a private copy.
        public static int WritePrevious(ReadOnlySpan<byte> current, Span<byte> destination)
        {
            if (!CanServe(RealtimeProtocol.Version, Previous)
                || !RealtimeProtocol.TryReadMessageType(current, out var type))
            {
                throw new ArgumentException("Cannot translate this frame.", nameof(current));
            }

            var length = current.Length;
            if (type == RealtimeMessageType.CombatantState || type == RealtimeMessageType.OwnerCombatState)
            {
                length--;
            }

            current.Slice(0, length).CopyTo(destination);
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
