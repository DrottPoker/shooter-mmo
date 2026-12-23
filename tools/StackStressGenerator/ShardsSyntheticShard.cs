using System.Collections.Concurrent;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Registry;

namespace Mmorpg.Tools.StackStressGenerator;

// The content revisions that a worker reports with its registry heartbeat; GameService refuses
// a join when they differ from its own.
internal sealed record ShardsContentRevisions(string Collision, string Items, string Quests, string Abilities);

// One synthetic Shard: the calls of a full SimulationWorker to GameService, through the worker's
// own client and with its intervals and batches, without the simulation. A failed call is not
// sent again, because it already fails the run.
internal sealed class ShardsSyntheticShard : IDisposable
{
    // The most states of one checkpoint; the worker's own constant,
    // CharacterStateAuthorityOperations.MaximumStatesPerRequest, is internal.
    private const int CheckpointBatchSize = 500;

    // Any port will do: nothing connects to a synthetic Shard.
    private const int FirstAdvertisedPort = 27101;

    // The state a full character saves, which nothing in the run changes.
    private const int Health = 100;
    private const int Mana = 50;

    private readonly SimulationWorkerConfig config;
    private readonly ShardsContentRevisions revisions;
    private readonly ShardsCalls calls;
    private readonly SimulationWorkerIdentity identity = SimulationWorkerIdentity.Create();
    private readonly HttpClient httpClient;
    private readonly SemaphoreSlim heartbeatGate;
    private readonly SemaphoreSlim checkpointGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, ShardsSession> sessions = new();
    private readonly ConcurrentDictionary<Guid, byte> refusedLeases = new();
    private long checkpointSequence;

    public ShardsSyntheticShard(int number, SimulationWorkerConfig config, ShardsContentRevisions revisions, ShardsCalls calls)
    {
        Number = number;
        this.config = config;
        this.revisions = revisions;
        this.calls = calls;
        heartbeatGate = new SemaphoreSlim(config.SimulationSessionHeartbeatMaxConcurrency);
        httpClient = new HttpClient(new GameServiceAuthenticationHandler(config) { InnerHandler = new SocketsHttpHandler() })
        {
            BaseAddress = config.GameServiceBaseUrl,
            Timeout = config.GameServiceTimeout
        };
        Client = new GameServiceClient(httpClient);
    }

    public int Number { get; }

    public GameServiceClient Client { get; }

    public string WorkerId => config.SimulationWorkerId;

    public string RuntimeId => identity.RuntimeId;

    public string ShardId => config.ShardId;

    public IReadOnlyCollection<ShardsSession> Sessions => (IReadOnlyCollection<ShardsSession>)sessions.Values;

    // The sessions whose lease GameService refused to renew.
    public IReadOnlyCollection<Guid> RefusedLeases => (IReadOnlyCollection<Guid>)refusedLeases.Keys;

    public Task<bool> RegisterAsync(CancellationToken cancellationToken)
    {
        return calls.RunAsync(ShardsCallKind.RegistryHeartbeat, SendRegistryHeartbeatAsync, cancellationToken);
    }

    // Starts the worker's three loops, each this share of its interval after start, as if the
    // process had started at another moment than the other Shards'.
    public void StartLoops(ShardsSchedule schedule, long start, double share, CancellationToken cancellationToken)
    {
        Loop(config.RegistryHeartbeatInterval, due =>
            calls.Start(ShardsCallKind.RegistryHeartbeat, due, SendRegistryHeartbeatAsync, cancellationToken));
        Loop(config.SimulationSessionHeartbeatInterval, due => StartSessionHeartbeats(due, cancellationToken));
        Loop(config.CharacterCheckpointInterval, due => StartCheckpoints(due, cancellationToken));

        void Loop(TimeSpan interval, Action<long> round)
        {
            schedule.Every(ShardsSchedule.Add(start, interval * share), () => interval, round);
        }
    }

    public async Task<string?> ConsumeJoinTicketAsync(
        FullStackJoinShardResponse ticket,
        ShardsPlayer player,
        CancellationToken cancellationToken)
    {
        // The proof that a client sends with its join, for the worker to pass on.
        var proofKey = RealtimeTransportKeys.DeriveProofKey(ticket.TransportKey);
        RealtimeJoinRequest request;
        try
        {
            request = RealtimeJoinProof.CreateRequest(proofKey, ticket.JoinTicketId, ShardId);
        }
        finally
        {
            Array.Clear(proofKey);
        }

        var result = await Client.ConsumeJoinTicketAsync(request, WorkerId, RuntimeId, ShardId, cancellationToken);
        if (result.Value is not { } joined)
        {
            return result.Error!.Code;
        }

        var session = new ShardsSession(
            joined.SimulationSessionId,
            joined.SimulationSessionToken,
            joined.AccountId,
            joined.CharacterId,
            joined.BlockRevision);
        player.Session = session;
        sessions[session.Id] = session;
        return null;
    }

    // The worker reads the quest log of every joining player, whatever its World does with it.
    public async Task<string?> ReadQuestLogAsync(ShardsSession session, CancellationToken cancellationToken)
    {
        var result = await Client.ReadSimulationQuestLogAsync(
            session.Id,
            new SimulationQuestLogRequest(
                session.AccountId,
                session.CharacterId,
                WorkerId,
                RuntimeId,
                ShardId,
                session.Token,
                revisions.Quests),
            cancellationToken);
        return result.Error?.Code;
    }

    public async Task<bool> ReleaseAsync(ShardsSession session, CancellationToken cancellationToken)
    {
        var state = State(session);
        var final = new SimulationCharacterStateRequest(
            Interlocked.Increment(ref checkpointSequence),
            state.PositionX,
            state.PositionY,
            state.PositionZ,
            state.YawDegrees,
            state.Health,
            state.Mana);
        return await calls.RunAsync(
            ShardsCallKind.SessionRelease,
            async token => (await Client.ReleaseSimulationSessionAsync(session.Id, RuntimeId, session.Token, final, token)).Error?.Code,
            cancellationToken);
    }

    public Task<bool> GoOfflineAsync(CancellationToken cancellationToken)
    {
        return calls.RunAsync(
            ShardsCallKind.WorkerOffline,
            async token => (await Client.MarkSimulationWorkerOfflineAsync(WorkerId, RuntimeId, token)).Error?.Code,
            cancellationToken);
    }

    public void Dispose()
    {
        httpClient.Dispose();
        heartbeatGate.Dispose();
        checkpointGate.Dispose();
    }

    private async Task<string?> SendRegistryHeartbeatAsync(CancellationToken cancellationToken)
    {
        var result = await Client.HeartbeatSimulationWorkerAsync(
            WorkerId,
            new SimulationWorkerHeartbeatRequest(
                config.FleetId,
                config.NodeId,
                config.ShardId,
                config.WorldId,
                identity.RuntimeId,
                identity.StartedAt,
                "127.0.0.1",
                FirstAdvertisedPort + Number - 1,
                config.MaxConnections,
                sessions.Count,
                RealtimeProtocol.Version,
                GameSimulationCompatibility.Revision,
                revisions.Collision,
                revisions.Items,
                revisions.Quests,
                revisions.Abilities,
                ServiceContract.Version,
                RealtimeCompatibility.Previous),
            cancellationToken);
        return result.Error?.Code;
    }

    // One round renews every session, in the worker's batches and with its limit on how many go
    // at once; a batch that waits for that limit was due with the round all the same.
    private void StartSessionHeartbeats(long due, CancellationToken cancellationToken)
    {
        foreach (var batch in sessions.Values.Chunk(config.SimulationSessionHeartbeatBatchSize))
        {
            calls.Start(
                ShardsCallKind.SessionHeartbeat,
                due,
                async token =>
                {
                    await heartbeatGate.WaitAsync(token);
                    try
                    {
                        return await SendSessionHeartbeatAsync(batch, token);
                    }
                    finally
                    {
                        heartbeatGate.Release();
                    }
                },
                cancellationToken);
        }
    }

    private async Task<string?> SendSessionHeartbeatAsync(ShardsSession[] batch, CancellationToken cancellationToken)
    {
        var result = await Client.HeartbeatSimulationSessionsAsync(
            WorkerId,
            new SimulationSessionHeartbeatRequest(
                RuntimeId,
                batch
                    .Select(session => new SimulationSessionHeartbeatEntry(session.Id, session.Token) { BlockRevision = session.BlockRevision })
                    .ToArray()),
            cancellationToken);
        if (result.Value is not { } answer)
        {
            return result.Error!.Code;
        }

        foreach (var session in answer.Sessions.Where(session => session.Lease is null or { AccountSessionEnded: not null }))
        {
            refusedLeases[session.SimulationSessionId] = 0;
        }

        return null;
    }

    // Every character counts as moved, as on a full Shard. The requests go in order, as the
    // worker sends them.
    private void StartCheckpoints(long due, CancellationToken cancellationToken)
    {
        var sequence = Interlocked.Increment(ref checkpointSequence);
        foreach (var batch in sessions.Values.Chunk(CheckpointBatchSize))
        {
            calls.Start(
                ShardsCallKind.Checkpoint,
                due,
                async token =>
                {
                    await checkpointGate.WaitAsync(token);
                    try
                    {
                        return await SendCheckpointAsync(batch, sequence, token);
                    }
                    finally
                    {
                        checkpointGate.Release();
                    }
                },
                cancellationToken);
        }
    }

    private async Task<string?> SendCheckpointAsync(ShardsSession[] batch, long sequence, CancellationToken cancellationToken)
    {
        var result = await Client.CheckpointCharacterStatesAsync(
            WorkerId,
            new SimulationCharacterCheckpointRequest(
                RuntimeId,
                batch.Select(session => State(session) with { Sequence = sequence }).ToArray()),
            cancellationToken);
        return result.Value is not { } answer
            ? result.Error!.Code
            : answer.Skipped > 0 ? "checkpoint_skipped" : null;
    }

    // Somewhere within ten meters of the World spawn, another place in every checkpoint.
    private SimulationCharacterCheckpointEntry State(ShardsSession session)
    {
        return new SimulationCharacterCheckpointEntry(
            session.Id,
            1,
            config.MovementSpawn.X + ((Random.Shared.NextSingle() - 0.5f) * 20f),
            config.MovementSpawn.Y,
            config.MovementSpawn.Z + ((Random.Shared.NextSingle() - 0.5f) * 20f),
            config.MovementSpawn.YawDegrees,
            Health,
            Mana);
    }
}
