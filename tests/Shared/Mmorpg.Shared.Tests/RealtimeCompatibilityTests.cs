using System.Buffers.Binary;
using Mmorpg.GameProtocol;

namespace Mmorpg.Shared.Tests;

public sealed class RealtimeCompatibilityTests
{
    [Fact]
    public void TheExceptionIsDirectionalAndDoesNotAdvanceWithTheSchema()
    {
        Assert.Equal(63, RealtimeProtocol.Version);
        Assert.True(RealtimeCompatibility.CanServe(63, 62));
        Assert.False(RealtimeCompatibility.CanServe(62, 63));
        Assert.False(RealtimeCompatibility.CanServe(63, 61));
        Assert.False(RealtimeCompatibility.CanServe(64, 63));
    }

    [Fact]
    public void AConnectionPinsTheFirstJoinVersionAndRejectsASwitch()
    {
        var request = RealtimeJoinProof.CreateRequest(new byte[32], Guid.NewGuid(), "shard");
        var current = RealtimeProtocol.EncodeJoinRequest(request);
        var previous = current.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(previous.AsSpan(4), 62);
        ushort wire = 0;
        Assert.False(RealtimeProtocol.TryDecodeJoinRequest(previous, out _, out _));
        Assert.True(RealtimeCompatibility.NormalizeClientPacket(previous, ref wire, out var type));
        Assert.Equal(RealtimeMessageType.JoinRequest, type);
        Assert.Equal(62, wire);
        Assert.Equal(current, previous);
        Assert.False(RealtimeCompatibility.NormalizeClientPacket(current, ref wire, out _));
        Assert.False(RealtimeCompatibility.NormalizeClientPacket([], ref wire, out _));
        Assert.True(RealtimeProtocol.TryDecodeJoinRequest(previous, out var decoded, out _));
        Assert.Equal(request.TicketId, decoded.TicketId);
    }

    [Fact]
    public void PreviousClientsLoseOnlyTheOptionalDeathPoseAndSharedFramesStayIntact()
    {
        var visible = RealtimeProtocol.EncodeCombatantState(new RealtimeCombatantState(
            7, 3, 0, 100, RealtimeCombatLifeState.Dead, false, 0, 0, 0, 0, true, true));
        var owner = RealtimeProtocol.EncodeOwnerCombatState(new RealtimeOwnerCombatState(
            3, 3, 0, 100, 0, 100, RealtimeCombatLifeState.Dead, 1, 0, false, 0,
            RealtimeCombatAttackStatus.Dead, 0, 0, Guid.Empty, 0, true));
        var stop = RealtimeProtocol.EncodeServerDisconnect("server_shutdown", "Stopping.");
        foreach (var frame in new[] { visible, owner, stop })
        {
            var original = frame.ToArray();
            var buffer = new byte[frame.Length];
            var written = RealtimeCompatibility.WritePrevious(frame, buffer);
            Assert.Equal(original, frame);
            Assert.Equal(62, BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(4)));
            Assert.Equal(frame.Length - (frame == stop ? 0 : 1), written);
            Assert.Equal(frame[6..written], buffer[6..written]);
        }
    }
}
