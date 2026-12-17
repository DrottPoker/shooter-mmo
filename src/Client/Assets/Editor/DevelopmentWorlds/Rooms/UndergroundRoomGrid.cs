using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The four ways on a room's map. North is toward row 0, east toward the last column.
    internal enum UndergroundRoomDirection
    {
        North,
        East,
        South,
        West
    }

    internal enum UndergroundRoomCellKind
    {
        Rock,
        Floor,

        // A slope cell, n, e, s, or w: a stair piece or a ramp, by the kit.
        Stair,
        Prop,
        StairUp,
        StairDown,

        // A half cell, / or \, its wall on the diagonal.
        Half,

        // A chasm cell, ~: open, without a floor.
        Chasm,

        // A bridge cell, = or |, over a chasm, or over water when the water layer marks it.
        Bridge,

        // The cell of a Frame or a Shaft in the rock, which holds the piece's niche.
        Niche
    }

    // The four kinds of an opening, each named as its piece of the kit.
    internal enum UndergroundRoomOpeningKind
    {
        StairUp,
        StairDown,
        Frame,
        Shaft
    }

    // The halves of a half cell, each a triangle with two of the cell's edges, in the order of
    // their yaws: 45, 135, 225, and 315 degrees.
    internal enum UndergroundRoomHalf
    {
        NorthEast,
        SouthEast,
        SouthWest,
        NorthWest
    }

    // What lies on the edge between two cells.
    internal enum UndergroundRoomEdgeMark
    {
        None,
        Partition,
        Gateway
    }

    internal static class UndergroundRoomDirections
    {
        public static readonly UndergroundRoomDirection[] All =
        {
            UndergroundRoomDirection.North,
            UndergroundRoomDirection.East,
            UndergroundRoomDirection.South,
            UndergroundRoomDirection.West
        };

        private static readonly string[] Names = { "north", "east", "south", "west" };

        // The step on the map, in columns and rows.
        public static Vector2Int Step(UndergroundRoomDirection direction)
        {
            switch (direction)
            {
                case UndergroundRoomDirection.North:
                    return new Vector2Int(0, -1);
                case UndergroundRoomDirection.East:
                    return new Vector2Int(1, 0);
                case UndergroundRoomDirection.South:
                    return new Vector2Int(0, 1);
                default:
                    return new Vector2Int(-1, 0);
            }
        }

        // The unit step in room space, x east and y for z north.
        public static Vector2 Plan(UndergroundRoomDirection direction)
        {
            var step = Step(direction);
            return new Vector2(step.x, -step.y);
        }

        public static UndergroundRoomDirection Opposite(UndergroundRoomDirection direction)
        {
            return (UndergroundRoomDirection)(((int)direction + 2) % 4);
        }

        // The yaw that turns a piece's local +Z this way.
        public static int Yaw(UndergroundRoomDirection direction)
        {
            return (int)direction * 90;
        }

        public static string Name(UndergroundRoomDirection direction)
        {
            return Names[(int)direction];
        }

        public static bool TryParse(string name, out UndergroundRoomDirection direction)
        {
            for (var index = 0; index < Names.Length; index++)
            {
                if (string.Equals(name, Names[index], StringComparison.Ordinal))
                {
                    direction = (UndergroundRoomDirection)index;
                    return true;
                }
            }

            direction = UndergroundRoomDirection.North;
            return false;
        }

        // The direction of a stair cell's character, n, e, s, or w.
        public static bool TryParseStair(char character, out UndergroundRoomDirection direction)
        {
            for (var index = 0; index < Names.Length; index++)
            {
                if (character == Names[index][0])
                {
                    direction = (UndergroundRoomDirection)index;
                    return true;
                }
            }

            direction = UndergroundRoomDirection.North;
            return false;
        }

        // Whether two directions lie on one line, north and south or east and west.
        public static bool SameAxis(UndergroundRoomDirection first, UndergroundRoomDirection second)
        {
            return ((int)first & 1) == ((int)second & 1);
        }

        // The two directions across a direction's line, clockwise first.
        public static UndergroundRoomDirection[] Across(UndergroundRoomDirection direction)
        {
            return new[]
            {
                (UndergroundRoomDirection)(((int)direction + 1) % 4),
                (UndergroundRoomDirection)(((int)direction + 3) % 4)
            };
        }
    }

    internal static class UndergroundRoomHalves
    {
        // The two edges of the half, the directions across them.
        public static UndergroundRoomDirection[] Edges(UndergroundRoomHalf half)
        {
            return new[] { (UndergroundRoomDirection)(int)half, (UndergroundRoomDirection)(((int)half + 1) % 4) };
        }

        public static UndergroundRoomHalf Opposite(UndergroundRoomHalf half)
        {
            return (UndergroundRoomHalf)(((int)half + 2) % 4);
        }

        // The yaw that turns a diagonal wall's local +Z toward the half.
        public static int Yaw(UndergroundRoomHalf half)
        {
            return 45 + (int)half * 90;
        }

        public static bool HasEdge(UndergroundRoomHalf half, UndergroundRoomDirection direction)
        {
            var edges = Edges(half);
            return edges[0] == direction || edges[1] == direction;
        }
    }

    internal static class UndergroundRoomOpeningKinds
    {
        // The kit's piece of the opening, as the file names it.
        public static string Piece(UndergroundRoomOpeningKind kind)
        {
            return kind.ToString();
        }

        public static bool TryParse(string piece, out UndergroundRoomOpeningKind kind)
        {
            foreach (UndergroundRoomOpeningKind candidate in Enum.GetValues(typeof(UndergroundRoomOpeningKind)))
            {
                if (string.Equals(piece, Piece(candidate), StringComparison.Ordinal))
                {
                    kind = candidate;
                    return true;
                }
            }

            kind = UndergroundRoomOpeningKind.StairUp;
            return false;
        }

        // A StairUp and a StairDown stand in two cells, a Frame and a Shaft in one.
        public static int CellCount(UndergroundRoomOpeningKind kind)
        {
            return kind == UndergroundRoomOpeningKind.StairUp || kind == UndergroundRoomOpeningKind.StairDown ? 2 : 1;
        }

        // A StairUp, a Frame, and a Shaft lie in the rock behind the wall's line, their piece on
        // their entry edge.
        public static bool InWall(UndergroundRoomOpeningKind kind)
        {
            return kind != UndergroundRoomOpeningKind.StairDown;
        }
    }

    // An opening of a valid map: First its cell at its entry edge, for a StairUp and a StairDown
    // Second its other cell, and the entry cell across that edge.
    internal sealed class UndergroundRoomOpening
    {
        public UndergroundRoomOpening(
            string mark,
            UndergroundRoomOpeningKind kind,
            UndergroundRoomDirection toward,
            string transitionId,
            Vector2Int first)
        {
            Mark = mark;
            Kind = kind;
            Toward = toward;
            TransitionId = transitionId;
            First = first;
        }

        public string Mark { get; }

        public UndergroundRoomOpeningKind Kind { get; }

        public UndergroundRoomDirection Toward { get; }

        public string TransitionId { get; }

        public Vector2Int First { get; }

        // The second cell of a StairUp or a StairDown.
        public Vector2Int Second
        {
            get { return First + UndergroundRoomDirections.Step(Toward); }
        }

        public Vector2Int Entry
        {
            get { return First - UndergroundRoomDirections.Step(Toward); }
        }

        public bool Holds(Vector2Int cell)
        {
            return cell == First || UndergroundRoomOpeningKinds.CellCount(Kind) == 2 && cell == Second;
        }
    }

    // The cells of a map whose file has the right shape, characters, and marks, as
    // UndergroundRoomMap.Validate checks them first. A cell outside the map is rock.
    internal sealed class UndergroundRoomGrid
    {
        private readonly UndergroundRoomCellKind[,] kinds;
        private readonly int[,] levels;

        // A slope cell's direction, and a bridge cell's: North for |, East for =.
        private readonly UndergroundRoomDirection[,] directions;

        // The half of a half cell that holds its north edge: NorthWest for /, NorthEast for \.
        private readonly UndergroundRoomHalf[,] northHalves;

        // The index of a prop's entry in the document's pieces, or of an opening in Openings.
        private readonly int[,] declarations;
        private readonly UndergroundRoomEdgeMark[,] westMarks;
        private readonly UndergroundRoomEdgeMark[,] southMarks;

        // The index of the cell's body in WaterBodies, or -1.
        private readonly int[,] water;

        public UndergroundRoomGrid(
            UndergroundRoomKit kit,
            UndergroundRoomCellKind[,] kinds,
            int[,] levels,
            UndergroundRoomDirection[,] directions,
            UndergroundRoomHalf[,] northHalves,
            int[,] declarations,
            UndergroundRoomEdgeMark[,] westMarks,
            UndergroundRoomEdgeMark[,] southMarks,
            IReadOnlyList<UndergroundRoomOpening> openings,
            int[,] water,
            IReadOnlyList<UndergroundRoomWaterBody> waterBodies,
            IReadOnlyList<UndergroundRoomWaterWall> waterWalls)
        {
            Kit = kit;
            this.kinds = kinds;
            this.levels = levels;
            this.directions = directions;
            this.northHalves = northHalves;
            this.declarations = declarations;
            this.westMarks = westMarks;
            this.southMarks = southMarks;
            Openings = openings;
            this.water = water;
            WaterBodies = waterBodies;
            WaterWalls = waterWalls;
        }

        public UndergroundRoomKit Kit { get; }

        // The bodies of water the map declares, in the order of waterBodies.
        public IReadOnlyList<UndergroundRoomWaterBody> WaterBodies { get; }

        // The water walls the map declares, in the order of waterWalls.
        public IReadOnlyList<UndergroundRoomWaterWall> WaterWalls { get; }

        public int Columns
        {
            get { return kinds.GetLength(0); }
        }

        public int Rows
        {
            get { return kinds.GetLength(1); }
        }

        public IReadOnlyList<UndergroundRoomOpening> Openings { get; }

        public bool Contains(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < Columns && cell.y >= 0 && cell.y < Rows;
        }

        public UndergroundRoomCellKind Kind(Vector2Int cell)
        {
            return Contains(cell) ? kinds[cell.x, cell.y] : UndergroundRoomCellKind.Rock;
        }

        // Rock, a cell of a StairUp, the cell of a Frame or a Shaft, or outside the map.
        public bool IsSolid(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.Rock || kind == UndergroundRoomCellKind.StairUp
                || kind == UndergroundRoomCellKind.Niche;
        }

        public bool IsOpen(Vector2Int cell)
        {
            return !IsSolid(cell);
        }

        // A cell of floor, with or without a piece on it.
        public bool IsFlat(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.Floor || kind == UndergroundRoomCellKind.Prop;
        }

        // The cell's level; a stair cell's low end.
        public int Level(Vector2Int cell)
        {
            return Contains(cell) ? levels[cell.x, cell.y] : 0;
        }

        // The way a slope cell rises.
        public UndergroundRoomDirection StairDirection(Vector2Int cell)
        {
            return directions[cell.x, cell.y];
        }

        // A slope cell's rise in levels, to the cell at its high end.
        public int Rise(Vector2Int cell)
        {
            return Level(cell + UndergroundRoomDirections.Step(StairDirection(cell))) - Level(cell);
        }

        // The way a bridge cell is crossed: North for |, East for =.
        public UndergroundRoomDirection BridgeDirection(Vector2Int cell)
        {
            return directions[cell.x, cell.y];
        }

        // Resolve simple L-shaped bends into the same half cells as / and \. Only the derived
        // grid changes. A half already placed by the author or by this pass protects its edges.
        public void RoundCaveCorners(string[] rows)
        {
            for (var y = 1; y < Rows - 1; y++)
            {
                for (var x = 1; x < Columns - 1; x++)
                {
                    var cell = new Vector2Int(x, y);
                    var rock = Kind(cell) == UndergroundRoomCellKind.Rock;
                    if (!rock && !Plain(cell))
                    {
                        continue;
                    }

                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        var a = UndergroundRoomDirections.Step(direction);
                        var b = new Vector2Int(-a.y, a.x);
                        if (!Plain(cell + a) || !Plain(cell + b) || !Plain(cell + a + b)
                            || !Rock(cell - a) || !Rock(cell - b) || !Rock(cell - a - b))
                        {
                            continue;
                        }

                        var level = Level(cell + a);
                        if (level != Level(cell + b) || level != Level(cell + a + b))
                        {
                            continue;
                        }

                        // Keep enough rock behind the bevel for camera rays from a lower floor.
                        // Leave a cell of clearance beside ramps.
                        if (rock)
                        {
                            if (!ThickEnough(cell, a) || !ThickEnough(cell, b))
                            {
                                continue;
                            }
                        }
                        // Trim a floor corner only on the approach to a wide bend.
                        else if (Level(cell) != level || !Plain(cell + 2 * a) || !Plain(cell + 2 * b)
                            || !Rock(cell + a - b) || !Rock(cell + b - a))
                        {
                            continue;
                        }

                        kinds[x, y] = UndergroundRoomCellKind.Half;
                        levels[x, y] = level;
                        northHalves[x, y] = direction == UndergroundRoomDirection.North || direction == UndergroundRoomDirection.South
                            ? UndergroundRoomHalf.NorthEast : UndergroundRoomHalf.NorthWest;
                        break;
                    }
                }
            }

            bool Plain(Vector2Int p) => Kind(p) == UndergroundRoomCellKind.Floor && rows[p.y][p.x] == '.' && !IsWater(p);
            bool Rock(Vector2Int p) => Kind(p) == UndergroundRoomCellKind.Rock;
            bool ThickEnough(Vector2Int p, Vector2Int step) =>
                Rock(p - 2 * step) && Rock(p - 3 * step) && !IsRamp(p + 2 * step);
        }

        // The two halves of a half cell, the one that holds its north edge first.
        public UndergroundRoomHalf[] Halves(Vector2Int cell)
        {
            var north = northHalves[cell.x, cell.y];
            return new[] { north, UndergroundRoomHalves.Opposite(north) };
        }

        // Whether a half cell's half is open: the cells across both its edges are flat cells at the
        // half cell's level.
        public bool IsHalfOpen(Vector2Int cell, UndergroundRoomHalf half)
        {
            foreach (var edge in UndergroundRoomHalves.Edges(half))
            {
                var neighbor = cell + UndergroundRoomDirections.Step(edge);
                if (!IsFlat(neighbor) || Level(neighbor) != Level(cell))
                {
                    return false;
                }
            }

            return true;
        }

        // The open half of a half cell of a valid map.
        public UndergroundRoomHalf OpenHalf(Vector2Int cell)
        {
            var halves = Halves(cell);
            return IsHalfOpen(cell, halves[0]) ? halves[0] : halves[1];
        }

        // The index of the cell's entry in the document's pieces.
        public int PieceDeclaration(Vector2Int cell)
        {
            return declarations[cell.x, cell.y];
        }

        // The opening that the cell is a cell of, or null.
        public UndergroundRoomOpening Opening(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.StairUp || kind == UndergroundRoomCellKind.StairDown
                || kind == UndergroundRoomCellKind.Niche
                ? Openings[declarations[cell.x, cell.y]]
                : null;
        }

        // Whether the stair cell's low end or high end is the neighbor.
        public bool IsStairEnd(Vector2Int stair, Vector2Int neighbor)
        {
            var step = UndergroundRoomDirections.Step(StairDirection(stair));
            return neighbor == stair - step || neighbor == stair + step;
        }

        public UndergroundRoomEdgeMark WestMark(Vector2Int cell)
        {
            return Contains(cell) ? westMarks[cell.x, cell.y] : UndergroundRoomEdgeMark.None;
        }

        public UndergroundRoomEdgeMark SouthMark(Vector2Int cell)
        {
            return Contains(cell) ? southMarks[cell.x, cell.y] : UndergroundRoomEdgeMark.None;
        }

        // What lies on the edge between the cell and its neighbor in the direction.
        public UndergroundRoomEdgeMark EdgeMark(Vector2Int cell, UndergroundRoomDirection direction)
        {
            switch (direction)
            {
                case UndergroundRoomDirection.North:
                    return SouthMark(cell + UndergroundRoomDirections.Step(direction));
                case UndergroundRoomDirection.East:
                    return WestMark(cell + UndergroundRoomDirections.Step(direction));
                case UndergroundRoomDirection.South:
                    return SouthMark(cell);
                default:
                    return WestMark(cell);
            }
        }

        // The levels of the cell's floor along its edge in the direction, at the edge's western
        // or southern end first. A slope cell is at its level along its low edge and at its
        // level plus its rise along its high edge; along a side a ramp rises from its low end
        // to its high end, and a stair piece, which brings its own sides, is at its level.
        public void EdgeLevels(Vector2Int cell, UndergroundRoomDirection direction, out int start, out int end)
        {
            var level = Level(cell);
            start = end = level;
            if (Kind(cell) != UndergroundRoomCellKind.Stair)
            {
                return;
            }

            var rises = StairDirection(cell);
            var rise = Rise(cell);
            if (direction == rises)
            {
                start = end = level + rise;
            }
            else if (direction != UndergroundRoomDirections.Opposite(rises) && Kit.HasRamps)
            {
                var lowFirst = rises == UndergroundRoomDirection.North || rises == UndergroundRoomDirection.East;
                start = lowFirst ? level : level + rise;
                end = lowFirst ? level + rise : level;
            }
        }

        // The index of the cell's body of water in WaterBodies, or -1 for a dry cell.
        public int WaterBody(Vector2Int cell)
        {
            return Contains(cell) ? water[cell.x, cell.y] : -1;
        }

        public bool IsWater(Vector2Int cell)
        {
            return WaterBody(cell) >= 0;
        }

        // The water wall that stands on the edge between the rock cell and the open cell, or null.
        public UndergroundRoomWaterWall WaterWallOn(Vector2Int rock, Vector2Int open)
        {
            foreach (var wall in WaterWalls)
            {
                if (wall.Stands(rock, open))
                {
                    return wall;
                }
            }

            return null;
        }

        // A ramp cell: a slope cell of a kit whose slopes are ramps.
        public bool IsRamp(Vector2Int cell)
        {
            return Kit.HasRamps && Kind(cell) == UndergroundRoomCellKind.Stair;
        }

        // A bridge cell over water: a bridge cell that the water layer marks as a cell of a body.
        public bool IsWaterBridge(Vector2Int cell)
        {
            return Kind(cell) == UndergroundRoomCellKind.Bridge && IsWater(cell);
        }

        // The level of the floor below the water: for a bridge cell over water its bed, which
        // lies at the level of the cells beside it, and for any other cell its own level.
        public int BedLevel(Vector2Int cell)
        {
            if (!IsWaterBridge(cell))
            {
                return Level(cell);
            }

            return Level(cell + UndergroundRoomDirections.Step(UndergroundRoomDirections.Across(BridgeDirection(cell))[0]));
        }

        // The levels of the floor below the water along the cell's edge in the direction, as
        // EdgeLevels gives them, but the bed's for a bridge cell over water.
        public void BedEdgeLevels(Vector2Int cell, UndergroundRoomDirection direction, out int start, out int end)
        {
            if (IsWaterBridge(cell))
            {
                start = end = BedLevel(cell);
                return;
            }

            EdgeLevels(cell, direction, out start, out end);
        }
    }
}
