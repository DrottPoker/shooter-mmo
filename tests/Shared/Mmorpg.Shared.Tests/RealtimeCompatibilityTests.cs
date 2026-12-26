using System.Buffers.Binary;
using Mmorpg.GameProtocol;

namespace Mmorpg.Shared.Tests;

public sealed class RealtimeCompatibilityTests
{
    [Fact]
    public void TheExceptionIsDirectionalAndDoesNotAdvanceWithTheSchema()
    {
        Assert.Equal(64, RealtimeProtocol.Version);
        Assert.True(RealtimeCompatibility.CanServe(64, 63));
        Assert.False(RealtimeCompatibility.CanServe(63, 64));
        Assert.False(RealtimeCompatibility.CanServe(64, 62));
        Assert.False(RealtimeCompatibility.CanServe(65, 64));
    }

    [Fact]
    public void AConnectionPinsTheFirstJoinVersionAndRejectsASwitch()
    {
        var request = RealtimeJoinProof.CreateRequest(new byte[32], Guid.NewGuid(), "shard");
        var current = RealtimeProtocol.EncodeJoinRequest(request);
        var previous = current.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(previous.AsSpan(4), 63);
        ushort wire = 0;
        Assert.False(RealtimeProtocol.TryDecodeJoinRequest(previous, out _, out _));
        Assert.True(RealtimeCompatibility.NormalizeClientPacket(previous, ref wire, out var type));
        Assert.Equal(RealtimeMessageType.JoinRequest, type);
        Assert.Equal(63, wire);
        Assert.Equal(current, previous);
        Assert.False(RealtimeCompatibility.NormalizeClientPacket(current, ref wire, out _));
        Assert.False(RealtimeCompatibility.NormalizeClientPacket([], ref wire, out _));
        Assert.True(RealtimeProtocol.TryDecodeJoinRequest(previous, out var decoded, out _));
        Assert.Equal(request.TicketId, decoded.TicketId);
    }

    [Fact]
    public void EveryOtherMessageKeepsItsBodyAndSharedFramesStayIntact()
    {
        var visible = RealtimeProtocol.EncodeEntityDespawn(new RealtimeEntityDespawn(7, "left_interest"));
        var stop = RealtimeProtocol.EncodeServerDisconnect("server_shutdown", "Stopping.");
        foreach (var frame in new[] { visible, stop })
        {
            var original = frame.ToArray();
            var buffer = new byte[frame.Length];
            Assert.Equal(1, RealtimeCompatibility.PreviousPacketCount(frame));
            Assert.Equal(frame.Length, RealtimeCompatibility.WritePrevious(frame, buffer));
            Assert.Equal(original, frame);
            Assert.Equal(63, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(4)));
            Assert.Equal(frame[6..], buffer[6..]);
        }
    }

    // Version 63 carries every number of a combatant state at its full width: 59 bytes in all.
    [Fact]
    public void APreviousClientGetsACombatantStateInItsOwnLayout()
    {
        var current = RealtimeProtocol.EncodeCombatantState(new RealtimeCombatantState(
            70_000, 300, 90, 1_000, RealtimeCombatLifeState.Alive, true, 80_000, 90_000, 5, 123_456, true, false));
        var frame = new byte[RealtimeProtocol.MaximumPacketSize];
        var length = RealtimeCompatibility.WritePrevious(current, frame);

        Assert.True(current.Length <= 32, $"The state takes {current.Length} bytes.");
        Assert.Equal(1, RealtimeCompatibility.PreviousPacketCount(current));
        Assert.Equal(59, length);
        Assert.Equal((63, (byte)RealtimeMessageType.CombatantState), (BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(4)), frame[6]));
        Assert.Equal(70_000ul, BinaryPrimitives.ReadUInt64LittleEndian(frame.AsSpan(7)));
        Assert.Equal(300L, BinaryPrimitives.ReadInt64LittleEndian(frame.AsSpan(15)));
        Assert.Equal((90, 1_000), (BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(23)), BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(27))));
        Assert.Equal(((byte)RealtimeCombatLifeState.Alive, (byte)1), (frame[31], frame[32]));
        Assert.Equal((80_000ul, 90_000ul), (BinaryPrimitives.ReadUInt64LittleEndian(frame.AsSpan(33)), BinaryPrimitives.ReadUInt64LittleEndian(frame.AsSpan(41))));
        Assert.Equal((5, 123_456u), (BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(49)), BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(53))));
        Assert.Equal(((byte)1, (byte)0), (frame[57], frame[58]));
    }

    [Fact]
    public void AToolChangeIsNeverWrittenForThePreviousVersion()
    {
        var current = RealtimeProtocol.EncodeEntityToolChanged(new RealtimeEntityToolChanged(7, "tool.starter_pickaxe"));
        Assert.Throws<ArgumentException>(() => RealtimeCompatibility.WritePrevious(current, new byte[current.Length]));
    }

    // The layout of version 63, read here by hand: a 20-byte header and 14 bytes per record.
    [Fact]
    public void APreviousClientGetsTheRecordsOfASnapshotInItsOwnLayout()
    {
        var entities = Enumerable.Range(1, 100)
            .Select(index => new RealtimeEntitySnapshot((uint)(index * index * 40), -700_000 + (index * 300), (short)(index - 50), 900_000 - index, (ushort)(index * 10), index % 3 == 0))
            .ToArray();
        var current = RealtimeProtocol.EncodeSimulationSnapshot(new RealtimeSimulationSnapshot(11, 22, 1, 3, entities));
        var buffer = new byte[RealtimeProtocol.MaximumUnreliablePacketSize];
        var read = new List<(uint, int, short, int, int, bool)>();

        Assert.Equal(2, RealtimeCompatibility.PreviousPacketCount(current));
        for (var packet = 0; packet < 2; packet++)
        {
            var length = RealtimeCompatibility.WritePrevious(current, buffer, packet);
            var frame = buffer.AsSpan(0, length);
            Assert.Equal(63, BinaryPrimitives.ReadUInt16LittleEndian(frame[4..]));
            Assert.Equal((byte)RealtimeMessageType.SimulationSnapshot, frame[6]);
            Assert.Equal((11u, 22u), (BinaryPrimitives.ReadUInt32LittleEndian(frame[7..]), BinaryPrimitives.ReadUInt32LittleEndian(frame[11..])));
            Assert.Equal((1, 3), (BinaryPrimitives.ReadUInt16LittleEndian(frame[15..]), BinaryPrimitives.ReadUInt16LittleEndian(frame[17..])));
            Assert.Equal(packet == 0 ? 71 : 29, frame[19]);
            Assert.Equal(20 + (frame[19] * 14), length);
            for (var offset = 20; offset < length; offset += 14)
            {
                var record = frame[offset..];
                var pose = BinaryPrimitives.ReadUInt16LittleEndian(record[12..]);
                read.Add((
                    BinaryPrimitives.ReadUInt32LittleEndian(record),
                    Int24(record[4..]),
                    BinaryPrimitives.ReadInt16LittleEndian(record[7..]),
                    Int24(record[9..]),
                    pose & 1023,
                    (pose & 1024) != 0));
            }
        }

        Assert.Equal(entities.Select(entity => (entity.EntityId, entity.QuantizedX, entity.QuantizedY, entity.QuantizedZ, (int)entity.YawStep, entity.IsGrounded)), read);
        Assert.Throws<ArgumentOutOfRangeException>(() => RealtimeCompatibility.WritePrevious(current, buffer, 2));

        static int Int24(ReadOnlySpan<byte> bytes) => bytes[0] | (bytes[1] << 8) | ((sbyte)bytes[2] << 16);
    }
}
