using System.Diagnostics;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Shared.Tests;

// Nobody gets stuck in the underground rooms built from room maps. The rule of the map proves it
// from the cells' levels; this proves it on the baked collision, with every curb, piece, barrier,
// and deep water edge, and with the falls that a level map knows nothing of.
public sealed partial class DevelopmentWorldLayoutTests
{
    // A walk is taken in steps of this length, and one that ends in the air goes on until it
    // lands, at most this long, so a walker also falls as far out as its speed takes it.
    private const float RoomStepDistance = 1f;
    private const uint RoomStepTicks = 120;

    // Two stops of a walk this close, across and in height, are one place.
    private const float RoomPlaceSize = 0.5f;
    private const float RoomPlaceHeight = 0.25f;

    // From where a character arrives in the room, steps toward each of the eight directions from
    // every place that such a step reaches, and from each of those places steps lead back to an
    // end of the room that can be entered.
    [Theory]
    [MemberData(nameof(MappedRooms))]
    public void EveryPlaceAWalkReachesInAMappedRoomLeadsBackOut(string worldId, string placeId)
    {
        var clock = Stopwatch.StartNew();
        var world = CollisionWorld(worldId);
        var settings = SettingsFor(worldId);
        var ends = LoadManifest(worldId).transitions.SelectMany(transition => transition.ends).Where(end => end.placeId == placeId).ToArray();
        var numbers = new Dictionary<(int X, int Y, int Z), int>();
        var places = new List<SimulationVector3>();
        var arrivesFrom = new List<HashSet<int>>();

        int PlaceAt(SimulationVector3 position)
        {
            var key = (
                (int)MathF.Floor(position.X / RoomPlaceSize),
                (int)MathF.Round(position.Y / RoomPlaceHeight),
                (int)MathF.Floor(position.Z / RoomPlaceSize));
            if (!numbers.TryGetValue(key, out var number))
            {
                number = places.Count;
                numbers.Add(key, number);
                places.Add(position);
                arrivesFrom.Add([]);
            }

            return number;
        }

        var exits = new List<int>();
        foreach (var end in ends)
        {
            var place = PlaceAt(new SimulationVector3(end.arrival.x, end.arrival.y, end.arrival.z));
            if (WorldPlaces.CanBeEntered(end))
            {
                exits.Add(place);
            }
        }

        // Wave by wave, so the walks run in parallel and the places keep one order.
        for (var first = 0; first < places.Count;)
        {
            var stops = new List<SimulationVector3>[places.Count - first];
            Parallel.For(0, stops.Length, index => stops[index] = StepsFrom(world, settings, places[first + index]));
            foreach (var reached in stops)
            {
                foreach (var stop in reached)
                {
                    arrivesFrom[PlaceAt(stop)].Add(first);
                }

                first++;
            }
        }

        var leaves = new bool[places.Count];
        var queue = new Queue<int>(exits);
        exits.ForEach(exit => leaves[exit] = true);
        while (queue.TryDequeue(out var place))
        {
            foreach (var from in arrivesFrom[place].Where(from => !leaves[from]))
            {
                leaves[from] = true;
                queue.Enqueue(from);
            }
        }

        var stuck = Enumerable.Range(0, places.Count).Where(place => !leaves[place]).Select(place => places[place]).ToArray();
        Assert.True(exits.Count > 0 && places.Count > exits.Count, $"No walk starts in {placeId}.");
        Assert.True(stuck.Length == 0, $"{stuck.Length} of {places.Count} places that a walk reaches in {placeId} lead nowhere "
            + $"({clock.ElapsedMilliseconds} ms), such as:" + Environment.NewLine
            + string.Join(Environment.NewLine, stuck.Take(20).Select(place => $"({place.X:0.00}, {place.Y:0.00}, {place.Z:0.00})")));
    }

    // Where a walker stands on the ground on its way one step from the place toward each of the
    // eight directions.
    private static List<SimulationVector3> StepsFrom(ICollisionWorld world, MovementSimulationSettings settings, SimulationVector3 from)
    {
        var stops = new List<SimulationVector3>();
        var buffer = new CollisionQueryBuffer();
        for (var direction = 0; direction < 8; direction++)
        {
            var (sin, cos) = MathF.SinCos(direction * MathF.PI / 4f);
            var path = new MovementPath(1, [new SimulationVector3(from.X + (sin * RoomWalkDistance), from.Y, from.Z + (cos * RoomWalkDistance))]);
            var state = PlayerMovementSimulation.CreateInitialState(settings, world, from.X, from.Y, from.Z, 0f);
            for (uint tick = 1; tick <= RoomStepTicks && state.PathProgress.NextWaypointIndex < path.Count; tick++)
            {
                state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, world, buffer);
                if (!state.IsGrounded)
                {
                    continue;
                }

                stops.Add(state.Position);
                var walked = MathF.Pow(state.PositionX - from.X, 2f) + MathF.Pow(state.PositionZ - from.Z, 2f);
                if (walked >= RoomStepDistance * RoomStepDistance)
                {
                    break;
                }
            }
        }

        return stops;
    }
}
