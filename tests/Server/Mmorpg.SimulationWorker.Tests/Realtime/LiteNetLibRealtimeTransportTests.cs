using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LiteNetLib;
using LiteNetLib.Layers;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed class LiteNetLibRealtimeTransportTests
{
    [Fact]
    public void PacketPoolCoversOneBroadcastOfTheDefaultBudget()
    {
        // 1000 owner packets, 16 reliable packets in flight for each player, and 38 MiB/s at 15
        // snapshots per second in 512-byte shares.
        Assert.Equal(22_188, LiteNetLibRealtimeTransport.PacketPoolSizeFor(1_000, 39_845_888 / 15));

        // 200 connections that all see each other queue 200 owner packets and 200 times nine
        // remote chunks, which the pool must hold.
        Assert.True(LiteNetLibRealtimeTransport.PacketPoolSizeFor(200, 39_845_888 / 15) >= 2_000);
    }

    [Fact]
    public void PacketPoolStaysWithinItsBounds()
    {
        Assert.Equal(1_000, LiteNetLibRealtimeTransport.PacketPoolSizeFor(1, 1_024));
        Assert.Equal(65_536, LiteNetLibRealtimeTransport.PacketPoolSizeFor(20_000, int.MaxValue));
    }

    // Pins the limit against the LiteNetLib in use: data of exactly the limit arrives whole over
    // loopback, and the worker's transport refuses one byte more, which LiteNetLib would turn
    // into zeros.
    [Fact]
    public async Task DisconnectDataOfTheLimitArrivesWholeAndMoreIsRefused()
    {
        await using var loopback = await LoopbackPeer.ConnectAsync("Limit Listener");
        var data = new byte[RealtimeDisconnectData.MaximumBytes];
        new Random(7).NextBytes(data);

        Assert.Throws<ArgumentException>(
            () => loopback.Transport.DisconnectPeer(loopback.Peer, new byte[RealtimeDisconnectData.MaximumBytes + 1]));
        loopback.Transport.DisconnectPeer(loopback.Peer, data);
        await loopback.PollUntilAsync(() => loopback.Client.IsDisconnected, "the disconnect");

        Assert.Equal(DisconnectReason.RemoteConnectionClose, loopback.Client.DisconnectReason);
        Assert.Equal(data, loopback.Client.DisconnectData);
    }

    // LiteNetLib's delivery event, not its outgoing queue, says that the client has the reason:
    // the queue is empty as soon as the packet left once.
    [Fact]
    public async Task TheClientsAcknowledgementMarksTheReasonAcknowledged()
    {
        await using var loopback = await LoopbackPeer.ConnectAsync("Acknowledging Listener");
        var disconnect = new RealtimePendingDisconnect(null, DateTime.UtcNow);

        loopback.Peer.SendDisconnectReason(RealtimeProtocol.EncodeLeaveAccepted(20), RealtimeProtocol.SessionChannel, disconnect);
        await loopback.PollUntilAsync(() => disconnect.Acknowledged, "the acknowledgement");

        Assert.True(loopback.Client.Has(RealtimeMessageType.LeaveAccepted));
    }

    // LiteNetLib's plain refusal makes a peer that sends its answer again every 300 ms until the
    // other side confirms it, which a forged address never does. A key that is no text is refused like
    // any other and is no failure of the loop.
    [Theory]
    [InlineData(new byte[] { 4, 0, (byte)'k', (byte)'e', (byte)'y' })]
    [InlineData(new byte[] { 3, 0, 0xFF, 0xFF })]
    [InlineData(new byte[0])]
    public async Task ARefusedConnectionGetsOneAnswerAndLeavesNothingBehind(byte[] key)
    {
        using var fixture = new RealtimeLoopFixture();
        var config = RealtimeServerHarness.CreateConfig(LoopbackPeer.FindAvailableUdpPort(), new RealtimeServerHarnessOptions());
        var transport = StartTransport(fixture, config, new PeerAdmissionGuard(config.Admission), new ConnectedPeers());
        var silent = new SilentLayer();
        var client = new NetManager(new EventBasedNetListener(), silent) { ReconnectDelay = 60_000 };
        try
        {
            Assert.True(client.Start());
            client.Connect("127.0.0.1", config.UdpPort, NetDataWriter.FromBytes(key, copy: true));
            var started = Stopwatch.StartNew();
            while (started.Elapsed < TimeSpan.FromSeconds(1))
            {
                transport.PollEvents();
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }

            Assert.Equal(1, silent.Received);
            Assert.Equal(0, fixture.LoopGuard.TotalFailures);
        }
        finally
        {
            client.Stop();
            transport.Stop();
        }
    }

    // The limits hold for a connection from the moment it is accepted. A silent one that lost its
    // place is gone at once, so nothing it sent before is handled any more.
    [Theory]
    [InlineData(1, 100)]
    [InlineData(100, 1)]
    public async Task ASilentConnectionGivesItsPlaceToANewOne(int unauthenticatedPeers, int maxConnections)
    {
        using var fixture = new RealtimeLoopFixture();
        var time = new SteppedTimeProvider(DateTimeOffset.UnixEpoch);
        var config = RealtimeServerHarness.CreateConfig(LoopbackPeer.FindAvailableUdpPort(), new RealtimeServerHarnessOptions()) with
        {
            MaxConnections = maxConnections
        };
        var guard = new PeerAdmissionGuard(new AdmissionConfig(unauthenticatedPeers, 8, 100, 100, 1_024), time)
        {
            ExemptsLoopback = false
        };
        var lifecycle = new ConnectedPeers();
        var transport = StartTransport(fixture, config, guard, lifecycle);
        using var silent = new RealtimeRecordingClient("silent", null);
        using var early = new RealtimeRecordingClient("early", null);
        using var later = new RealtimeRecordingClient("later", null);
        try
        {
            silent.Connect(config.UdpPort);
            await PollUntilAsync(() => silent.IsConnected && lifecycle.PeerIds.Count == 1);
            early.Connect(config.UdpPort);
            await PollUntilAsync(() => early.IsDisconnected);
            Assert.True(transport.TryGetConnectedPeer(lifecycle.PeerIds[0], out _));

            time.Advance(PeerAdmissionGuard.SilentPeerGrace);
            later.Connect(config.UdpPort);
            await PollUntilAsync(() => !transport.TryGetConnectedPeer(lifecycle.PeerIds[0], out _));
            Assert.Equal([lifecycle.PeerIds[0]], lifecycle.DisconnectedPeerIds);

            // The event of the silent connection comes too, and leaves the place of the new one alone.
            await PollUntilAsync(() => later.IsConnected && lifecycle.DisconnectedPeerIds.Count == 2);
            Assert.Equal(1, guard.UnauthenticatedRemotePeerCount);
        }
        finally
        {
            transport.Stop();
        }

        async Task PollUntilAsync(Func<bool> condition)
        {
            using var timeout = RealtimeServerHarness.CreateTimeout();
            while (true)
            {
                foreach (var client in new[] { silent, early, later })
                {
                    client.PollEvents();
                }

                transport.PollEvents();
                if (condition())
                {
                    return;
                }

                await Task.Delay(5, timeout.Token);
            }
        }
    }

    private static LiteNetLibRealtimeTransport StartTransport(
        RealtimeLoopFixture fixture,
        SimulationWorkerConfig config,
        PeerAdmissionGuard guard,
        ConnectedPeers lifecycle)
    {
        var transport = new LiteNetLibRealtimeTransport(
            config,
            new RealtimeConnectionAdmission(config, null, guard, fixture.Metrics),
            fixture.LoopGuard,
            fixture.Logger);
        transport.Start(
            lifecycle,
            new RealtimeMessageDispatcher(fixture.Registry, fixture.Sender, fixture.Metrics, NullLogger.Instance, new RealtimeMessageRoutes()));
        return transport;
    }

    [Fact]
    public void AReasonThatFitsTravelsAsItIs()
    {
        var leave = RealtimeProtocol.EncodeLeaveAccepted(3_600);
        var disconnect = RealtimeProtocol.EncodeServerDisconnect("udp_rate_limited", "The realtime connection exceeded its inbound UDP quota.");

        Assert.Same(leave, RealtimeDisconnectData.Fit(leave));
        Assert.Same(disconnect, RealtimeDisconnectData.Fit(disconnect));
    }

    // A reason of more than 1,014 and at most the 1,200 bytes of a packet does not fit: the data
    // keeps the code whole and as much of the log message as fits, cut between whole characters.
    [Theory]
    [InlineData(0x20AC, false)]
    [InlineData(0x1F600, false)]
    [InlineData(0x20AC, true)]
    public void AReasonThatDoesNotFitKeepsItsCodeAndCutsItsMessage(int codePoint, bool joinRejected)
    {
        var character = char.ConvertFromUtf32(codePoint);
        // The protocol's longest code, 64 characters, and a message of about 1,100 UTF-8 bytes
        // within its 512 UTF-16 characters.
        var code = new string('c', 64);
        var bytesPerCharacter = Encoding.UTF8.GetByteCount(character);
        var message = string.Concat(Enumerable.Repeat(
            character,
            Math.Min(512 / character.Length, 1_100 / bytesPerCharacter)));
        var packet = joinRejected
            ? RealtimeProtocol.EncodeJoinRejected(code, message)
            : RealtimeProtocol.EncodeServerDisconnect(code, message);
        Assert.True(packet.Length > RealtimeDisconnectData.MaximumBytes);

        var data = RealtimeDisconnectData.Fit(packet);

        Assert.True(data.Length <= RealtimeDisconnectData.MaximumBytes);
        Assert.True(data.Length > RealtimeDisconnectData.MaximumBytes - bytesPerCharacter);
        RealtimeError fitted;
        string error;
        Assert.True(
            joinRejected
                ? RealtimeProtocol.TryDecodeJoinRejected(data, out fitted, out error)
                : RealtimeProtocol.TryDecodeServerDisconnect(data, out fitted, out error),
            error);
        Assert.Equal(code, fitted.Code);
        Assert.StartsWith(fitted.Message, message, StringComparison.Ordinal);
        Assert.Equal(0, fitted.Message.Length % character.Length);
    }

    [Fact]
    public void OnlyAMessageThatEndsTheSessionIsAReason()
    {
        Assert.Throws<ArgumentException>(
            () => RealtimeDisconnectData.Fit(RealtimeProtocol.EncodeLeaveRequest(Guid.NewGuid().ToString())));
        Assert.Throws<ArgumentException>(() => RealtimeDisconnectData.Fit(new byte[3]));
    }

    // A client that wraps its datagrams as clear ones, and counts what it gets without reading it.
    private sealed class SilentLayer() : PacketLayerBase(RealtimeDatagram.MaximumOverhead)
    {
        private int received;

        public int Received => Volatile.Read(ref received);

        public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length)
        {
            Interlocked.Increment(ref received);
            length = 0;
        }

        public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
        {
            RealtimeDatagram.WrapClear(data, offset, ref length);
        }
    }

    // The worker's own transport on a free loopback port with one recording client connected.
    private sealed class LoopbackPeer : IAsyncDisposable
    {
        private readonly RealtimeLoopFixture fixture;

        private LoopbackPeer(RealtimeLoopFixture fixture, LiteNetLibRealtimeTransport transport, RealtimeRecordingClient client)
        {
            this.fixture = fixture;
            Transport = transport;
            Client = client;
        }

        public LiteNetLibRealtimeTransport Transport { get; }

        public RealtimeRecordingClient Client { get; }

        public IRealtimePeerConnection Peer { get; private set; } = null!;

        public static async Task<LoopbackPeer> ConnectAsync(string name)
        {
            var fixture = new RealtimeLoopFixture();
            var config = RealtimeServerHarness.CreateConfig(FindAvailableUdpPort(), new RealtimeServerHarnessOptions());
            var lifecycle = new ConnectedPeers();
            var transport = StartTransport(fixture, config, new PeerAdmissionGuard(config.Admission), lifecycle);
            var loopback = new LoopbackPeer(fixture, transport, new RealtimeRecordingClient(name, null));
            loopback.Client.UseKeysOf(name);
            loopback.Client.Connect(config.UdpPort);
            await loopback.PollUntilAsync(
                () => loopback.Client.IsConnected && lifecycle.PeerIds.Count == 1,
                "the client to connect");
            Assert.True(transport.TryGetConnectedPeer(lifecycle.PeerIds[0], out var peer));

            // As a join does, so what the worker sends next is sealed.
            using (var keys = RealtimeTestTickets.KeysOf(name))
            {
                peer.Seal(keys);
            }

            loopback.Peer = peer;
            return loopback;
        }

        public async Task PollUntilAsync(Func<bool> condition, string description)
        {
            using var timeout = RealtimeServerHarness.CreateTimeout();
            while (!condition())
            {
                Transport.PollEvents();
                Transport.FlushSends();
                Client.PollEvents();
                try
                {
                    await Task.Delay(5, timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    throw new TimeoutException($"Timed out waiting for {description}.");
                }
            }
        }

        public ValueTask DisposeAsync()
        {
            Client.Dispose();
            Transport.Stop();
            fixture.Dispose();
            return ValueTask.CompletedTask;
        }

        public static int FindAvailableUdpPort()
        {
            using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
        }
    }

    private sealed class ConnectedPeers : IRealtimePeerLifecycle
    {
        public List<int> PeerIds { get; } = [];

        public List<int> DisconnectedPeerIds { get; } = [];

        public void OnPeerConnected(int peerId, IPAddress address)
        {
            PeerIds.Add(peerId);
        }

        public void OnPeerDisconnected(int peerId, DisconnectReason reason)
        {
            DisconnectedPeerIds.Add(peerId);
        }
    }
}
