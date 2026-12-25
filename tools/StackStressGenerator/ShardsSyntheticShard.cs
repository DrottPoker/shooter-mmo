using System.Collections.Concurrent;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.Server.Common.Networking;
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
    private readonly ServiceEndpointPool gameServices;
    private readonly SemaphoreSlim checkpointGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, ShardsSession> sessions = new();
    private readonly ConcurrentDictionary<Guid, byte> refusedLeases = new();
    private readonly ConcurrentDictionary<Guid, long> confirmations = new();
    private long checkpointSequence;

    public ShardsSyntheticShard(int number, SimulationWorkerConfig config, ShardsContentRevisions revisions, ShardsCalls calls, int group = 1)
    {
        Number = number;
        Group = group;
        this.config = config;
        this.revisions = revisions;
        this.calls = calls;
        // As the worker is wired: the pool chooses the process below everything that adds headers.
        gameServices = new ServiceEndpointPool("GameService", config.GameServiceAddresses, NullLogger<ServiceEndpointPool>.Instance);
        httpClient = new HttpClient(new GameServiceAuthenticationHandler(config)
        {
            InnerHandler = new ServiceEndpointHandler(gameServices) { InnerHandler = gameServices.CreatePrimaryHandler() }
        })
        {
            BaseAddress = config.GameServiceAddresses[0],
            Timeout = config.GameServiceTimeout
        };
        Client = new GameServiceClient(httpClient);
    }

    public long CallsNotConnected => gameServices.CallsNotConnected;

    public long CallsRepeated => gameServices.CallsRepeated;

    public int Number { get; }

    // The Shard Group whose GameService it calls, from 1.
    public int Group { get; }

    public GameServiceClient Client { get; }

    public string WorkerId => config.SimulationWorkerId;

    public string RuntimeId => identity.RuntimeId;

    public string ShardId => config.ShardId;

    public IReadOnlyCollection<ShardsSession> Sessions => (IReadOnlyCollection<ShardsSession>)sessions.Values;

    // The sessions that GameService ended while the Shard still held them.
    public IReadOnlyCollection<Guid> RefusedLeases => (IReadOnlyCollection<Guid>)refusedLeases.Keys;

    public Task<bool> RegisterAsync(CancellationToken cancellationToken)
    {
        return calls.RunAsync(ShardsCallKind.RegistryHeartbeat, SendRegistryHeartbeatAsync, cancellationToken, Group);
    }

    // Starts the worker's three loops, each this share of its interval after start, as if the
    // process had started at another moment than the other Shards'.
    public void StartLoops(ShardsSchedule schedule, long start, double share, CancellationToken cancellationToken)
    {
        Loop(config.RegistryHeartbeatInterval, due =>
            calls.Start(ShardsCallKind.RegistryHeartbeat, due, SendRegistryHeartbeatAsync, cancellationToken, Group));
        Loop(config.SessionComparisonInterval, due =>
            calls.Start(ShardsCallKind.SessionComparison, due, SendSessionComparisonAsync, cancellationToken, Group));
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
            joined.BlockRevision,
            joined.SessionGeneration,
            joined.SessionLeaseEpoch!.Value)
        {
            ItemStateRevision = joined.ItemStateRevision
        };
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

    // A player leaves in the middle of the run, as when a client goes to another Shard. The Shard
    // forgets the session first, so nothing it sends from now on names it.
    public Task<bool> LetGoAsync(ShardsSession session, CancellationToken cancellationToken)
    {
        session.HasLeft = true;
        sessions.TryRemove(session.Id, out _);
        confirmations.TryRemove(session.Id, out _);
        return ReleaseAsync(session, cancellationToken);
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
            cancellationToken,
            Group);
    }

    public Task<bool> GoOfflineAsync(CancellationToken cancellationToken)
    {
        return calls.RunAsync(
            ShardsCallKind.WorkerOffline,
            async token => (await Client.MarkSimulationWorkerOfflineAsync(WorkerId, RuntimeId, token)).Error?.Code,
            cancellationToken,
            Group);
    }

    public void Dispose()
    {
        httpClient.Dispose();
        gameServices.Dispose();
        checkpointGate.Dispose();
    }

    // Renews the one lease of every session, confirms the changes of the answer before, and takes
    // the new ones.
    private async Task<string?> SendRegistryHeartbeatAsync(CancellationToken cancellationToken)
    {
        var confirmed = confirmations.ToArray();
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
                RealtimeCompatibility.Previous)
            {
                ConfirmedSessionChanges = confirmed.Length == 0
                    ? null
                    : confirmed.Select(change => new SimulationSessionChangeConfirmation(change.Key, change.Value)).ToArray()
            },
            cancellationToken);
        if (result.Value is not { } answer)
        {
            return result.Error!.Code;
        }

        foreach (var change in confirmed)
        {
            confirmations.TryRemove(change);
        }

        foreach (var session in sessions.Values.Where(session => session.LeaseEpoch < answer.SessionLeaseEpoch))
        {
            refusedLeases[session.Id] = 0;
        }

        foreach (var change in answer.SessionChanges)
        {
            if (sessions.TryGetValue(change.SimulationSessionId, out var session) && session.Generation == change.SessionGeneration)
            {
                confirmations[change.SimulationSessionId] = change.Revision;
                RefuseWhenEnded(change.SimulationSessionId, change.Facts);
            }
        }

        return null;
    }

    // The Shard's whole list in one request, as the worker sends it.
    private async Task<string?> SendSessionComparisonAsync(CancellationToken cancellationToken)
    {
        var result = await Client.CompareSimulationSessionsAsync(
            WorkerId,
            new SimulationSessionComparisonRequest(
                RuntimeId,
                sessions.Values
                    .Select(session => new SimulationSessionComparisonEntry(session.Id, session.Token)
                    {
                        ItemStateRevision = session.ItemStateRevision,
                        BlockRevision = session.BlockRevision
                    })
                    .ToArray()),
            cancellationToken);
        if (result.Value is not { } answer)
        {
            return result.Error!.Code;
        }

        foreach (var difference in answer.Differences)
        {
            // A player who left since the list was made.
            if (!sessions.ContainsKey(difference.SimulationSessionId))
            {
                continue;
            }

            if (difference.Error is not null)
            {
                refusedLeases[difference.SimulationSessionId] = 0;
            }

            RefuseWhenEnded(difference.SimulationSessionId, difference.Facts);
        }

        return null;
    }

    private void RefuseWhenEnded(Guid sessionId, SimulationSessionFacts? facts)
    {
        if (facts?.AccountSessionEnded is not null)
        {
            refusedLeases[sessionId] = 0;
        }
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
                cancellationToken,
                Group);
        }
    }

    private async Task<string?> SendCheckpointAsync(ShardsSession[] due, long sequence, CancellationToken cancellationToken)
    {
        var batch = due.Where(session => !session.HasLeft).ToArray();
        if (batch.Length == 0)
        {
            return null;
        }

        var result = await Client.CheckpointCharacterStatesAsync(
            WorkerId,
            new SimulationCharacterCheckpointRequest(
                RuntimeId,
                batch.Select(session => State(session) with { Sequence = sequence }).ToArray()),
            cancellationToken);
        return result.Value is not { } answer
            ? result.Error!.Code
            : answer.Skipped > batch.Count(session => session.HasLeft) ? "checkpoint_skipped" : null;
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
