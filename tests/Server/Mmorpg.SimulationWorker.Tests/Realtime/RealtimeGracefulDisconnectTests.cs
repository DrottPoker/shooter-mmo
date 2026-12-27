using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Pins how the worker ends a connection: the reliable message that says why goes first, the
// disconnect follows once the client acknowledged it or at the configured maximum, no sooner than
// the next supervision, and it carries the message as its data. The recording peers acknowledge
// on demand; the tests over real UDP lose the reliable copy through a relay.
public sealed class RealtimeGracefulDisconnectTests
{
    [Fact]
    public void TheDisconnectWaitsForTheAcknowledgementAndCarriesTheReason()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var player = fixture.ConnectPlayer(1);

        fixture.Sender.RejectProtocol(player.Peer, player.Context, "invalid_packet", "Realtime packet header is invalid.");
        for (var iteration = 0; iteration < 3; iteration++)
        {
            supervisor.EnforcePeerState();
        }

        Assert.Empty(fixture.Directory.Disconnected);
        var reason = Assert.Single(player.Peer.Sent);
        Assert.Equal(RealtimeMessageType.ServerDisconnect, reason.Type);
        Assert.Equal(LiteNetLib.DeliveryMethod.ReliableOrdered, reason.Delivery);

        player.Peer.AcknowledgeReasons();
        supervisor.EnforcePeerState();

        var disconnect = Assert.Single(fixture.Directory.Disconnected);
        Assert.Equal(1, disconnect.PeerId);
        Assert.Equal(reason.Data, disconnect.Data);
    }

    [Fact]
    public async Task WithoutAnAcknowledgementTheDisconnectGoesAtTheMaximum()
    {
        using var fixture = new RealtimeLoopFixture();
        var maximum = TimeSpan.FromMilliseconds(50);
        var supervisor = Supervisor(fixture, maximum);
        var player = fixture.ConnectPlayer(1);

        fixture.Sender.SendAndDisconnect(player.Peer, player.Context, RealtimeProtocol.EncodeLeaveAccepted(20));
        supervisor.EnforcePeerState();
        Assert.Empty(fixture.Directory.Disconnected);
        await Task.Delay(maximum + TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        supervisor.EnforcePeerState();

        var disconnect = Assert.Single(fixture.Directory.Disconnected);
        Assert.Equal(RealtimeProtocol.EncodeLeaveAccepted(20), disconnect.Data);
        Assert.True(DateTime.UtcNow - player.Context.PendingDisconnect!.RequestedAtUtc >= maximum);
    }

    // The reason goes out at the end of the loop iteration that decided the disconnect, so even
    // an acknowledgement that the test fakes at once waits for the next supervision.
    [Fact]
    public void TheDisconnectGoesNoSoonerThanTheNextSupervision()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var player = fixture.ConnectPlayer(1);

        fixture.Sender.SendAndDisconnect(
            player.Peer,
            player.Context,
            RealtimeProtocol.EncodeServerDisconnect("session_revoked", "The simulation session is no longer active."));
        player.Peer.AcknowledgeReasons();
        supervisor.EnforcePeerState();
        Assert.Empty(fixture.Directory.Disconnected);

        supervisor.EnforcePeerState();
        Assert.Single(fixture.Directory.Disconnected);
    }

    // A client takes the first message that ends its session, so a peer that already goes keeps
    // that reason, and the worker sends no second one.
    [Fact]
    public void APeerThatIsAlreadyGoingKeepsItsFirstReason()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var player = fixture.ConnectPlayer(1);
        var leave = RealtimeProtocol.EncodeLeaveAccepted(20);

        fixture.Sender.SendAndDisconnect(player.Peer, player.Context, leave);
        fixture.Sender.RejectProtocol(player.Peer, player.Context, "udp_rate_limited", "The realtime connection exceeded its inbound UDP quota.");
        player.Peer.AcknowledgeReasons();
        supervisor.EnforcePeerState();
        supervisor.EnforcePeerState();

        Assert.Equal(leave, Assert.Single(player.Peer.Sent).Data);
        Assert.Equal(leave, Assert.Single(fixture.Directory.Disconnected).Data);
    }

    // A reason that could not be sent is never acknowledged, so the peer goes at the next
    // supervision, and the disconnect still carries the reason.
    [Fact]
    public void AReasonThatCouldNotBeSentGoesWithTheDisconnectAtOnce()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var player = fixture.ConnectPlayer(1);
        player.Peer.FailReliableSends = true;
        var failuresBefore = fixture.LoopGuard.TotalFailures;

        fixture.Sender.RejectProtocol(player.Peer, player.Context, "invalid_packet", "Realtime packet header is invalid.");
        supervisor.EnforcePeerState();
        supervisor.EnforcePeerState();

        Assert.Empty(player.Peer.Sent);
        Assert.Equal(failuresBefore + 1, fixture.LoopGuard.TotalFailures);
        var disconnect = Assert.Single(fixture.Directory.Disconnected);
        Assert.True(RealtimeProtocol.TryDecodeServerDisconnect(disconnect.Data!, out var reason, out _));
        Assert.Equal("invalid_packet", reason.Code);
    }

    // A client that never acknowledges grows LiteNetLib's outgoing queues; beyond the limit,
    // which counts every reliable channel together, the peer goes at once and without a reason,
    // as no reliable message would arrive anyway.
    [Fact]
    public void APeerBeyondTheReliableBacklogGoesAtOnceWithoutData()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var player = fixture.ConnectPlayer(1);
        var half = (fixture.Config.Admission.MaxReliableQueuedPackets / 2) + 1;
        player.Peer.QueuedReliablePackets[RealtimeProtocol.WorldChannel] = half;
        supervisor.EnforcePeerState();
        Assert.Empty(fixture.Directory.Disconnected);

        player.Peer.QueuedReliablePackets[RealtimeProtocol.OwnerChannel] = half;
        supervisor.EnforcePeerState();

        var disconnect = Assert.Single(fixture.Directory.Disconnected);
        Assert.Null(disconnect.Data);
        Assert.Empty(player.Peer.Sent);
    }

    // The disconnect for the backlog is never silent: one warning line names the peer, the queued
    // count, and the limit, and the peers.disconnected counter counts it under its reason, so an
    // operator sees a player who was cut off, and a crowd that did it, in the metrics.
    [Fact]
    public void ADisconnectForTheBacklogIsLoggedWithTheQueuedCountAndCountedWithItsReason()
    {
        using var fixture = new RealtimeLoopFixture();

        // Only the instruments that this thread creates are listened to, as other tests create
        // metrics under the same meter name at the same time.
        var testThread = Environment.CurrentManagedThreadId;
        var creating = false;
        var measured = new Dictionary<string, long>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (creating
                    && Environment.CurrentManagedThreadId == testThread
                    && instrument.Name == "simulation_worker.realtime.peers.disconnected")
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == RealtimeNetworkMetrics.DisconnectReasonTagName)
                {
                    measured[(string)tag.Value!] = value;
                }
            }
        });
        listener.Start();
        creating = true;
        using var metrics = new RealtimeNetworkMetrics();
        creating = false;
        var supervisor = new RealtimePeerSupervisor(
            fixture.Config,
            fixture.Registry,
            fixture.Directory,
            fixture.Sender,
            fixture.SessionStore,
            fixture.Teardown,
            fixture.Bodies,
            fixture.SessionOperations,
            metrics,
            fixture.Logger);
        var player = fixture.ConnectPlayer(1);
        var limit = fixture.Config.Admission.MaxReliableQueuedPackets;
        player.Peer.QueuedReliablePackets[RealtimeProtocol.WorldChannel] = limit + 7;

        supervisor.EnforcePeerState();
        listener.RecordObservableInstruments();

        Assert.Single(fixture.Directory.Disconnected);
        Assert.Equal(new Dictionary<string, long> { ["reliable_queue_full"] = 1 }, measured);
        var warning = Assert.Single(fixture.Logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains($"UDP peer 1 with {limit + 7} reliable packets in its queues", warning.Message, StringComparison.Ordinal);
        Assert.Contains($"more than the {limit} that are allowed", warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALeaveIsDisconnectedOnceTheClientAcknowledgedTheAnswer()
    {
        await using var harness = RealtimeServerHarness.Create();
        var character = harness.AddCharacter("Quick Leaver");
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);

        client.SendLeave(client.JoinAccepted!.SimulationSessionId);
        await harness.PollUntilAsync(() => client.IsDisconnected, "the disconnect after the leave");

        var answer = Assert.Single(client.Packets, packet => packet.Type == RealtimeMessageType.LeaveAccepted);
        Assert.Equal(answer.Data, client.DisconnectData);
        Assert.Equal(LiteNetLib.DisconnectReason.RemoteConnectionClose, client.DisconnectReason);
        // An acknowledgement over loopback takes milliseconds; the maximum is two seconds.
        Assert.True(
            client.DisconnectedAtUtc!.Value - answer.ReceivedAtUtc < harness.Config.GracefulDisconnectMaximum / 2,
            "The disconnect must follow the acknowledgement, not the maximum.");
    }

    [Fact]
    public async Task ALeaveWhoseAnswerTheLineLostEndsWithTheAnswerInTheDisconnect()
    {
        var maximum = TimeSpan.FromMilliseconds(400);
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            GracefulDisconnectMaximum = maximum
        });
        var character = harness.AddCharacter("Lossy Leaver");
        await harness.StartAsync();
        using var relay = new LossyUdpRelay(harness.Port);
        var client = await harness.JoinAsync(character, viaPort: relay.Port);
        relay.LoseReliableToClient(character.Ticket);

        var leaveSentAt = DateTime.UtcNow;
        client.SendLeave(client.JoinAccepted!.SimulationSessionId);
        await harness.PollUntilAsync(() => client.IsDisconnected, "the disconnect after the lost answer");

        Assert.False(client.Has(RealtimeMessageType.LeaveAccepted));
        Assert.True(relay.LostToClient > 0);
        Assert.True(RealtimeProtocol.TryDecodeLeaveAccepted(client.DisconnectData!, out var bodySeconds, out var error), error);
        Assert.Equal(SimulationWorkerConfig.DefaultLingeringBodySeconds, bodySeconds);
        Assert.True(client.DisconnectedAtUtc!.Value - leaveSentAt >= maximum);
    }

    // The reliable stop notice stays, and every peer also gets it as the data of its disconnect,
    // so a peer whose notice the line lost still learns why its worker went away.
    [Fact]
    public async Task AStoppingWorkerTellsAPeerThatLostTheNoticeWithTheDisconnect()
    {
        await using var harness = RealtimeServerHarness.Create();
        var lossy = harness.AddCharacter("Lossy Listener");
        var steady = harness.AddCharacter("Steady Listener");
        await harness.StartAsync();
        using var relay = new LossyUdpRelay(harness.Port);
        var lossyClient = await harness.JoinAsync(lossy, viaPort: relay.Port);
        var steadyClient = await harness.JoinAsync(steady);
        relay.LoseReliableToClient(lossy.Ticket);

        await harness.StopWhilePollingAsync();
        await harness.PollUntilAsync(
            () => lossyClient.IsDisconnected && steadyClient.IsDisconnected,
            "both clients to be disconnected");

        Assert.False(lossyClient.Has(RealtimeMessageType.ServerDisconnect));
        Assert.True(RealtimeProtocol.TryDecodeServerDisconnect(lossyClient.DisconnectData!, out var lostNotice, out _));
        Assert.Equal("server_shutdown", lostNotice.Code);
        Assert.Equal("server_shutdown", steadyClient.ServerDisconnect!.Code);
        Assert.True(RealtimeProtocol.TryDecodeServerDisconnect(steadyClient.DisconnectData!, out var notice, out _));
        Assert.Equal(steadyClient.ServerDisconnect.Code, notice.Code);
    }

    // The relay loses reliable data on every reliable channel and lets the sequenced input pass.
    [Theory]
    [InlineData(RealtimeProtocol.SessionChannel, LiteNetLib.DeliveryMethod.ReliableOrdered, true)]
    [InlineData(RealtimeProtocol.WorldChannel, LiteNetLib.DeliveryMethod.ReliableOrdered, true)]
    [InlineData(RealtimeProtocol.OwnerChannel, LiteNetLib.DeliveryMethod.ReliableOrdered, true)]
    [InlineData(RealtimeProtocol.MovementInputChannel, LiteNetLib.DeliveryMethod.Sequenced, false)]
    public void TheRelayFindsReliableDataOnEveryChannel(byte channel, LiteNetLib.DeliveryMethod delivery, bool reliable)
    {
        var packet = new byte[8];
        packet[0] = 1;
        packet[3] = (byte)((channel * 4) + (byte)delivery);

        Assert.Equal(reliable, LossyUdpRelay.CarriesReliableData(packet));
    }

    // The loop looks at a quarter of the peers per iteration, so a round reaches each of them once.
    [Fact]
    public void EveryPeerHasItsTurnWithinOneRound()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        var players = Enumerable.Range(1, 6).Select(id => fixture.ConnectPlayer(id)).ToArray();
        foreach (var player in players)
        {
            player.Peer.QueuedReliablePackets[RealtimeProtocol.WorldChannel] = fixture.Config.Admission.MaxReliableQueuedPackets + 1;
        }

        supervisor.EnforceDuePeers();
        Assert.InRange(fixture.Directory.Disconnected.Count, 1, 2);
        for (var pass = 1; pass < RealtimePeerSupervisor.PassesPerRound; pass++)
        {
            supervisor.EnforceDuePeers();
        }

        Assert.Equal([1, 2, 3, 4, 5, 6], fixture.Directory.Disconnected.Select(disconnect => disconnect.PeerId).Order());
    }

    // The first look at a disconnect only starts it, so that the reason leaves before the end.
    [Fact]
    public void ADisconnectThatWaitsNeedsNoTurn()
    {
        using var fixture = new RealtimeLoopFixture();
        var supervisor = Supervisor(fixture, TimeSpan.FromHours(1));
        foreach (var player in Enumerable.Range(1, 6).Select(id => fixture.ConnectPlayer(id)).ToArray())
        {
            fixture.Sender.RejectProtocol(player.Peer, player.Context, "invalid_packet", "Realtime packet header is invalid.");
            player.Peer.AcknowledgeReasons();
        }

        supervisor.EnforceDuePeers();
        Assert.Empty(fixture.Directory.Disconnected);
        supervisor.EnforceDuePeers();
        Assert.Equal(6, fixture.Directory.Disconnected.Count);
    }

    private static RealtimePeerSupervisor Supervisor(RealtimeLoopFixture fixture, TimeSpan maximum)
    {
        return new RealtimePeerSupervisor(
            fixture.Config with { GracefulDisconnectMaximum = maximum },
            fixture.Registry,
            fixture.Directory,
            fixture.Sender,
            fixture.SessionStore,
            fixture.Teardown,
            fixture.Bodies,
            fixture.SessionOperations,
            fixture.Metrics,
            NullLogger.Instance);
    }
}
