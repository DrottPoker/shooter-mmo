using System.Globalization;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.WorldCollision;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Realtime;

// The start check of the transitions: the worker loads the collision around every arrival before
// its loop starts, and every arrival must give a player walkable ground in the state that a move
// through the transition builds there. A World whose arrival has none would strand every player
// in the volume, so the worker does not start.
internal static class PlaceArrivalCheck
{
    // Group the ends by chunk, then visit neighbouring chunks together so their windows overlap.
    // The dynamic collision world is still empty at startup.
    public static void LoadAndRequireGround(SimulationWorkerConfig config, WorldCollisionStreamingStore store)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(store);
        var places = config.Places;
        var groups = Arrivals(places)
            .GroupBy(entry => store.ChunkAt(entry.Position))
            .OrderByDescending(group => group.Key.Z)
            .ThenBy(group => group.Key.X);
        foreach (var group in groups)
        {
            store.LoadBeforeStart([group.First().Position]);
            foreach (var entry in group)
            {
                var arrival = places.Arrival(entry.Transition, entry.End);
                var state = PlayerMovementSimulation.CreateInitialState(
                    config.MovementSimulation,
                    store.CollisionWorld,
                    arrival.X,
                    arrival.Y,
                    arrival.Z,
                    arrival.YawDegrees);
                if (!state.IsGrounded)
                {
                    throw new InvalidOperationException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"Transition '{places.TransitionId(entry.Transition)}' has no walkable ground at the arrival of end {entry.End} ({arrival.X}, {arrival.Y}, {arrival.Z}), so no player could go through it to that end."));
                }
            }
        }

        var spawn = config.MovementSpawn;
        store.LoadBeforeStart([new SimulationVector3(spawn.X, spawn.Y, spawn.Z)]);
    }

    private static IEnumerable<(int Transition, int End, SimulationVector3 Position)> Arrivals(WorldPlaceLayout places)
    {
        for (var transition = 0; transition < places.TransitionCount; transition++)
        {
            for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
            {
                var arrival = places.Arrival(transition, end);
                yield return (transition, end, new SimulationVector3(arrival.X, arrival.Y, arrival.Z));
            }
        }
    }
}
