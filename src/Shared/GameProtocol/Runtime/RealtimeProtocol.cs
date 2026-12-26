using System;
using System.Buffers.Binary;
using System.Text;

namespace Mmorpg.GameProtocol
{
    // Framing and the primitive readers and writers that the generated codecs use. The
    // version, limits, messages, and codecs are generated from the schema in Schema~, and
    // each family folder keeps only its cross-field rules.
    public static partial class RealtimeProtocol
    {
        private const int HeaderSize = sizeof(uint) + sizeof(ushort) + sizeof(byte);

        private const int GuidSize = 16;

        private const int Int24Size = 3;
        private const int VariableBits = 7;
        private const int VariableMask = 0x7F;
        private const int VariableMore = 0x80;

        // Decoding rejects invalid UTF-8 instead of replacing it.
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public static bool TryReadMessageType(byte[] data, out RealtimeMessageType messageType)
        {
            if (data == null)
            {
                messageType = default;
                return false;
            }

            return TryReadMessageType(new ReadOnlySpan<byte>(data), out messageType);
        }

        // Reads the type of a packet that a caller's buffer holds, without allocating.
        public static bool TryReadMessageType(ReadOnlySpan<byte> header, out RealtimeMessageType messageType)
        {
            messageType = default;
            if (header.Length < HeaderSize)
            {
                return false;
            }

            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic
                || BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(sizeof(uint))) != Version)
            {
                return false;
            }

            messageType = (RealtimeMessageType)header[HeaderSize - 1];
            return TryGetDescriptor(messageType, out _);
        }

        // Allocates the packet at its exact size and writes the frame header.
        private static PacketWriter StartPacket(RealtimeMessageType messageType, int payloadSize)
        {
            var size = HeaderSize + payloadSize;
            if (size > MaximumPacketSize)
            {
                throw new InvalidOperationException($"Realtime packet exceeds the {MaximumPacketSize} byte limit.");
            }

            var writer = new PacketWriter(new byte[size]);
            writer.WriteUInt32(Magic);
            writer.WriteUInt16(Version);
            writer.WriteByte((byte)messageType);
            return writer;
        }

        // Writes the frame header into a caller's buffer, which the generated encoder sized.
        private static PacketWriter StartPacket(Span<byte> destination, RealtimeMessageType messageType)
        {
            var writer = new PacketWriter(destination);
            writer.WriteUInt32(Magic);
            writer.WriteUInt16(Version);
            writer.WriteByte((byte)messageType);
            return writer;
        }

        private static bool TryStartPacket(
            byte[] data,
            RealtimeMessageType expectedType,
            out PacketReader reader,
            out string error)
        {
            reader = default;
            if (data == null || data.Length > MaximumPacketSize)
            {
                error = "Packet length is invalid.";
                return false;
            }

            reader = new PacketReader(data);
            if (!reader.TryReadUInt32(out var magic, out error))
            {
                error = "Packet header is incomplete.";
                return false;
            }

            if (magic != Magic)
            {
                error = "Packet magic is invalid.";
                return false;
            }

            if (!reader.TryReadUInt16(out var version, out error))
            {
                error = "Packet header is incomplete.";
                return false;
            }

            if (version != Version)
            {
                error = "Protocol version is unsupported.";
                return false;
            }

            if (!reader.TryReadByte(out var messageType, out error))
            {
                error = "Packet header is incomplete.";
                return false;
            }

            if ((RealtimeMessageType)messageType != expectedType)
            {
                error = "Packet message type is invalid.";
                return false;
            }

            return true;
        }

        // A u16 UTF-8 byte length, then the bytes.
        private static int StringSize(string value)
        {
            return sizeof(ushort) + Encoding.UTF8.GetByteCount(value);
        }

        // The bytes of a value in groups of seven bits.
        private static int VariableSize(ulong value)
        {
            var size = 1;
            while (value > VariableMask)
            {
                value >>= VariableBits;
                size++;
            }

            return size;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        // Writes little-endian values into a packet that was allocated at its exact size, or
        // into a caller's buffer. Callers validate every value first, so the writer only copies
        // bytes.
        private ref struct PacketWriter
        {
            private readonly byte[] packet;
            private readonly Span<byte> buffer;
            private int position;

            public PacketWriter(byte[] packet)
            {
                this.packet = packet;
                buffer = packet;
                position = 0;
            }

            public PacketWriter(Span<byte> buffer)
            {
                packet = null;
                this.buffer = buffer;
                position = 0;
            }

            // The bytes written so far.
            public int Position
            {
                get { return position; }
            }

            public void WriteByte(byte value)
            {
                buffer[position] = value;
                position++;
            }

            public void WriteBoolean(bool value)
            {
                WriteByte(value ? (byte)1 : (byte)0);
            }

            public void WriteUInt16(ushort value)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(position), value);
                position += sizeof(ushort);
            }

            public void WriteUInt32(uint value)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(position), value);
                position += sizeof(uint);
            }

            public void WriteUInt64(ulong value)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(position), value);
                position += sizeof(ulong);
            }

            public void WriteInt16(short value)
            {
                BinaryPrimitives.WriteInt16LittleEndian(buffer.Slice(position), value);
                position += sizeof(short);
            }

            // The low three bytes of a value that validation kept within 24 signed bits.
            public void WriteInt24(int value)
            {
                buffer[position] = (byte)value;
                buffer[position + 1] = (byte)(value >> 8);
                buffer[position + 2] = (byte)(value >> 16);
                position += Int24Size;
            }

            public void WriteInt32(int value)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(position), value);
                position += sizeof(int);
            }

            public void WriteInt64(long value)
            {
                BinaryPrimitives.WriteInt64LittleEndian(buffer.Slice(position), value);
                position += sizeof(long);
            }

            // Seven bits per byte, the lowest first; the high bit says that another byte follows.
            public void WriteVariableUInt64(ulong value)
            {
                while (value > VariableMask)
                {
                    WriteByte((byte)(value | VariableMore));
                    value >>= VariableBits;
                }

                WriteByte((byte)value);
            }

            public void WriteVariableUInt32(uint value)
            {
                WriteVariableUInt64(value);
            }

            // Validation refused a negative value before.
            public void WriteVariableInt32(int value)
            {
                WriteVariableUInt64((ulong)value);
            }

            public void WriteVariableInt64(long value)
            {
                WriteVariableUInt64((ulong)value);
            }

            public void WriteSingle(float value)
            {
                WriteInt32(BitConverter.SingleToInt32Bits(value));
            }

            // The byte order of Guid.ToByteArray.
            public void WriteGuid(Guid value)
            {
                if (!value.TryWriteBytes(buffer.Slice(position)))
                {
                    throw new InvalidOperationException("Realtime packet is too small for its identifier.");
                }

                position += GuidSize;
            }

            public void WriteString(string value)
            {
                var length = Encoding.UTF8.GetBytes(value.AsSpan(), buffer.Slice(position + sizeof(ushort)));
                WriteUInt16((ushort)length);
                position += length;
            }

            // Every allocated packet is sized exactly, so a mismatch is a generator defect.
            public byte[] Finish()
            {
                if (packet == null || position != packet.Length)
                {
                    throw new InvalidOperationException("Realtime packet size does not match its encoded bytes.");
                }

                return packet;
            }
        }

        // Reads little-endian values and reports the first truncated or malformed one.
        private ref struct PacketReader
        {
            private readonly ReadOnlySpan<byte> data;
            private int position;

            public PacketReader(ReadOnlySpan<byte> data)
            {
                this.data = data;
                position = 0;
            }

            public bool TryReadByte(out byte value, out string error)
            {
                if (!Has(sizeof(byte), "Packet byte is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = data[position];
                position++;
                return true;
            }

            // Any non-zero byte reads as true.
            public bool TryReadBoolean(out bool value, out string error)
            {
                if (!Has(sizeof(byte), "Packet boolean is incomplete.", out error))
                {
                    value = false;
                    return false;
                }

                value = data[position] != 0;
                position++;
                return true;
            }

            public bool TryReadUInt16(out ushort value, out string error)
            {
                if (!Has(sizeof(ushort), "Packet unsigned integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(position));
                position += sizeof(ushort);
                return true;
            }

            public bool TryReadUInt32(out uint value, out string error)
            {
                if (!Has(sizeof(uint), "Packet unsigned integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position));
                position += sizeof(uint);
                return true;
            }

            public bool TryReadUInt64(out ulong value, out string error)
            {
                if (!Has(sizeof(ulong), "Packet unsigned integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(position));
                position += sizeof(ulong);
                return true;
            }

            public bool TryReadInt16(out short value, out string error)
            {
                if (!Has(sizeof(short), "Packet integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(position));
                position += sizeof(short);
                return true;
            }

            // Three bytes, sign-extended into an int.
            public bool TryReadInt24(out int value, out string error)
            {
                if (!Has(Int24Size, "Packet integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                var bits = data[position] | (data[position + 1] << 8) | (data[position + 2] << 16);
                value = (bits << 8) >> 8;
                position += Int24Size;
                return true;
            }

            public bool TryReadInt32(out int value, out string error)
            {
                if (!Has(sizeof(int), "Packet integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(position));
                position += sizeof(int);
                return true;
            }

            public bool TryReadInt64(out long value, out string error)
            {
                if (!Has(sizeof(long), "Packet integer is incomplete.", out error))
                {
                    value = 0;
                    return false;
                }

                value = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(position));
                position += sizeof(long);
                return true;
            }

            public bool TryReadVariableUInt64(out ulong value, out string error)
            {
                return TryReadVariable(ulong.MaxValue, out value, out error);
            }

            public bool TryReadVariableUInt32(out uint value, out string error)
            {
                var read = TryReadVariable(uint.MaxValue, out var wide, out error);
                value = (uint)wide;
                return read;
            }

            public bool TryReadVariableInt32(out int value, out string error)
            {
                var read = TryReadVariable(int.MaxValue, out var wide, out error);
                value = (int)wide;
                return read;
            }

            public bool TryReadVariableInt64(out long value, out string error)
            {
                var read = TryReadVariable(long.MaxValue, out var wide, out error);
                value = (long)wide;
                return read;
            }

            // Every value has one encoding: a last byte of 0 after another byte is refused, and so
            // is a value above the maximum of its type, which is all ones.
            private bool TryReadVariable(ulong maximum, out ulong value, out string error)
            {
                value = 0;
                for (var shift = 0; ; shift += VariableBits)
                {
                    if (!Has(sizeof(byte), "Packet integer is incomplete.", out error))
                    {
                        value = 0;
                        return false;
                    }

                    var next = data[position];
                    position++;
                    var bits = (ulong)(next & VariableMask);
                    if ((shift > 0 && next == 0) || shift >= 64 || bits > maximum >> shift)
                    {
                        value = 0;
                        error = "Packet integer is invalid.";
                        return false;
                    }

                    value |= bits << shift;
                    if ((next & VariableMore) == 0)
                    {
                        return true;
                    }
                }
            }

            public bool TryReadSingle(out float value, out string error)
            {
                if (!Has(sizeof(float), "Packet number is incomplete.", out error))
                {
                    value = 0f;
                    return false;
                }

                value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(position)));
                position += sizeof(float);
                if (!IsFinite(value))
                {
                    error = "Packet number is not finite.";
                    return false;
                }

                return true;
            }

            public bool TryReadGuid(out Guid value, out string error)
            {
                if (!Has(GuidSize, "Packet identifier is incomplete.", out error))
                {
                    value = Guid.Empty;
                    return false;
                }

                value = new Guid(data.Slice(position, GuidSize));
                position += GuidSize;
                return true;
            }

            // Text has 1 to maximumLength UTF-16 characters, or 0 with allowBlank, and at
            // most four bytes per character. Whitespace is read as is: validation decides
            // whether blank text is valid.
            public bool TryReadString(int maximumLength, out string value, out string error, bool allowBlank = false)
            {
                value = string.Empty;
                if (!Has(sizeof(ushort), "Packet string is invalid.", out error))
                {
                    return false;
                }

                var byteLength = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(position));
                position += sizeof(ushort);
                if ((byteLength == 0 && !allowBlank) || byteLength > maximumLength * 4)
                {
                    error = "Packet string length is invalid.";
                    return false;
                }

                if (!Has(byteLength, "Packet string is incomplete.", out error))
                {
                    return false;
                }

                try
                {
                    value = StrictUtf8.GetString(data.Slice(position, byteLength));
                }
                catch (DecoderFallbackException)
                {
                    value = string.Empty;
                    error = "Packet string is invalid.";
                    return false;
                }

                position += byteLength;
                if (value.Length > maximumLength)
                {
                    error = "Packet string exceeds its character limit.";
                    return false;
                }

                return true;
            }

            public bool TryFinish(out string error)
            {
                if (position == data.Length)
                {
                    error = string.Empty;
                    return true;
                }

                error = "Packet contains trailing data.";
                return false;
            }

            private bool Has(int count, string incomplete, out string error)
            {
                if (data.Length - position >= count)
                {
                    error = string.Empty;
                    return true;
                }

                error = incomplete;
                return false;
            }
        }
    }
}
