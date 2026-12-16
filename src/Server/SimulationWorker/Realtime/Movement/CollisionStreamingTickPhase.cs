using System.Diagnostics;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.WorldCollision;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Realtime;

// Keeps the collision chunks around the players, the World spawn, the destinations of nearby ways,
// the moving Mobs, and the places that a join or a teleport waits for loaded. The store plans
// only when an anchor changed its chunk, loads on its background loader, and takes the finished
// chunks in here; then the waiting joins and teleports whose places are loaded go back to the
// completion queue. No file is read here. Without a streaming store it does nothing, but its
// duration is still recorded. Loop-confined.
internal sealed class CollisionStreamingTickPhase(
    SimulationWorkerConfig config,
    MobSystem mobs,
    WorldCollisionStreamingStore? collisionStreamingStore,
    CollisionChunkGate gate,
    RealtimePerformanceMetrics performanceMetrics)
{
    private readonly List<SimulationVector3> anchorBuffer = [];

    private readonly TransitionPrefetch prefetch = new(config.Places);

    public void AddTickPhase(SimulationTickPhases phases)
    {
        // Movement steps against the loaded chunks, and a missing chunk is no collision at all.
        phases.AddPrerequisite(SimulationTickOrder.CollisionStreaming, "collision streaming", Run);
    }

    private void Run(in SimulationTick tick)
    {
        var started = Stopwatch.GetTimestamp();
        Refresh(tick.Players);
        performanceMetrics.RecordCollisionStreaming(Stopwatch.GetElapsedTime(started));
    }

    private void Refresh(SimulationTickPlayers players)
    {
        if (collisionStreamingStore is null)
        {
            return;
        }

        anchorBuffer.Clear();
        prefetch.Clear();
        foreach (var entity in players)
        {
            var position = entity.Movement.State.Position;
            anchorBuffer.Add(position);
            prefetch.AddDestinations(position, anchorBuffer);
        }

        anchorBuffer.Add(new SimulationVector3(
            config.MovementSpawn.X,
            config.MovementSpawn.Y,
            config.MovementSpawn.Z));
        mobs.CopyCollisionAnchorsTo(anchorBuffer);
        gate.AddAnchorsTo(anchorBuffer);
        collisionStreamingStore.Refresh(anchorBuffer);
        gate.ReleaseLoadedPlaces();
    }
}

// At walking speed there are three seconds to load the far side. Keep just one anchor
// per destination even when a crowd approaches the same opening.
internal sealed class TransitionPrefetch(WorldPlaceLayout places)
{
    internal const float Distance = 15f;
    private readonly List<int> nearby = [];
    private readonly HashSet<int> requested = [];

    public void Clear() => requested.Clear();

    public void AddDestinations(SimulationVector3 position, List<SimulationVector3> anchors)
    {
        nearby.Clear();
        places.CollectNearEnds(position.X, position.Z, Distance, nearby);
        foreach (var index in nearby)
        {
            if (requested.Add(index))
            {
                var arrival = places.Arrival(index / WorldPlaces.TransitionEndCount, WorldPlaces.OtherEnd(index % WorldPlaces.TransitionEndCount));
                anchors.Add(new SimulationVector3(arrival.X, arrival.Y, arrival.Z));
            }
        }
    }
}
