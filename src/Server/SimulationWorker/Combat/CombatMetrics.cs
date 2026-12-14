using System.Diagnostics.Metrics;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Combat;

public sealed record CombatMobActivitySnapshot(
    long EngagedMobs,
    long MovingMobs,
    long MobPathQueue,
    long MobPathPlans);

// Combat instruments. Labels are low-cardinality kinds and outcomes, never an identity.
public sealed class CombatMetrics : IDisposable
{
    public const string MeterName = "Mmorpg.SimulationWorker.Combat";

    private readonly Meter meter = new(MeterName);
    private readonly Counter<long> attacks;
    private readonly Counter<long> abilities;
    private readonly Counter<long> consumables;
    private readonly Counter<long> casts;
    private readonly Counter<long> heals;
    private readonly Counter<long> healthRestored;
    private readonly Counter<long> hits;
    private readonly Counter<long> deaths;
    private readonly Counter<long> ammunitionBatches;
    private readonly Counter<long> droppedShots;
    private readonly Counter<long> deathPartitions;
    private readonly Histogram<double> phaseDuration;
    private readonly Histogram<double> mobPhaseDuration;
    private readonly Counter<long> mobPathPlans;
    private long activeCombatants;
    private long pendingShots;
    private long engagedMobs;
    private long movingMobs;
    private long mobPathQueue;
    private long mobPathPlanTotal;

    public CombatMetrics()
    {
        attacks = meter.CreateCounter<long>("simulation_worker.combat.attacks");
        abilities = meter.CreateCounter<long>("simulation_worker.combat.abilities");
        consumables = meter.CreateCounter<long>("simulation_worker.combat.consumables");
        casts = meter.CreateCounter<long>("simulation_worker.combat.casts");
        heals = meter.CreateCounter<long>("simulation_worker.combat.heals");
        healthRestored = meter.CreateCounter<long>("simulation_worker.combat.health_restored");
        hits = meter.CreateCounter<long>("simulation_worker.combat.hits");
        deaths = meter.CreateCounter<long>("simulation_worker.combat.deaths");
        ammunitionBatches = meter.CreateCounter<long>("simulation_worker.combat.ammunition_batches");
        droppedShots = meter.CreateCounter<long>("simulation_worker.combat.dropped_shots");
        deathPartitions = meter.CreateCounter<long>("simulation_worker.combat.death_partitions");
        phaseDuration = meter.CreateHistogram<double>("simulation_worker.combat.phase.duration", "ms");
        meter.CreateObservableGauge(
            "simulation_worker.combat.active_combatants",
            () => Volatile.Read(ref activeCombatants));
        meter.CreateObservableGauge(
            "simulation_worker.combat.pending_shots",
            () => Volatile.Read(ref pendingShots));
        mobPhaseDuration = meter.CreateHistogram<double>("simulation_worker.combat.mob_phase.duration", "ms");
        mobPathPlans = meter.CreateCounter<long>("simulation_worker.combat.mob_path_plans");
        meter.CreateObservableGauge(
            "simulation_worker.combat.engaged_mobs",
            () => Volatile.Read(ref engagedMobs));
        meter.CreateObservableGauge(
            "simulation_worker.combat.moving_mobs",
            () => Volatile.Read(ref movingMobs));
        meter.CreateObservableGauge(
            "simulation_worker.combat.mob_path_queue",
            () => Volatile.Read(ref mobPathQueue));
    }

    internal void RecordAttack(CombatantKind kind)
    {
        attacks.Add(1, Kind(kind));
    }

    // Outcome is used, or the error code that refused the ability intent, a stable code from a
    // fixed set.
    public void RecordAbility(string outcome)
    {
        abilities.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }

    // Outcome is used, a spent consumable; refused, a use that a check or its spend refused;
    // retried, one more call after an answer that may hide a commit; or uncertain, a use whose
    // every call ended so, which may have spent the item without an effect.
    public void RecordConsumable(string outcome)
    {
        consumables.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }

    // Outcome is started, released, or cancelled.
    public void RecordCast(string outcome)
    {
        casts.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }

    // A heal that landed, by the kind of its recipient, and the health it restored, 0 on full
    // health.
    internal void RecordHeal(CombatantKind recipientKind, int restored)
    {
        heals.Add(1, Kind(recipientKind));
        if (restored > 0)
        {
            healthRestored.Add(restored, Kind(recipientKind));
        }
    }

    internal void RecordHit(CombatantKind targetKind)
    {
        hits.Add(1, Kind(targetKind));
    }

    internal void RecordDeath(CombatantKind kind)
    {
        deaths.Add(1, Kind(kind));
    }

    // Outcome is committed, retried, rejected, or session_ended.
    public void RecordAmmunitionBatch(string outcome)
    {
        ammunitionBatches.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void RecordDroppedShots(long count)
    {
        if (count > 0)
        {
            droppedShots.Add(count);
        }
    }

    // Outcome is committed, retried, rejected, or session_ended.
    public void RecordDeathPartition(string outcome)
    {
        deathPartitions.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
    }

    public void RecordPhase(TimeSpan duration)
    {
        phaseDuration.Record(duration.TotalMilliseconds);
    }

    public void SetActiveCombatants(long count)
    {
        Interlocked.Exchange(ref activeCombatants, count);
    }

    public void SetPendingShots(long count)
    {
        Interlocked.Exchange(ref pendingShots, count);
    }

    // The Mob brain and movement phase of one tick.
    public void RecordMobPhase(TimeSpan duration)
    {
        mobPhaseDuration.Record(duration.TotalMilliseconds);
    }

    // Outcome is reached, closest, or no_path.
    public void RecordMobPathPlan(string outcome)
    {
        mobPathPlans.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        Interlocked.Increment(ref mobPathPlanTotal);
    }

    // Mobs that chase, attack, or evade; Mobs whose pose changed this tick; and routes
    // that wait for the planning budget.
    public void SetMobActivity(long engaged, long moving, long queuedPlans)
    {
        Interlocked.Exchange(ref engagedMobs, engaged);
        Interlocked.Exchange(ref movingMobs, moving);
        Interlocked.Exchange(ref mobPathQueue, queuedPlans);
    }

    // The Mob gauges as they stand and the Mob routes planned since the worker started, for the
    // performance file.
    public CombatMobActivitySnapshot CaptureMobActivity()
    {
        return new CombatMobActivitySnapshot(
            Volatile.Read(ref engagedMobs),
            Volatile.Read(ref movingMobs),
            Volatile.Read(ref mobPathQueue),
            Volatile.Read(ref mobPathPlanTotal));
    }

    public void Dispose()
    {
        meter.Dispose();
    }

    private static KeyValuePair<string, object?> Kind(CombatantKind kind)
    {
        return new KeyValuePair<string, object?>(
            "kind",
            kind == CombatantKind.Player ? "player" : "mob");
    }
}
