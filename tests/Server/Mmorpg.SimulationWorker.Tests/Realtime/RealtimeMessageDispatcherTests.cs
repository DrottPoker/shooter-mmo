using LiteNetLib;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Compares the dispatcher with an oracle transcribed from the original
// HandleNetworkReceive, HandleUnauthenticatedMessage and HandleAuthenticatedMessage for
// every peer state, message type, channel and delivery method.
public sealed class RealtimeMessageDispatcherTests
{
    private static readonly string[] States =
    [
        "unauthenticated",
        "join_started",
        "authenticated",
        "disconnect_pending"
    ];

    private static readonly DeliveryMethod[] DeliveryMethods =
    [
        DeliveryMethod.Unreliable,
        DeliveryMethod.ReliableUnordered,
        DeliveryMethod.Sequenced,
        DeliveryMethod.ReliableOrdered,
        DeliveryMethod.ReliableSequenced
    ];

    private static readonly Dictionary<string, string> RejectionMessages = new(StringComparer.Ordinal)
    {
        ["invalid_packet"] = "Realtime packet header is invalid.",
        ["join_required"] = "A single join request must complete before other messages are accepted.",
        ["unexpected_message"] = "The message is not valid for the current connection state.",
        ["invalid_movement_delivery"] = "Movement inputs require the sequenced movement channel.",
        ["invalid_item_operation_delivery"] = "Item operation intents require the reliable ordered control channel.",
        ["invalid_corpse_operation_delivery"] = "Corpse interaction intents require the reliable ordered control channel.",
        ["invalid_world_interaction_delivery"] = "World interaction intents require the reliable ordered control channel.",
        ["invalid_combat_delivery"] = "Combat intents require the reliable ordered control channel.",
        ["invalid_appearance_delivery"] = "Appearance intents require the reliable ordered control channel.",
        ["invalid_admin_delivery"] = "Admin intents require the reliable ordered control channel.",
        ["invalid_chat_delivery"] = "Chat requires the reliable ordered social channel.",
        ["invalid_party_delivery"] = "Party intents require the reliable ordered social channel.",
        ["invalid_quest_delivery"] = "Quest intents require the reliable ordered control channel."
    };

    [Fact]
    public void DispatchMatchesTheOriginalRoutingForEveryStateTypeAndDelivery()
    {
        var mismatches = new List<string>();
        foreach (var state in States)
        {
            for (var type = 0; type <= 30; type++)
            {
                for (byte channel = 0; channel < RealtimeProtocol.ChannelCount; channel++)
                {
                    foreach (var delivery in DeliveryMethods)
                    {
                        var expected = Oracle(state, (byte)type, channel, delivery);
                        var actual = Dispatch(state, (byte)type, channel, delivery);
                        if (!string.Equals(expected, actual, StringComparison.Ordinal))
                        {
                            mismatches.Add(
                                $"{state} type {type} channel {channel} {delivery}: expected {expected}, got {actual}");
                        }
                    }
                }
            }
        }

        Assert.Empty(mismatches);
    }

    // Each feature keeps the rejection of its route next to its handler; the codes and their
    // texts are client protocol.
    [Theory]
    [InlineData("unauthenticated", RealtimeMessageType.JoinRequest, "join_required")]
    [InlineData("authenticated", RealtimeMessageType.MovementInputBatch, "invalid_movement_delivery")]
    [InlineData("authenticated", RealtimeMessageType.ItemOperationIntent, "invalid_item_operation_delivery")]
    [InlineData("authenticated", RealtimeMessageType.CorpseInteractionIntent, "invalid_corpse_operation_delivery")]
    [InlineData("authenticated", RealtimeMessageType.WorldInteractionIntent, "invalid_world_interaction_delivery")]
    [InlineData("authenticated", RealtimeMessageType.CombatIntent, "invalid_combat_delivery")]
    [InlineData("authenticated", RealtimeMessageType.AppearanceIntent, "invalid_appearance_delivery")]
    [InlineData("authenticated", RealtimeMessageType.AdminIntent, "invalid_admin_delivery")]
    [InlineData("authenticated", RealtimeMessageType.PartyIntent, "invalid_party_delivery")]
    [InlineData("authenticated", RealtimeMessageType.ChatSend, "invalid_chat_delivery")]
    [InlineData("authenticated", RealtimeMessageType.ChatSilence, "invalid_chat_delivery")]
    [InlineData("authenticated", RealtimeMessageType.QuestIntent, "invalid_quest_delivery")]
    [InlineData("authenticated", RealtimeMessageType.LeaveRequest, "unexpected_message")]
    public void EveryRouteRejectsAWrongDeliveryWithItsOwnCodeAndText(
        string state,
        RealtimeMessageType type,
        string code)
    {
        Assert.Equal($"reject:{code}", Dispatch(state, (byte)type, 1, DeliveryMethod.Unreliable));
    }

    [Fact]
    public void TruncatedHeaderIsAnInvalidPacket()
    {
        using var fixture = new DispatcherFixture();
        var (context, peer) = fixture.AddPeer("authenticated");

        fixture.Dispatcher.Dispatch(peer, [0x53, 0x4D], 0, DeliveryMethod.ReliableOrdered);

        Assert.Equal("reject:invalid_packet", fixture.Outcome(peer));
        Assert.NotNull(context.PendingDisconnect);
    }

    [Fact]
    public void UnknownPeerIsDroppedWithoutCountingTheReceivedPacket()
    {
        using var fixture = new DispatcherFixture();
        var peer = new RecordingPeerConnection(7);

        fixture.Dispatcher.Dispatch(
            peer,
            Header(RealtimeMessageType.JoinRequest),
            0,
            DeliveryMethod.ReliableOrdered);

        Assert.Equal("drop", fixture.Outcome(peer));
        Assert.Equal(0, fixture.Metrics.Capture().ReceivedPackets);
    }

    [Fact]
    public void PendingDisconnectCountsButDropsThePacket()
    {
        using var fixture = new DispatcherFixture();
        var (_, peer) = fixture.AddPeer("disconnect_pending");

        fixture.Dispatcher.Dispatch(
            peer,
            Header(RealtimeMessageType.LeaveRequest),
            0,
            DeliveryMethod.ReliableOrdered);

        Assert.Equal("drop", fixture.Outcome(peer));
        Assert.Equal(1, fixture.Metrics.Capture().ReceivedPackets);
    }

    [Fact]
    public void InboundQuotaIsCheckedBeforeTheHeader()
    {
        using var fixture = new DispatcherFixture(UdpQuotaConfig.Default with
        {
            InboundPacketsPerSecond = 1,
            InboundPacketBurst = 1
        });
        var (_, peer) = fixture.AddPeer("authenticated");
        fixture.Dispatcher.Dispatch(
            peer,
            Header(RealtimeMessageType.MovementInputBatch),
            1,
            DeliveryMethod.Sequenced);
        Assert.Equal("handle:movement", fixture.Outcome(peer));

        fixture.Dispatcher.Dispatch(peer, [0x00], 0, DeliveryMethod.ReliableOrdered);

        Assert.Equal("reject:udp_rate_limited", fixture.Outcome(peer));
        var metrics = fixture.Metrics.Capture();
        Assert.Equal(1, metrics.QuotaRejectedPackets);
        Assert.Equal(2, metrics.ReceivedPackets);
    }

    [Fact]
    public void HandlerFailureDisconnectsOnlyItsPeerWithAnInternalError()
    {
        var logger = new CapturingLogger<RealtimeMessageDispatcher>();
        using var fixture = new DispatcherFixture(logger: logger, failingHandler: "leave");
        var (_, peer) = fixture.AddPeer("authenticated");

        fixture.Dispatcher.Dispatch(
            peer,
            Header(RealtimeMessageType.LeaveRequest),
            RealtimeProtocol.OwnerChannel,
            DeliveryMethod.ReliableOrdered);

        Assert.Equal("reject:internal_error", fixture.Outcome(peer));
        var entry = Assert.Single(logger.Entries, value => value.Level == LogLevel.Error);
        Assert.Equal(
            "[SIMULATION] Could not process a realtime packet from UDP peer {PeerId}.",
            entry.Template);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    // The composition builds the dispatcher, so a second route for one message type fails it.
    [Fact]
    public void DuplicateRoutesAreRejected()
    {
        using var fixture = new DispatcherFixture();
        var routes = new RealtimeMessageRoutes();
        CombatSystem.AddRoute(routes, Ignore);
        CombatSystem.AddRoute(routes, Ignore);

        var error = Assert.Throws<InvalidOperationException>(() => new RealtimeMessageDispatcher(
            fixture.Registry,
            fixture.Sender,
            fixture.Metrics,
            NullLogger.Instance,
            routes));
        Assert.Equal("Realtime message type CombatIntent has more than one route.", error.Message);
    }

    private static void Ignore(in RealtimeInboundMessage message)
    {
    }

    private static string Dispatch(
        string state,
        byte type,
        byte channel,
        DeliveryMethod delivery)
    {
        using var fixture = new DispatcherFixture();
        var (_, peer) = fixture.AddPeer(state);
        var packet = RealtimeProtocol.EncodeLeaveAccepted(0);
        packet[6] = type;
        fixture.Dispatcher.Dispatch(peer, packet, channel, delivery);
        return fixture.Outcome(peer);
    }

    // Transcribed from the realtime service before the dispatcher existed.
    private static string Oracle(
        string state,
        byte type,
        byte channel,
        DeliveryMethod delivery)
    {
        if (state == "disconnect_pending")
        {
            return "drop";
        }

        if (!Enum.IsDefined(typeof(RealtimeMessageType), type))
        {
            return "reject:invalid_packet";
        }

        var messageType = (RealtimeMessageType)type;
        if (state is "unauthenticated" or "join_started")
        {
            if (messageType != RealtimeMessageType.JoinRequest
                || channel != RealtimeProtocol.SessionChannel
                || delivery != DeliveryMethod.ReliableOrdered
                || state == "join_started")
            {
                return "reject:join_required";
            }

            return "handle:join";
        }

        if (messageType == RealtimeMessageType.MovementInputBatch)
        {
            return channel != RealtimeProtocol.MovementInputChannel
                || delivery != DeliveryMethod.Sequenced
                ? "reject:invalid_movement_delivery"
                : "handle:movement";
        }

        if (messageType == RealtimeMessageType.ItemOperationIntent)
        {
            return channel != RealtimeProtocol.OwnerChannel
                || delivery != DeliveryMethod.ReliableOrdered
                ? "reject:invalid_item_operation_delivery"
                : "handle:item";
        }

        if (messageType == RealtimeMessageType.CorpseInteractionIntent)
        {
            return channel != RealtimeProtocol.OwnerChannel
                || delivery != DeliveryMethod.ReliableOrdered
                ? "reject:invalid_corpse_operation_delivery"
                : "handle:corpse";
        }

        if (messageType == RealtimeMessageType.WorldInteractionIntent)
        {
            return channel != RealtimeProtocol.OwnerChannel
                || delivery != DeliveryMethod.ReliableOrdered
                ? "reject:invalid_world_interaction_delivery"
                : "handle:world";
        }

        if (messageType == RealtimeMessageType.CombatIntent)
        {
            return channel != RealtimeProtocol.OwnerChannel
                || delivery != DeliveryMethod.ReliableOrdered
                ? "reject:invalid_combat_delivery"
                : "handle:combat";
        }

        if (messageType != RealtimeMessageType.LeaveRequest
            || channel != RealtimeProtocol.OwnerChannel
            || delivery != DeliveryMethod.ReliableOrdered)
        {
            return "reject:unexpected_message";
        }

        return "handle:leave";
    }

    private static byte[] Header(RealtimeMessageType type)
    {
        var packet = RealtimeProtocol.EncodeLeaveAccepted(0);
        packet[6] = (byte)type;
        return packet;
    }

    private static ActiveSimulationSession CreateSession()
    {
        return new ActiveSimulationSession(
            Guid.NewGuid(),
            "dispatcher-session-token",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Dispatcher Hero",
            "local-shard-1",
            "development-world-1",
            "local-simulation-worker-1",
            "test-runtime",
            DateTime.UtcNow,
            DateTime.UtcNow.AddMinutes(5),
            new PlayerCarryState(0, 0, 200),
            false);
    }

    private sealed class DispatcherFixture : IDisposable
    {
        private readonly RecordingPeerDirectory directory = new();
        private readonly UdpQuotaConfig quotas;
        private string? handled;

        public DispatcherFixture(
            UdpQuotaConfig? quotas = null,
            ILogger? logger = null,
            string? failingHandler = null)
        {
            this.quotas = quotas ?? UdpQuotaConfig.Default;
            Registry = new RealtimePeerRegistry(
                directory,
                new ConnectionEntityBindingRegistry(),
                new SimulationEntityRegistry(),
                Metrics);
            Sender = new RealtimePeerSender(Metrics, NullLogger.Instance);
            RealtimeMessageHandler Record(string name) => (in RealtimeInboundMessage message) =>
            {
                if (name == failingHandler)
                {
                    throw new InvalidOperationException("Handler failure.");
                }

                Assert.Same(directory.Peers[message.Context.PeerId], message.Peer);
                handled = name;
            };
            // The routes each feature adds, with recording handlers.
            var routes = new RealtimeMessageRoutes();
            RealtimeSessionHandler.AddRoutes(routes, Record("join"), Record("leave"));
            MovementInputHandler.AddRoute(routes, Record("movement"));
            ItemOperationHandler.AddRoute(routes, Record("item"));
            CorpseInteractionHandler.AddRoute(routes, Record("corpse"));
            WorldInteractionHandler.AddRoute(routes, Record("world"));
            CombatSystem.AddRoute(routes, Record("combat"));
            AppearanceIntentHandler.AddRoute(routes, Record("appearance"));
            AdminIntentHandler.AddRoute(routes, Record("admin"));
            PartyFeature.AddRoute(routes, Record("party"));
            ChatFeature.AddRoutes(routes, Record("chat"), Record("silence"));
            QuestIntentHandler.AddRoute(routes, Record("quest"));
            Dispatcher = new RealtimeMessageDispatcher(
                Registry,
                Sender,
                Metrics,
                logger ?? NullLogger.Instance,
                routes);
        }

        public RealtimeNetworkMetrics Metrics { get; } = new();

        public void Dispose() => Metrics.Dispose();

        public RealtimePeerRegistry Registry { get; }

        public RealtimePeerSender Sender { get; }

        public RealtimeMessageDispatcher Dispatcher { get; }

        public (RealtimePeerContext Context, RecordingPeerConnection Peer) AddPeer(string state)
        {
            // A joined peer is sealed, as the join installed its keys.
            var peer = new RecordingPeerConnection(3, isSealed: state is "authenticated" or "disconnect_pending");
            directory.Peers[peer.Id] = peer;
            var context = new RealtimePeerContext(peer.Id, DateTime.UtcNow, quotas);
            context.JoinStarted = state == "join_started";
            if (state is "authenticated" or "disconnect_pending")
            {
                context.Session = CreateSession();
            }

            if (state == "disconnect_pending")
            {
                context.BeginDisconnect(null, DateTime.UtcNow);
            }

            Registry.Register(context);
            return (context, peer);
        }

        public string Outcome(RecordingPeerConnection peer)
        {
            if (handled is not null)
            {
                var result = $"handle:{handled}";
                handled = null;
                Assert.Empty(peer.Sent);
                return result;
            }

            byte[] reason;
            if (peer.Sent.Count == 0)
            {
                // A peer without keys gets the reason only in the data of its disconnect.
                if (peer.IsSealed
                    || !Registry.TryGetContext(peer.Id, out var context)
                    || context.PendingDisconnect?.Data is not { } data)
                {
                    return "drop";
                }

                reason = data;
            }
            else
            {
                var sent = Assert.Single(peer.Sent);
                peer.Sent.Clear();
                Assert.Equal(DeliveryMethod.ReliableOrdered, sent.Delivery);
                reason = sent.Data;
            }

            Assert.True(RealtimeProtocol.TryDecodeServerDisconnect(
                reason,
                out var rejection,
                out var error), error);
            if (RejectionMessages.TryGetValue(rejection.Code, out var message))
            {
                Assert.Equal(message, rejection.Message);
            }

            return $"reject:{rejection.Code}";
        }
    }
}
