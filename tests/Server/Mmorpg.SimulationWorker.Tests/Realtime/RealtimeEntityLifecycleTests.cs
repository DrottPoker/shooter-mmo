using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using LiteNetLib;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed class RealtimeEntityLifecycleTests
{
    [Fact]
    public async Task ExistingPeerReceivesReliableSpawnAndDespawnForAnotherPlayer()
    {
        var port = FindAvailableUdpPort();
        var firstTicket = new TicketSession("ticket-one", "First Hero");
        var secondTicket = new TicketSession("ticket-two", "Second Hero");
        using var httpClient = new HttpClient(new MultipleSimulationSessionAuthHandler(
            firstTicket,
            secondTicket))
        {
            BaseAddress = new Uri("http://game-service.test")
        };
        var sessionStore = new ActiveSimulationSessionStore();
        var itemStateStore = new CharacterItemStateStore();
        var config = CreateConfig(port);
        var authClient = new GameServiceClient(httpClient);
        var identity = new SimulationWorkerIdentity("test-runtime", DateTime.UtcNow.AddMinutes(-1));
        var staticCollisionWorld = CollisionTestWorldFactory.Create();
        var server = new RealtimeSimulationService(
            new RealtimeHostDependencies(
                config,
                new SimulationJoinService(
                    authClient,
                    sessionStore,
                    itemStateStore,
                    config,
                    identity),
                new SimulationSessionReleaseService(
                    authClient,
                    sessionStore,
                    CharacterStateTestData.SessionStores(itemStateStore)),
                sessionStore,
                itemStateStore,
                new SimulationEntityRegistry(),
                new ConnectionEntityBindingRegistry(),
                new RealtimeTransportReadiness(),
                new DurableCorpseStore(TimeProvider.System),
                new CorpseViewerRegistry(),
                staticCollisionWorld,
                new CompositeCollisionWorld(
                    staticCollisionWorld,
                    new DynamicCollisionWorld(staticCollisionWorld.ChunkSize))),
            new ItemDependencies(new SimulationItemInteractionService(authClient)),
            new CorpseDependencies(new SimulationCorpseInteractionService(authClient)),
            new WorldActorDependencies(),
            CombatDependencies.CreateDefault(GearStatTestData.EmptyCatalog()),
            AppearanceDependencies.CreateDefault(),
            QuestDependencies.CreateDefault(),
            PersistenceDependencies.CreateDefault(),
            NullLogger<RealtimeSimulationService>.Instance);
        using var firstClient = new RealtimeTestClient(firstTicket.Ticket);
        using var secondClient = new RealtimeTestClient(secondTicket.Ticket);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await server.StartAsync(timeout.Token);

        try
        {
            firstClient.Start(port);
            await PollUntilAsync(
                () => firstClient.Joined.IsCompletedSuccessfully
                    && firstClient.Spawns.Any(spawn =>
                        spawn.PersistentId == firstTicket.CharacterId.ToString("D")),
                timeout.Token,
                firstClient);
            var firstJoin = await firstClient.Joined.WaitAsync(timeout.Token);

            secondClient.Start(port);
            await PollUntilAsync(
                () => secondClient.Joined.IsCompletedSuccessfully,
                timeout.Token,
                firstClient,
                secondClient);
            var secondJoin = await secondClient.Joined.WaitAsync(timeout.Token);

            await PollUntilAsync(
                () => firstClient.Spawns.Any(spawn =>
                        spawn.EntityId == secondJoin.ControlledEntityId)
                    && secondClient.Spawns.Any(spawn =>
                        spawn.EntityId == firstJoin.ControlledEntityId),
                timeout.Token,
                firstClient,
                secondClient);

            secondClient.SendLeave(secondJoin.SimulationSessionId);
            await PollUntilAsync(
                () => secondClient.LeaveAccepted.IsCompletedSuccessfully
                    && firstClient.Despawns.Any(despawn =>
                        despawn.EntityId == secondJoin.ControlledEntityId),
                timeout.Token,
                firstClient,
                secondClient);

            var despawn = Assert.Single(
                firstClient.Despawns,
                value => value.EntityId == secondJoin.ControlledEntityId);
            Assert.Equal("left_shard", despawn.Reason);
            Assert.NotEqual(firstJoin.ControlledEntityId, secondJoin.ControlledEntityId);
        }
        finally
        {
            firstClient.Stop();
            secondClient.Stop();
            await server.StopAsync(CancellationToken.None);
            server.Dispose();
        }

        // The loop only logs a failed step, so a failure fails the test here.
        Assert.Equal(0, server.Server.LoopGuard.TotalFailures);
    }

    [Fact]
    public async Task PlayersAndDevelopmentBotsSpawnWithTheirOwnPresentationArchetypes()
    {
        await using var harness = RealtimeServerHarness.Create();
        var player = harness.AddCharacter("Player Hero");
        harness.GameService.AddCharacter(player);
        var bot = harness.AddCharacter("Active Bot 1", isSyntheticBot: true);
        harness.GameService.AddCharacter(bot);
        await harness.StartAsync();
        var playerClient = await harness.JoinAsync(player);
        var botClient = await harness.JoinAsync(bot);
        var playerEntityId = playerClient.JoinAccepted!.ControlledEntityId;
        var botEntityId = botClient.JoinAccepted!.ControlledEntityId;

        await harness.PollUntilAsync(
            () => playerClient.Spawns.Any(spawn => spawn.EntityId == botEntityId)
                && botClient.Spawns.Any(spawn => spawn.EntityId == playerEntityId),
            "the player and the bot to see each other");

        Assert.Equal(
            RealtimePlayerArchetypeIds.DevelopmentBot,
            playerClient.Spawns.First(spawn => spawn.EntityId == botEntityId).ArchetypeId);
        Assert.Equal(
            RealtimePlayerArchetypeIds.Player,
            botClient.Spawns.First(spawn => spawn.EntityId == playerEntityId).ArchetypeId);
        Assert.Equal(
            RealtimePlayerArchetypeIds.Player,
            playerClient.Spawns.First(spawn => spawn.EntityId == playerEntityId).ArchetypeId);
    }

    private static async Task PollUntilAsync(
        Func<bool> completed,
        CancellationToken cancellationToken,
        params RealtimeTestClient[] clients)
    {
        while (!completed())
        {
            foreach (var client in clients)
            {
                client.PollEvents();
                client.ThrowIfFailed();
            }

            await Task.Delay(10, cancellationToken);
        }

        foreach (var client in clients)
        {
            client.PollEvents();
            client.ThrowIfFailed();
        }
    }

    private static SimulationWorkerConfig CreateConfig(int port)
    {
        return new SimulationWorkerConfig(
            "local-simulation-worker-1",
            "local-fleet",
            "local-node-1",
            "local-shard-1",
            "development-world-1",
            "CollisionData",
            port,
            "127.0.0.1",
            port,
            4,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromMilliseconds(5),
            15,
            new MovementSimulationSettings(
                30,
                5f,
                720f,
                -24f,
                -2f,
                0f,
                -14f,
                14f,
                -14f,
                14f),
            new MovementSpawnConfig(0f, 0f, -1f, 0f),
            new Uri("http://game-service.test"),
            TimeSpan.FromSeconds(2),
            "test-simulation-worker-secret-at-least-32-characters",
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(10),
            "127.0.0.1:6379",
            TimeSpan.FromSeconds(1))
        {
            // The body of a player that left stays a second, so its despawn follows soon.
            LingeringBodySeconds = 1
        };
    }

    private static int FindAvailableUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    }

    private sealed class RealtimeTestClient : IDisposable
    {
        private readonly EventBasedNetListener listener = new();
        private readonly RealtimeClientTransportSecurity security = new();
        private readonly NetManager client;
        private readonly string ticket;
        private NetPeer? peer;
        private Exception? failure;

        public RealtimeTestClient(string ticket)
        {
            this.ticket = ticket;
            using (var keys = RealtimeTestTickets.KeysOf(ticket))
            {
                security.Install(keys);
            }

            client = new NetManager(listener, new RealtimeTestSealingLayer(security))
            {
                ChannelsCount = RealtimeProtocol.ChannelCount,
                MtuOverride = RealtimeDatagram.LiteNetLibMtu
            };
            listener.PeerConnectedEvent += OnPeerConnected;
            listener.NetworkReceiveEvent += OnNetworkReceive;
        }

        public Task<RealtimeJoinAccepted> Joined => joined.Task;

        public Task LeaveAccepted => leaveAccepted.Task;

        public List<RealtimeEntitySpawn> Spawns { get; } = [];

        public List<RealtimeEntityDespawn> Despawns { get; } = [];

        private readonly TaskCompletionSource<RealtimeJoinAccepted> joined = new(
            TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource leaveAccepted = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public void Start(int port)
        {
            Assert.True(client.Start());
            client.Connect("127.0.0.1", port, RealtimeProtocol.ConnectionKey);
        }

        public void SendLeave(string simulationSessionId)
        {
            Assert.NotNull(peer);
            peer.Send(
                RealtimeProtocol.EncodeLeaveRequest(simulationSessionId),
                RealtimeProtocol.OwnerChannel,
                DeliveryMethod.ReliableOrdered);
        }

        public void PollEvents()
        {
            client.PollEvents();
        }

        public void ThrowIfFailed()
        {
            if (failure is not null)
            {
                throw new InvalidOperationException("Realtime test client failed.", failure);
            }
        }

        public void Stop()
        {
            client.Stop();
        }

        public void Dispose()
        {
            client.Stop();
        }

        private void OnPeerConnected(NetPeer connectedPeer)
        {
            peer = connectedPeer;
            connectedPeer.Send(
                RealtimeTestTickets.EncodeJoin(ticket),
                DeliveryMethod.ReliableOrdered);
        }

        private void OnNetworkReceive(
            NetPeer connectedPeer,
            NetPacketReader reader,
            byte channel,
            DeliveryMethod deliveryMethod)
        {
            try
            {
                var packet = reader.GetRemainingBytes();
                Assert.True(RealtimeProtocol.TryReadMessageType(packet, out var messageType));
                if (messageType is RealtimeMessageType.SimulationSnapshot
                    or RealtimeMessageType.OwnerSimulationSnapshot)
                {
                    return;
                }

                Assert.True(RealtimeProtocol.TryGetDescriptor(messageType, out var descriptor));
                Assert.Equal(descriptor.Channel, channel);
                Assert.Equal(DeliveryMethod.ReliableOrdered, deliveryMethod);
                switch (messageType)
                {
                    case RealtimeMessageType.JoinAccepted:
                        Assert.True(RealtimeProtocol.TryDecodeJoinAccepted(
                            packet,
                            out var accepted,
                            out var joinError), joinError);
                        joined.TrySetResult(accepted);
                        break;
                    case RealtimeMessageType.EntitySpawn:
                        Assert.True(RealtimeProtocol.TryDecodeEntitySpawn(
                            packet,
                            out var spawn,
                            out var spawnError), spawnError);
                        Spawns.Add(spawn);
                        break;
                    case RealtimeMessageType.EntityDespawn:
                        Assert.True(RealtimeProtocol.TryDecodeEntityDespawn(
                            packet,
                            out var despawn,
                            out var despawnError), despawnError);
                        Despawns.Add(despawn);
                        break;
                    case RealtimeMessageType.LeaveAccepted:
                        Assert.True(RealtimeProtocol.TryDecodeLeaveAccepted(
                            packet,
                            out _,
                            out var leaveError), leaveError);
                        leaveAccepted.TrySetResult();
                        break;
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                reader.Recycle();
            }
        }
    }

    private sealed record TicketSession(
        string Ticket,
        string CharacterName)
    {
        public Guid AccountId { get; } = Guid.NewGuid();

        public Guid CharacterId { get; } = Guid.NewGuid();

        public Guid SimulationSessionId { get; } = Guid.NewGuid();

        public string SimulationSessionToken { get; } = Guid.NewGuid().ToString("N");
    }

    private sealed class MultipleSimulationSessionAuthHandler(
        params TicketSession[] sessions) : HttpMessageHandler
    {
        private readonly IReadOnlyDictionary<Guid, TicketSession> sessionsByTicket =
            sessions.ToDictionary(session => RealtimeTestTickets.IdOf(session.Ticket));
        private readonly IReadOnlyDictionary<Guid, TicketSession> sessionsById =
            sessions.ToDictionary(session => session.SimulationSessionId);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/simulation-join-tickets/consume")
            {
                var consume = await request.Content!
                    .ReadFromJsonAsync<ConsumeSimulationJoinTicketRequest>(
                    cancellationToken);
                Assert.NotNull(consume);
                Assert.True(sessionsByTicket.TryGetValue(consume.TicketId, out var session));
                Assert.True(RealtimeTestTickets.Proves(consume, session.Ticket));
                return JsonResponse(new ConsumedSimulationJoinTicketResponse(
                    session.AccountId,
                    session.CharacterId,
                    session.CharacterName,
                    "local-shard-1",
                    "development-world-1",
                    "local-simulation-worker-1",
                    "test-runtime",
                    session.SimulationSessionId,
                    session.SimulationSessionToken,
                    DateTime.UtcNow.AddSeconds(30),
                    0,
                    0,
                    200,
                    false)
                {
                    SessionLeaseDurationMilliseconds = 150_000,
                    Appearance = CharacterStateTestData.Appearance,
                    TransportKey = RealtimeTestTickets.TransportKeyOf(session.Ticket)
                });
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/release", StringComparison.Ordinal))
            {
                var simulationSessionId = Guid.Parse(request.RequestUri.Segments[^2].TrimEnd('/'));
                Assert.True(sessionsById.TryGetValue(simulationSessionId, out var session));
                return JsonResponse(new SimulationSessionLeaseResponse(
                    simulationSessionId,
                    session.CharacterId,
                    "local-shard-1",
                    "local-simulation-worker-1",
                    "test-runtime",
                    DateTime.UtcNow,
                    0,
                    0,
                    200,
                    true)
                {
                    LeaseDurationMilliseconds = 30_000
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse<T>(T value)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(value)
            };
        }
    }
}
