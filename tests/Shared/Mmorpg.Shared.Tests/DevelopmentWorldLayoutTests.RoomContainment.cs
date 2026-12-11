using System.Diagnostics;
using System.Text.Json;
using Mmorpg.GameSimulation;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Content;

namespace Mmorpg.Shared.Tests;

// The underground rooms built from room maps hold every walker: no straight walk leaves a room
// over a wall, as the bake of each development World holds the rooms.
public sealed partial class DevelopmentWorldLayoutTests
{
    // A room map's cells, as content/README.md describes them: the level of a cell is 0 to 9,
    // then a to z, 0.5 m each from the World's ground height; a chasm's black bottom lies
    // ChasmDepth below its level, a StairDown's well reaches StairDownDepth below the floor.
    private const float RoomLevelHeight = 0.5f;
    private const float RoomCellSize = 2f;
    private const float RoomChasmDepth = 2f;
    private const float RoomStairDownDepth = 2.8f;

    // Each walk aims this far from its start and lasts this long, long enough to cross a few
    // cells, fall from the highest ledge, and slide along a wall.
    private const float RoomWalkDistance = 10f;
    private const uint RoomWalkTicks = 120;

    // A walker stays this close above the lowest floor, as the simulation rests on it.
    private const float RoomFloorTolerance = 0.05f;

    // A walk starts on the first ground below this height above its cell's level: above a ramp's
    // middle and a bridge's deck, below the beam of a TimberSet beside the cell.
    private const float RoomStartAbove = 1.5f;

    // Every room map of every development World, by World and place id; a World without room
    // maps adds no case.
    public static TheoryData<string, string> MappedRooms
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var worldId in WorldActorTestData.CheckedInWorldIds())
            {
                var directory = Path.Combine(ContentLayout.WorldDirectory(RepositoryPaths.Content, worldId), "rooms");
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                foreach (var file in Directory.GetFiles(directory, "*.json").OrderBy(path => path, StringComparer.Ordinal))
                {
                    data.Add(worldId, Path.GetFileNameWithoutExtension(file));
                }
            }

            return data;
        }
    }

    // Nobody leaves a mapped room over a wall: from the middle of every floor cell beside the
    // room's rock, a cell with rock or an opening in one of its eight neighbors, a straight walk
    // toward each of the eight directions never takes the walker below the room's lowest floor,
    // the lowest level of its cells, a chasm's bottom, or a StairDown's well, and never out of
    // the place's bounds in plan. The walks start on the cell's ground, on the deck of a bridge,
    // or on the bed of water; they do not start on a prop, a half cell, a chasm, an opening, or
    // a drop, and they cover only straight walks from the edge of the room, not every route.
    [Theory]
    [MemberData(nameof(MappedRooms))]
    public void NoStraightWalkLeavesAMappedRoom(string worldId, string placeId)
    {
        var manifest = LoadManifest(worldId);
        var world = CollisionWorld(worldId);
        var settings = SettingsFor(worldId);
        var bounds = manifest.places.Single(place => place.id == placeId).bounds;
        var map = LoadRoomMap(worldId, placeId);
        var lowest = map.LowestFloor(manifest.groundHeight);
        var failures = new List<string>();
        var walks = 0;
        var clock = Stopwatch.StartNew();
        var directions = new (string Name, float X, float Z)[]
        {
            ("north", 0f, 1f), ("north-east", 1f, 1f), ("east", 1f, 0f), ("south-east", 1f, -1f),
            ("south", 0f, -1f), ("south-west", -1f, -1f), ("west", -1f, 0f), ("north-west", -1f, 1f),
        };

        foreach (var (column, row) in map.StartCells())
        {
            var x = bounds.minimumX + ((column + 0.5f) * RoomCellSize);
            var z = bounds.minimumZ + ((map.Rows.Length - row - 0.5f) * RoomCellSize);
            var start = GroundBelow(world, x, z, manifest.groundHeight + (map.Level(column, row) * RoomLevelHeight) + RoomStartAbove);
            foreach (var (name, dx, dz) in directions)
            {
                walks++;
                var scale = RoomWalkDistance / MathF.Sqrt((dx * dx) + (dz * dz));
                var path = new MovementPath(1, [new SimulationVector3(x + (dx * scale), start.Y, z + (dz * scale))]);
                var state = PlayerMovementSimulation.CreateInitialState(settings, world, start.X, start.Y, start.Z, 0f);
                for (uint tick = 1; tick <= RoomWalkTicks && state.PathProgress.NextWaypointIndex < path.Count; tick++)
                {
                    state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, world);
                    if (state.PositionY < lowest - RoomFloorTolerance
                        || state.PositionX < bounds.minimumX || state.PositionX > bounds.maximumX
                        || state.PositionZ < bounds.minimumZ || state.PositionZ > bounds.maximumZ)
                    {
                        failures.Add($"The walk {name} from column {column}, row {row} at ({start.X}, {start.Y}, {start.Z}) reached "
                            + $"({state.PositionX}, {state.PositionY}, {state.PositionZ}) on tick {tick}, below the lowest floor at {lowest} "
                            + $"or outside x {bounds.minimumX} to {bounds.maximumX} and z {bounds.minimumZ} to {bounds.maximumZ}.");
                        break;
                    }
                }
            }
        }

        Assert.True(walks > 0, $"{placeId} has no floor cell beside its rock.");
        Assert.True(failures.Count == 0, $"{failures.Count} of {walks} walks in {placeId} left it ({clock.ElapsedMilliseconds} ms):"
            + Environment.NewLine + string.Join(Environment.NewLine, failures.Take(20)));
    }

    private static RoomMapDocument LoadRoomMap(string worldId, string placeId)
    {
        var path = Path.Combine(ContentLayout.WorldDirectory(RepositoryPaths.Content, worldId), "rooms", placeId + ".json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var rows = root.GetProperty("rows").EnumerateArray().Select(row => row.GetString()!).ToArray();
        var levels = root.TryGetProperty("levels", out var levelRows)
            ? levelRows.EnumerateArray().Select(row => row.GetString()!).ToArray()
            : rows.Select(row => new string('0', row.Length)).ToArray();
        var openings = Marks(root, "openings")
            .ToDictionary(opening => opening.Mark, opening => opening.Element.GetProperty("piece").GetString()!);
        var others = Marks(root, "pieces").Concat(Marks(root, "drops")).Select(entry => entry.Mark).ToHashSet();
        return new RoomMapDocument(rows, levels, openings, others);
    }

    private static IEnumerable<(char Mark, JsonElement Element)> Marks(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var entries))
        {
            return [];
        }

        return entries.EnumerateArray()
            .Select(entry => (entry.GetProperty("mark").GetString()![0], entry.Clone()))
            .ToArray();
    }

    // A room map's rows from the north, the levels of its cells, its openings by mark and
    // piece, and the marks of its props and drops.
    private sealed record RoomMapDocument(string[] Rows, string[] Levels, Dictionary<char, string> Openings, HashSet<char> Others)
    {
        // The rock, a StairUp, a Frame, or a Shaft, or outside the map.
        public bool IsSolid(int column, int row)
        {
            if (row < 0 || row >= Rows.Length || column < 0 || column >= Rows[row].Length)
            {
                return true;
            }

            var mark = Rows[row][column];
            return mark == '#' || (Openings.TryGetValue(mark, out var piece) && piece != "StairDown");
        }

        public int Level(int column, int row)
        {
            var mark = Levels[row][column];
            return mark <= '9' ? mark - '0' : 10 + (mark - 'a');
        }

        // The floor cells beside the rock that a walk starts from: a plain floor, a ramp, or a
        // bridge, with a solid cell among its eight neighbors.
        public IEnumerable<(int Column, int Row)> StartCells()
        {
            for (var row = 0; row < Rows.Length; row++)
            {
                for (var column = 0; column < Rows[row].Length; column++)
                {
                    var mark = Rows[row][column];
                    if (IsSolid(column, row) || Openings.ContainsKey(mark) || Others.Contains(mark)
                        || mark == '~' || mark == '/' || mark == '\\')
                    {
                        continue;
                    }

                    var besideRock = false;
                    for (var dz = -1; dz <= 1 && !besideRock; dz++)
                    {
                        for (var dx = -1; dx <= 1 && !besideRock; dx++)
                        {
                            besideRock = IsSolid(column + dx, row + dz);
                        }
                    }

                    if (besideRock)
                    {
                        yield return (column, row);
                    }
                }
            }
        }

        // The lowest floor of the room: the lowest level of its open cells, a chasm's bottom, or
        // the bottom of a StairDown's well, above the World's ground height.
        public float LowestFloor(float groundHeight)
        {
            var lowest = float.MaxValue;
            for (var row = 0; row < Rows.Length; row++)
            {
                for (var column = 0; column < Rows[row].Length; column++)
                {
                    if (IsSolid(column, row))
                    {
                        continue;
                    }

                    var mark = Rows[row][column];
                    var floor = groundHeight + (Level(column, row) * RoomLevelHeight);
                    if (mark == '~')
                    {
                        floor -= RoomChasmDepth;
                    }
                    else if (Openings.TryGetValue(mark, out var piece) && piece == "StairDown")
                    {
                        floor -= RoomStairDownDepth;
                    }

                    lowest = Math.Min(lowest, floor);
                }
            }

            return lowest;
        }
    }
}
