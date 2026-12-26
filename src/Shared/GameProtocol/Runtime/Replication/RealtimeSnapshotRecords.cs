using System;
using System.Buffers.Binary;

namespace Mmorpg.GameProtocol
{
    // The hand-written codec of the entity records in a SimulationSnapshot. A record is 8 bytes
    // that are the same for every recipient, except for its top 5 bits, which hold how far its
    // entity id is from the one before it in the chunk; an id that is farther away adds 1 to 4
    // bytes. x and z travel as the low 16 bits of their step, which the chunk's origin completes.
    // Every chunk decodes on its own, so a lost, late, or reordered one harms no other. The
    // version lock cannot see this layout: a change needs a new protocol version by hand.
    public static partial class RealtimeProtocol
    {
        // The bytes of a record whose entity id follows the one before it closely, and the most
        // bytes that the id of a distant one adds.
        public const int SnapshotRecordSize = sizeof(ulong);
        public const int MaximumSnapshotIdBytes = 4;

        // The horizontal steps of 1/128 m in one step of a chunk's origin, 2 m, and how many
        // horizontal steps a position may be from the origin, 256 m.
        public const int SnapshotOriginSteps = 256;
        public const int SnapshotWindowSteps = 1 << 15;

        // An id at most this far behind the one before it needs no more than the 5 bits.
        public const int MaximumDirectEntityIdSteps = 28;

        private const int SnapshotIdShift = 59;
        private const int SnapshotIdBitsMask = 0x1F;
        private const int SnapshotYawMask = RealtimeEntitySnapshot.YawSteps - 1;
        private const int SnapshotGroundedBit = RealtimeEntitySnapshot.YawSteps;
        // The most records in one snapshot packet of version 63.
        private const int PreviousSnapshotRecords = 71;

        private const int SnapshotChunkFieldsPosition = HeaderSize + (2 * sizeof(uint));

        // The 8 bytes of a record without its entity id bits, for quantized values in range.
        public static ulong PackSnapshotRecord(int quantizedX, short quantizedY, int quantizedZ, ushort yawStep, bool isGrounded)
        {
            return (ushort)quantizedX
                | ((ulong)(ushort)quantizedY << 16)
                | ((ulong)(ushort)quantizedZ << 32)
                | ((ulong)(uint)((yawStep & SnapshotYawMask) | (isGrounded ? SnapshotGroundedBit : 0)) << 48);
        }

        // The origin nearest to a horizontal step.
        public static short SnapshotOriginOf(int quantized)
        {
            return (short)Math.Min(short.MaxValue, (quantized + (SnapshotOriginSteps / 2)) >> 8);
        }

        // Whether a horizontal step is close enough to the origin for a record.
        public static bool IsInSnapshotWindow(int quantized, short origin)
        {
            return (uint)(quantized - (origin * SnapshotOriginSteps) + SnapshotWindowSteps) < 2u * SnapshotWindowSteps;
        }

        // Starts a chunk in destination and returns the position of its first record. The caller
        // appends records with AppendSnapshotRecord, in ascending order of their entity ids, and
        // ends the chunk with FinishSnapshotChunk.
        public static int StartSnapshotChunk(Span<byte> destination, uint snapshotSequence, uint serverTick, short originX, short originZ)
        {
            var writer = StartPacket(destination, RealtimeMessageType.SimulationSnapshot);
            writer.WriteUInt32(snapshotSequence);
            writer.WriteUInt32(serverTick);
            writer.WriteUInt32(0);
            writer.WriteInt16(originX);
            writer.WriteInt16(originZ);
            writer.WriteByte(0);
            return writer.Position;
        }

        // Writes one record at the start of destination, which must have room for the 12 bytes of
        // the largest, and returns its size. previousEntityId is 0 for the first one.
        public static int AppendSnapshotRecord(Span<byte> destination, uint previousEntityId, uint entityId, ulong record)
        {
            var step = entityId - previousEntityId - 1u;
            if (step < MaximumDirectEntityIdSteps)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(destination, record | ((ulong)step << SnapshotIdShift));
                return SnapshotRecordSize;
            }

            step -= MaximumDirectEntityIdSteps;
            var idBytes = SnapshotIdBytes(step);
            BinaryPrimitives.WriteUInt64LittleEndian(
                destination,
                record | ((ulong)(uint)(MaximumDirectEntityIdSteps - 1 + idBytes) << SnapshotIdShift));
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(SnapshotRecordSize), step);
            return SnapshotRecordSize + idBytes;
        }

        // Writes what is known once every chunk of the snapshot is built.
        public static void FinishSnapshotChunk(Span<byte> chunk, ushort chunkIndex, ushort chunkCount, int recordCount)
        {
            if (chunkIndex >= chunkCount || recordCount < 1 || recordCount > MaximumSnapshotEntitiesPerChunk)
            {
                throw new ArgumentException("Simulation snapshot is invalid.");
            }

            BinaryPrimitives.WriteUInt16LittleEndian(chunk.Slice(SnapshotChunkFieldsPosition), chunkIndex);
            BinaryPrimitives.WriteUInt16LittleEndian(chunk.Slice(SnapshotChunkFieldsPosition + sizeof(ushort)), chunkCount);
            chunk[SimulationSnapshotPacketHeaderSize - 1] = (byte)recordCount;
        }

        private static int SnapshotIdBytes(uint step)
        {
            return step <= 0xFF ? 1 : step <= 0xFFFF ? 2 : step <= 0xFF_FFFF ? 3 : 4;
        }

        // The ids ascend, every position is within the window, and the packet fits its limit.
        private static bool SatisfiesRules(RealtimeSimulationSnapshot snapshot)
        {
            var previous = 0u;
            foreach (var entity in snapshot.Entities)
            {
                if (entity.EntityId <= previous
                    || !IsInSnapshotWindow(entity.QuantizedX, snapshot.OriginX)
                    || !IsInSnapshotWindow(entity.QuantizedZ, snapshot.OriginZ))
                {
                    return false;
                }

                previous = entity.EntityId;
            }

            return SimulationSnapshotPacketHeaderSize - 1 + SizeOfSimulationSnapshotEntities(snapshot) <= MaximumUnreliablePacketSize;
        }

        private static int SizeOfSimulationSnapshotEntities(RealtimeSimulationSnapshot snapshot)
        {
            var size = 1 + (snapshot.Entities.Length * SnapshotRecordSize);
            var previous = 0u;
            foreach (var entity in snapshot.Entities)
            {
                var step = entity.EntityId - previous - 1u;
                size += step < MaximumDirectEntityIdSteps ? 0 : SnapshotIdBytes(step - MaximumDirectEntityIdSteps);
                previous = entity.EntityId;
            }

            return size;
        }

        private static void WriteSimulationSnapshotEntities(ref PacketWriter writer, RealtimeSimulationSnapshot snapshot)
        {
            writer.WriteByte((byte)snapshot.Entities.Length);
            Span<byte> bytes = stackalloc byte[SnapshotRecordSize + MaximumSnapshotIdBytes];
            var previous = 0u;
            foreach (var entity in snapshot.Entities)
            {
                var size = AppendSnapshotRecord(
                    bytes,
                    previous,
                    entity.EntityId,
                    PackSnapshotRecord(entity.QuantizedX, entity.QuantizedY, entity.QuantizedZ, entity.YawStep, entity.IsGrounded));
                for (var index = 0; index < size; index++)
                {
                    writer.WriteByte(bytes[index]);
                }

                previous = entity.EntityId;
            }
        }

        private static bool TryReadSimulationSnapshotEntities(
            ref PacketReader reader,
            uint snapshotSequence,
            uint serverTick,
            ushort chunkIndex,
            ushort chunkCount,
            short originX,
            short originZ,
            out RealtimeEntitySnapshot[] entities,
            out string error)
        {
            entities = null;
            if (!reader.TryReadByte(out var count, out error))
            {
                return false;
            }

            if (count < 1 || count > MaximumSnapshotEntitiesPerChunk)
            {
                error = "Simulation snapshot entities count is invalid.";
                return false;
            }

            var decoded = new RealtimeEntitySnapshot[count];
            var previous = 0ul;
            for (var index = 0; index < decoded.Length; index++)
            {
                if (!reader.TryReadUInt64(out var record, out error)
                    || !TryReadSnapshotIdStep(ref reader, (int)(record >> SnapshotIdShift) & SnapshotIdBitsMask, out var step, out error))
                {
                    return false;
                }

                previous += step + 1ul;
                var quantizedX = CompleteHorizontal((ushort)record, originX);
                var quantizedZ = CompleteHorizontal((ushort)(record >> 32), originZ);
                if (previous > uint.MaxValue
                    || !RealtimeEntitySnapshot.IsHorizontalStep(quantizedX)
                    || !RealtimeEntitySnapshot.IsHorizontalStep(quantizedZ))
                {
                    error = "Simulation snapshot entities are invalid.";
                    return false;
                }

                var pose = (int)(record >> 48);
                decoded[index] = new RealtimeEntitySnapshot(
                    (uint)previous,
                    quantizedX,
                    (short)(record >> 16),
                    quantizedZ,
                    (ushort)(pose & SnapshotYawMask),
                    (pose & SnapshotGroundedBit) != 0);
            }

            entities = decoded;
            return true;
        }

        // How many ids lie between the record's entity and the one before it. The ids beyond the
        // direct ones must use as few bytes as hold them, so a record has one encoding.
        private static bool TryReadSnapshotIdStep(ref PacketReader reader, int idBits, out uint step, out string error)
        {
            step = (uint)idBits;
            error = string.Empty;
            if (idBits < MaximumDirectEntityIdSteps)
            {
                return true;
            }

            var idBytes = idBits - MaximumDirectEntityIdSteps + 1;
            var beyond = 0u;
            for (var index = 0; index < idBytes; index++)
            {
                if (!reader.TryReadByte(out var value, out error))
                {
                    return false;
                }

                beyond |= (uint)value << (8 * index);
            }

            if (SnapshotIdBytes(beyond) != idBytes || beyond > uint.MaxValue - MaximumDirectEntityIdSteps)
            {
                error = "Simulation snapshot entity id is invalid.";
                return false;
            }

            step = beyond + MaximumDirectEntityIdSteps;
            return true;
        }

        internal static int PreviousSnapshotPacketCount(ReadOnlySpan<byte> current)
        {
            return (current[SimulationSnapshotPacketHeaderSize - 1] + PreviousSnapshotRecords - 1) / PreviousSnapshotRecords;
        }

        // Writes the records of one packet of version 63 from a chunk of this version that the
        // worker built: the header without the origin, then 14 bytes per record.
        internal static int WritePreviousSnapshot(ReadOnlySpan<byte> current, Span<byte> destination, int packetIndex)
        {
            const int OriginPosition = SimulationSnapshotPacketHeaderSize - 1 - (2 * sizeof(short));
            var reader = new PacketReader(current);
            var writer = new PacketWriter(destination);
            for (var index = 0; index < OriginPosition; index++)
            {
                reader.TryReadByte(out var value, out _);
                writer.WriteByte(value);
            }

            reader.TryReadInt16(out var originX, out _);
            reader.TryReadInt16(out var originZ, out _);
            reader.TryReadByte(out var count, out _);
            var first = packetIndex * PreviousSnapshotRecords;
            var end = Math.Min(count, first + PreviousSnapshotRecords);
            if (packetIndex < 0 || first >= count)
            {
                throw new ArgumentOutOfRangeException(nameof(packetIndex));
            }

            writer.WriteByte((byte)(end - first));
            var entityId = 0u;
            for (var index = 0; index < end; index++)
            {
                if (!reader.TryReadUInt64(out var record, out var error)
                    || !TryReadSnapshotIdStep(ref reader, (int)(record >> SnapshotIdShift) & SnapshotIdBitsMask, out var step, out error))
                {
                    throw new ArgumentException(error, nameof(current));
                }

                entityId += step + 1u;
                if (index < first)
                {
                    continue;
                }

                writer.WriteUInt32(entityId);
                writer.WriteInt24(CompleteHorizontal((ushort)record, originX));
                writer.WriteInt16((short)(record >> 16));
                writer.WriteInt24(CompleteHorizontal((ushort)(record >> 32), originZ));
                writer.WriteUInt16((ushort)((int)(record >> 48) & (SnapshotGroundedBit | SnapshotYawMask)));
            }

            return writer.Position;
        }

        // The step nearest to the origin that has these low 16 bits.
        private static int CompleteHorizontal(ushort low, short origin)
        {
            var originStep = origin * SnapshotOriginSteps;
            return originStep + (short)(low - originStep);
        }
    }

    public sealed partial class RealtimeSimulationSnapshot
    {
        // A chunk whose origin is in the middle of its entities.
        public RealtimeSimulationSnapshot(
            uint snapshotSequence,
            uint serverTick,
            ushort chunkIndex,
            ushort chunkCount,
            RealtimeEntitySnapshot[] entities)
            : this(
                snapshotSequence,
                serverTick,
                chunkIndex,
                chunkCount,
                MiddleOf(entities, false),
                MiddleOf(entities, true),
                entities)
        {
        }

        private static short MiddleOf(RealtimeEntitySnapshot[] entities, bool alongZ)
        {
            var minimum = int.MaxValue;
            var maximum = int.MinValue;
            foreach (var entity in entities ?? Array.Empty<RealtimeEntitySnapshot>())
            {
                if (entity == null)
                {
                    continue;
                }

                var step = alongZ ? entity.QuantizedZ : entity.QuantizedX;
                minimum = Math.Min(minimum, step);
                maximum = Math.Max(maximum, step);
            }

            return minimum > maximum ? (short)0 : RealtimeProtocol.SnapshotOriginOf(minimum + ((maximum - minimum) / 2));
        }
    }
}
