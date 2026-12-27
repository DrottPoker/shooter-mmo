using LiteNetLib;
using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Realtime;

// One wire version per NetPeer. The adapter is cached in NetPeer.Tag, so resolving
// a peer by id keeps its current semantics and allocates at most once per connection. A NetPeer
// is the peer's endpoint, by which the transport's sealing layer keeps its keys.
internal sealed class LiteNetLibPeerConnection : IRealtimePeerConnection
{
    private readonly RealtimeWorkerTransportSecurity security;

    private LiteNetLibPeerConnection(NetPeer peer, RealtimeWorkerTransportSecurity security)
    {
        Peer = peer;
        this.security = security;
    }

    private ushort wireVersion;

    public ushort WireVersion => wireVersion == 0 ? RealtimeProtocol.Version : wireVersion;

    public bool TryReadMessageType(byte[] packet, out RealtimeMessageType type)
    {
        return RealtimeCompatibility.NormalizeClientPacket(packet, ref wireVersion, out type);
    }

    public byte[] ForClient(byte[] packet)
    {
        if (WireVersion == RealtimeProtocol.Version)
        {
            return packet;
        }

        Span<byte> buffer = stackalloc byte[RealtimeProtocol.MaximumPacketSize];
        return buffer[..RealtimeCompatibility.WritePrevious(packet, buffer)].ToArray();
    }

    public NetPeer Peer { get; }

    public int Id => Peer.Id;

    // The place that this connection holds until it joins. A loopback peer has none.
    public PeerReservation? Reservation { get; set; }

    public bool IsSealed => security.IsSealed(Peer);

    public static LiteNetLibPeerConnection For(NetPeer peer, RealtimeWorkerTransportSecurity security)
    {
        return (LiteNetLibPeerConnection)(peer.Tag ??= new LiteNetLibPeerConnection(peer, security));
    }

    public void Seal(RealtimeTransportKeys keys)
    {
        security.Install(Peer, keys);
    }

    public void Send(byte[] data, byte channel, DeliveryMethod deliveryMethod)
    {
        Peer.Send(ForClient(data), channel, deliveryMethod);
    }

    // LiteNetLib copies the bytes into a pooled packet before it returns.
    public void Send(ReadOnlySpan<byte> data, byte channel, DeliveryMethod deliveryMethod)
    {
        if (WireVersion == RealtimeProtocol.Version)
        {
            Peer.Send(data, channel, deliveryMethod);
            return;
        }

        Span<byte> buffer = stackalloc byte[RealtimeProtocol.MaximumPacketSize];
        var packets = RealtimeCompatibility.PreviousPacketCount(data);
        for (var index = 0; index < packets; index++)
        {
            var length = RealtimeCompatibility.WritePrevious(data, buffer, index);
            Peer.Send(buffer[..length], channel, deliveryMethod);
        }
    }

    // LiteNetLib raises its delivery event with the disconnect as the token once the client
    // acknowledged the packet; the transport's handler marks it.
    public void SendDisconnectReason(byte[] data, byte channel, RealtimePendingDisconnect disconnect)
    {
        Peer.SendWithDeliveryEvent(ForClient(data), channel, DeliveryMethod.ReliableOrdered, disconnect);
    }

    public int GetPacketsCountInReliableQueue(byte channelNumber, bool ordered)
    {
        return Peer.GetPacketsCountInReliableQueue(channelNumber, ordered);
    }
}
