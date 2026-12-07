using System.Globalization;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.SimulationWorker.Realtime;

// The start check of the transitions: the worker loads the collision around every arrival before
// its loop starts, and every arrival must give a player walkable ground in the state that a move
// through the transition builds there. A World whose arrival has none would strand every player
// in the volume, so the worker does not start.
internal static class PlaceArrivalCheck
{
    // The arrival of every transition end, in transition and end order.
    public static IEnumerable<SimulationVector3> Positions(WorldPlaceLayout places)
    {
        ArgumentNullException.ThrowIfNull(places);
        for (var transition = 0; transition < places.TransitionCount; transition++)
        {
            for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
            {
                var arrival = places.Arrival(transition, end);
                yield return new SimulationVector3(arrival.X, arrival.Y, arrival.Z);
            }
        }
    }

    // Throws InvalidOperationException naming the first transition end whose arrival has no
    // walkable ground in the loaded collision.
    public static void RequireGround(SimulationWorkerConfig config, ICollisionWorld collisionWorld)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(collisionWorld);
        var places = config.Places;
        for (var transition = 0; transition < places.TransitionCount; transition++)
        {
            for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
            {
                var arrival = places.Arrival(transition, end);
                var state = PlayerMovementSimulation.CreateInitialState(
                    config.MovementSimulation,
                    collisionWorld,
                    arrival.X,
                    arrival.Y,
                    arrival.Z,
                    arrival.YawDegrees);
                if (!state.IsGrounded)
                {
                    throw new InvalidOperationException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"Transition '{places.TransitionId(transition)}' has no walkable ground at the arrival of end {end} ({arrival.X}, {arrival.Y}, {arrival.Z}), so no player could go through it to that end."));
                }
            }
        }
    }
}
