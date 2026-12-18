using System.Diagnostics;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Entities;

namespace Mmorpg.SimulationWorker.Realtime;

// Broadcasts movement snapshots: one owner snapshot per player plus interest-filtered
// remote snapshots of players and Mobs, whose visible sets the interest refresh of the tick
// before brought up to date. Every entity's remote record is quantized once per
// snapshot, and the scheduler sends each recipient the records that are due for it, nearest
// tier first, within its own byte budget and its share of the aggregate one, assembled
// in reusable buffers. The recipient rotation keeps the aggregate budget fair across peers in
// registry order. A recipient whose packets fail to build or send is disconnected alone, and
// the others still get theirs. The aggregate budget refills on the time provider's clock,
// the system's unless the replication benchmark gives it its own. Loop-confined.
internal sealed class SnapshotReplicator(
    SimulationWorkerConfig config,
    IMobSnapshotSource mobs,
    SimulationEntityRegistry entityRegistry,
    ConnectionEntityBindingRegistry connectionBindings,
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    EntityPresenceReplicator presence,
    RealtimeNetworkMetrics networkMetrics,
    RealtimePerformanceMetrics performanceMetrics,
    RealtimeSimulationClock clock,
    RealtimeFailureIsolation isolation,
    TimeProvider? timeProvider = null,
    uint lastSnapshotSequence = 0,
    int maxPlanningWorkers = 4)
{
    public const string PhaseName = "snapshots";

    private readonly List<PlayerSimulationEntity> playerBuffer = [];
    private readonly List<SnapshotRecipient> snapshotRecipientBuffer = [];
    private readonly List<SnapshotEntityState> mobStateBuffer = [];
    private readonly SnapshotRecords records = new();
    private const int BatchSize = 256;
    private const int ParallelVisibleEntries = 32_768;
    private readonly ParallelOptions planOptions = new() { MaxDegreeOfParallelism = Math.Min(maxPlanningWorkers, Environment.ProcessorCount) };
    private readonly PendingPlan?[] batch = new PendingPlan[BatchSize];
    private Action<int>? planRecipient;
    private int planBudget;
    private readonly Dictionary<int, SnapshotRecipientState> recipientStates = [];
    private readonly List<int> staleRecipientStates = [];
    private readonly Dictionary<ulong, OwnerState> ownerStates = [];
    private readonly byte[] ownerPacketBuffer = new byte[RealtimeProtocol.OwnerSimulationSnapshotPacketSize];
    private readonly SnapshotRecipientRotation snapshotRecipientRotation = new();
    private readonly TokenBucket aggregateSnapshotBytes = new(
        config.UdpQuotas.AggregateSnapshotBytesPerSecond,
        config.UdpQuotas.AggregateSnapshotByteBurst,
        timeProvider);

    // Where a snapshot's time goes: the records, the owner snapshots, and the remote snapshots'
    // plans, chunk encoding, and sends, each summed over the recipients.
    private readonly RealtimePerformanceMetrics.DurationTimer recordsTimer =
        performanceMetrics.TickPhasePartTimer(PhaseName, "records");
    private readonly RealtimePerformanceMetrics.DurationTimer ownerSnapshotsTimer =
        performanceMetrics.TickPhasePartTimer(PhaseName, "owner snapshots");
    private readonly RealtimePerformanceMetrics.DurationTimer remotePlansTimer =
        performanceMetrics.TickPhasePartTimer(PhaseName, "remote plans");
    private readonly RealtimePerformanceMetrics.DurationTimer remoteEncodingTimer =
        performanceMetrics.TickPhasePartTimer(PhaseName, "remote encoding");
    private readonly RealtimePerformanceMetrics.DurationTimer remoteSendsTimer =
        performanceMetrics.TickPhasePartTimer(PhaseName, "remote sends");

    // The sequence of the last broadcast, which wraps; a test starts it near the end of the range.
    private uint snapshotSequence = lastSnapshotSequence;

    // Sends the snapshots on the snapshot ticks.
    public void AddTickPhase(SimulationTickPhases phases, SimulationTickCadence cadence)
    {
        ArgumentNullException.ThrowIfNull(cadence);
        phases.AddPeriodic(
            SimulationTickOrder.Snapshots,
            PhaseName,
            (in SimulationTick tick) =>
            {
                if (!cadence.IsSnapshotTick(tick.ServerTick))
                {
                    return false;
                }

                Broadcast();
                return true;
            });
    }

    public void Broadcast()
    {
        var broadcastStarted = Stopwatch.GetTimestamp();
        var sentPacketCount = 0;
        var encodedPacketCount = 0;
        var remoteRecipientCount = 0;
        long deferredEntityUpdateCount = 0;
        try
        {
            // The sequence is committed before anything reports under it: a broadcast that fails
            // afterwards must not let the next one reuse it, since the records refuse a second
            // report of one sequence and the snapshot phase would then fail on every run.
            var sequence = unchecked(snapshotSequence + 1u);
            snapshotSequence = sequence;
            records.BeginSnapshot(sequence);
            ownerStates.Clear();
            entityRegistry.CopyPlayersTo(playerBuffer);
            foreach (var entity in playerBuffer)
            {
                // Other players see where the character is now, a lingering body without a peer
                // too; an owner gets the state after the last processed input, which its
                // reconciliation replays from.
                records.Report(entity.NetworkEntityId, entity.Movement.State);
                if (!connectionBindings.TryGetConnectionId(entity.NetworkEntityId, out _))
                {
                    continue;
                }

                ownerStates.Add(
                    entity.NetworkEntityId,
                    new OwnerState(entity.Movement.LastProcessedInputSequence, entity.Movement.ConfirmedState));
            }

            if (playerBuffer.Count == 0)
            {
                return;
            }

            mobs.CopyStatesTo(mobStateBuffer);
            foreach (var mob in mobStateBuffer)
            {
                records.Report(mob.EntityId, mob.State);
            }

            records.EndReports();
            var recordsEnded = Stopwatch.GetTimestamp();
            recordsTimer.Record(Stopwatch.GetElapsedTime(broadcastStarted, recordsEnded));

            snapshotRecipientBuffer.Clear();
            foreach (var context in peers.Contexts)
            {
                if (context.Session is null
                    || !connectionBindings.TryGetEntityId(
                        context.PeerId,
                        out var controlledEntityId)
                    || !peers.TryGetCurrentPeer(context, out var peer))
                {
                    continue;
                }

                snapshotRecipientBuffer.Add(new SnapshotRecipient(
                    context,
                    peer,
                    controlledEntityId));
            }

            if (snapshotRecipientBuffer.Count == 0)
            {
                return;
            }

            // A recipient's own budget, or its share of the aggregate one when that is smaller.
            var bytesPerRecipient = Math.Max(
                RealtimeProtocol.OwnerSimulationSnapshotPacketSize,
                Math.Min(
                    config.SnapshotReplication.PlayerBytesPerSecond / config.SnapshotRateHz,
                    config.UdpQuotas.AggregateSnapshotBytesPerSecond
                        / config.SnapshotRateHz
                        / snapshotRecipientBuffer.Count));

            foreach (var recipient in snapshotRecipientBuffer)
            {
                if (!ownerStates.TryGetValue(recipient.ControlledEntityId, out var owner))
                {
                    continue;
                }

                try
                {
                    var ownerPacket = EncodeOwnerSnapshot(owner);
                    encodedPacketCount++;
                    if (!aggregateSnapshotBytes.TryConsume(ownerPacket.Length))
                    {
                        networkMetrics.RecordSnapshotBackpressureDropped(1);
                        continue;
                    }

                    if (!recipient.Context.Quota.TryConsumeSnapshot(ownerPacket.Length))
                    {
                        networkMetrics.RecordSnapshotDropped(1);
                        continue;
                    }

                    sender.SendUnreliable(recipient.Peer, ownerPacket);
                    sentPacketCount++;
                    networkMetrics.RecordSnapshotEntities(1);
                    networkMetrics.RecordSnapshotBytes(ownerPacket.Length);
                }
                catch (Exception exception)
                {
                    isolation.DisconnectPeer(PhaseName, recipient.Peer, recipient.Context, exception);
                }
            }

            // The owner snapshots include gathering the recipients.
            ownerSnapshotsTimer.Record(Stopwatch.GetElapsedTime(recordsEnded));

            // Wall time for planning (including the join), encoding and sending.
            long planTicks = 0;
            long encodingTicks = 0;
            long sendTicks = 0;
            var recipientStart = snapshotRecipientRotation.Begin(
                snapshotRecipientBuffer.Count);
            var lastAdmittedRecipientOffset = -1;
            planBudget = bytesPerRecipient;
            for (var recipientIndex = 0;
                recipientIndex < snapshotRecipientBuffer.Count;
                recipientIndex++)
            {
                var partStarted = Stopwatch.GetTimestamp();
                var batchIndex = recipientIndex % BatchSize;
                if (batchIndex == 0)
                {
                    PlanBatch(recipientStart, recipientIndex);
                }

                var pending = batch[batchIndex]!;
                var recipient = pending.Recipient;
                var scheduler = pending.Scheduler;
                var sent = false;
                try
                {
                    if (pending.Error is { } error)
                    {
                        isolation.DisconnectPeer(PhaseName, recipient.Peer, recipient.Context, error);
                        continue;
                    }

                    var plan = pending.Plan;
                    var planned = Stopwatch.GetTimestamp();
                    planTicks += planned - partStarted;
                    partStarted = planned;
                    deferredEntityUpdateCount += plan.DeferredCount;
                    if (plan.PacketCount == 0)
                    {
                        continue;
                    }

                    if (!aggregateSnapshotBytes.TryConsume(plan.TotalBytes))
                    {
                        networkMetrics.RecordSnapshotBackpressureDropped(plan.PacketCount);
                        continue;
                    }

                    lastAdmittedRecipientOffset = recipientIndex;

                    if (!recipient.Context.Quota.TryConsumeSnapshot(plan.TotalBytes))
                    {
                        networkMetrics.RecordSnapshotDropped(plan.PacketCount);
                        continue;
                    }

                    remoteRecipientCount++;
                    for (var packetIndex = 0; packetIndex < plan.PacketCount; packetIndex++)
                    {
                        var packet = scheduler.WriteChunk(
                            packetIndex,
                            clock.ServerTick,
                            out var recordCount);
                        var encoded = Stopwatch.GetTimestamp();
                        encodingTicks += encoded - partStarted;
                        encodedPacketCount++;
                        sender.SendUnreliable(recipient.Peer, packet);
                        sentPacketCount++;
                        networkMetrics.RecordSnapshotEntities(recordCount);
                        networkMetrics.RecordSnapshotBytes(packet.Length);
                        partStarted = Stopwatch.GetTimestamp();
                        sendTicks += partStarted - encoded;
                    }

                    sent = true;
                }
                catch (Exception exception)
                {
                    isolation.DisconnectPeer(PhaseName, recipient.Peer, recipient.Context, exception);
                }
                finally
                {
                    scheduler.Complete(sent);
                    pending.Clear();
                    planTicks += Stopwatch.GetTimestamp() - partStarted;
                }
            }

            snapshotRecipientRotation.Complete(
                snapshotRecipientBuffer.Count,
                lastAdmittedRecipientOffset);
            ForgetStaleRecipients();
            remotePlansTimer.Record(Stopwatch.GetElapsedTime(0, planTicks));
            remoteEncodingTimer.Record(Stopwatch.GetElapsedTime(0, encodingTicks));
            remoteSendsTimer.Record(Stopwatch.GetElapsedTime(0, sendTicks));
        }
        finally
        {
            performanceMetrics.RecordSnapshotSends(
                remoteRecipientCount,
                encodedPacketCount,
                sentPacketCount,
                deferredEntityUpdateCount);
            performanceMetrics.RecordSnapshotBroadcast(
                Stopwatch.GetElapsedTime(broadcastStarted));
        }
    }

    // What the recipient got so far, or a new state for another connection or character.
    // The loop freezes the interest lists and records while workers read them. Each worker
    // writes only its recipient's state and scratch buffers. Quotas, sends and disconnects
    // stay on the loop in rotation order, after all workers have joined.
    private void PlanBatch(int start, int offset)
    {
        var count = Math.Min(BatchSize, snapshotRecipientBuffer.Count - offset);
        var entries = 0;
        for (var i = 0; i < count; i++)
        {
            var recipient = snapshotRecipientBuffer[(start + offset + i) % snapshotRecipientBuffer.Count];
            var pending = batch[i] ??= new PendingPlan(config.SnapshotReplication);
            pending.Recipient = recipient;
            pending.State = RecipientStateOf(recipient);
            entries += pending.State.Entities.Count;
        }

        if (entries >= ParallelVisibleEntries && planOptions.MaxDegreeOfParallelism > 1)
        {
            Parallel.For(0, count, planOptions, planRecipient ??= PlanRecipient);
            return;
        }

        for (var i = 0; i < count; i++)
        {
            PlanRecipient(i);
        }
    }

    private void PlanRecipient(int index)
    {
        var pending = batch[index]!;
        try
        {
            presence.GetVisibleSpans(pending.Recipient.Context.PeerId, out var visible, out var near, out var version);
            pending.Plan = pending.Scheduler.Plan(records, pending.State!, visible, near, planBudget, version);
        }
        catch (Exception exception)
        {
            pending.Error = exception;
        }
    }

    private sealed class PendingPlan(SnapshotReplicationConfig settings)
    {
        public SnapshotScheduler Scheduler { get; } = new(settings);
        public SnapshotRecipient Recipient { get; set; }
        public SnapshotRecipientState? State { get; set; }
        public SnapshotRecipientPlan Plan { get; set; }
        public Exception? Error { get; set; }

        public void Clear()
        {
            Recipient = default;
            State = null;
            Error = null;
        }
    }

    private SnapshotRecipientState RecipientStateOf(SnapshotRecipient recipient)
    {
        var peerId = recipient.Context.PeerId;
        if (!recipientStates.TryGetValue(peerId, out var state)
            || !ReferenceEquals(state.Context, recipient.Context)
            || state.ControlledEntityId != recipient.ControlledEntityId)
        {
            state = new SnapshotRecipientState(recipient.Context, recipient.ControlledEntityId);
            recipientStates[peerId] = state;
        }

        return state;
    }

    // Drops the states of connections that this snapshot had no recipient for.
    private void ForgetStaleRecipients()
    {
        if (recipientStates.Count <= snapshotRecipientBuffer.Count)
        {
            return;
        }

        staleRecipientStates.Clear();
        foreach (var pair in recipientStates)
        {
            if (pair.Value.LastSequence != snapshotSequence)
            {
                staleRecipientStates.Add(pair.Key);
            }
        }

        foreach (var peerId in staleRecipientStates)
        {
            recipientStates.Remove(peerId);
        }
    }

    // The owner snapshot in the reusable owner packet buffer, which the transport copies. It throws
    // for a state that is not finite, as the protocol's validation does.
    private ReadOnlySpan<byte> EncodeOwnerSnapshot(in OwnerState owner)
    {
        var state = owner.State;
        var progress = state.PathProgress;
        var length = RealtimeProtocol.EncodeOwnerSimulationSnapshot(
            ownerPacketBuffer,
            snapshotSequence,
            clock.ServerTick,
            owner.LastProcessedInputSequence,
            state.PositionX,
            state.PositionY,
            state.PositionZ,
            state.VelocityX,
            state.VelocityY,
            state.VelocityZ,
            state.YawDegrees,
            state.IsGrounded,
            progress.PathId,
            (byte)progress.NextWaypointIndex,
            (byte)progress.BlockedTicks);
        return ownerPacketBuffer.AsSpan(0, length);
    }

    // The state after the owner's last processed input, which its reconciliation replays from.
    private readonly record struct OwnerState(uint LastProcessedInputSequence, PlayerMovementState State);
}
