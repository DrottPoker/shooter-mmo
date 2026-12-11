using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    internal enum UndergroundRoomPieceKind
    {
        Wall,
        Partition,
        Post,
        Arch,
        GateLeaf,
        Stair,
        Prop,
        StairUp,
        StairDown,
        Frame,
        Shaft,
        Curb,
        Bridge,

        // A copy of a wall or a post that lines a chasm below the floor, or the rock below a wall
        // beside water down to the bed, which the cut of the lined wall hides too: a post's
        // lining ends the lining of a wall that the post joins.
        Lining
    }

    // A piece of the kit set in the room, in room space: x east, z north, y up from the World's
    // ground height, with the origin at the map's south-west corner. Its yaw turns its local +Z,
    // the kit's north, toward +X.
    internal sealed class UndergroundRoomPiece
    {
        public UndergroundRoomPiece(
            string name,
            UndergroundRoomPieceKind kind,
            Vector3 position,
            int yawDegrees,
            Vector2Int cell,
            IReadOnlyList<int> joins = null,
            string transitionId = "",
            float slope = 0f,
            int linedPiece = -1)
        {
            Name = name;
            Kind = kind;
            Position = position;
            YawDegrees = yawDegrees;
            Cell = cell;
            Joins = joins ?? Array.Empty<int>();
            TransitionId = transitionId ?? string.Empty;
            Slope = slope;
            LinedPiece = linedPiece;
        }

        // The name of the kit's root, such as Wall or WallB.
        public string Name { get; }

        public UndergroundRoomPieceKind Kind { get; }

        // The middle of the piece's length, for a sloped wall at the middle of its two end heights.
        public Vector3 Position { get; }

        // How far the piece's local +X end stands above its local -X end, in meters: a wall beside
        // a ramp follows the ramp. 0 for every other piece.
        public float Slope { get; }

        // A multiple of 90 degrees, or of 45 for a diagonal wall.
        public int YawDegrees { get; }

        // The cell of the map the piece comes from, for messages.
        public Vector2Int Cell { get; }

        // For a post or an arch, the indices of the pieces whose cut also cuts it.
        public IReadOnlyList<int> Joins { get; }

        // For a StairUp, a StairDown, a Frame, or a Shaft, the transition it is an end of.
        public string TransitionId { get; }

        // For a lining, the index of the wall whose lining it is or ends, whose cut hides it
        // too: the wall itself, or for a post's lining the first lined wall the post joins; -1
        // for every other piece.
        public int LinedPiece { get; }
    }

    // A cell and its level: a flat cell, where the builder draws the floor, or a chasm or bridge
    // cell, which the builder closes from below.
    internal readonly struct UndergroundRoomFloorCell
    {
        public UndergroundRoomFloorCell(Vector2Int cell, int level)
        {
            Cell = cell;
            Level = level;
        }

        public Vector2Int Cell { get; }

        public int Level { get; }
    }

    // A ramp's cell: its floor rises Rise levels from Level toward Direction.
    internal readonly struct UndergroundRoomSlopeCell
    {
        public UndergroundRoomSlopeCell(Vector2Int cell, int level, int rise, UndergroundRoomDirection direction)
        {
            Cell = cell;
            Level = level;
            Rise = rise;
            Direction = direction;
        }

        public Vector2Int Cell { get; }

        public int Level { get; }

        public int Rise { get; }

        public UndergroundRoomDirection Direction { get; }
    }

    // A half cell: its floor is the open half, at its level.
    internal readonly struct UndergroundRoomHalfCell
    {
        public UndergroundRoomHalfCell(Vector2Int cell, int level, UndergroundRoomHalf openHalf)
        {
            Cell = cell;
            Level = level;
            OpenHalf = openHalf;
        }

        public Vector2Int Cell { get; }

        public int Level { get; }

        public UndergroundRoomHalf OpenHalf { get; }
    }

    // An upright face along a line of the grid, in room space: its end points and its horizontal
    // unit normal in plan (x east, y for z north), and its bottom and top heights at each end.
    internal readonly struct UndergroundRoomFace
    {
        public UndergroundRoomFace(
            Vector2 start,
            Vector2 end,
            Vector2 normal,
            float startBottom,
            float startTop,
            float endBottom,
            float endTop)
        {
            Start = start;
            End = end;
            Normal = normal;
            StartBottom = startBottom;
            StartTop = startTop;
            EndBottom = endBottom;
            EndTop = endTop;
        }

        public Vector2 Start { get; }

        public Vector2 End { get; }

        public Vector2 Normal { get; }

        public float StartBottom { get; }

        public float StartTop { get; }

        public float EndBottom { get; }

        public float EndTop { get; }
    }

    // A box that closes the rock above a piece on the room's edge for walking, in room space: from
    // the top of the piece's collider up to the room's containment height, along the piece's
    // length and as deep as the kit's wall behind its line, turned with the piece. The builder
    // makes it a MovementBarrier, which stops walking and nothing else.
    internal readonly struct UndergroundRoomBarrier
    {
        public UndergroundRoomBarrier(int piece, Vector3 center, Vector3 size, int yawDegrees)
        {
            Piece = piece;
            Center = center;
            Size = size;
            YawDegrees = yawDegrees;
        }

        // The index of the wall, diagonal wall, Frame, or Shaft below it.
        public int Piece { get; }

        public Vector3 Center { get; }

        // Along the piece's own axes: its length, its height, and its depth behind the line.
        public Vector3 Size { get; }

        public int YawDegrees { get; }
    }

    // What a valid room map builds: every piece of the kit where it stands, the floor, the faces
    // between levels and under raised walls, the room's footprint, and its water. Underground Room Maps in
    // content/README.md describes the rules; it is plain data, the scene builder sets it.
    internal sealed class UndergroundRoomLayout
    {
        // How far a lining stands below the wall it copies, or below the lining above it: the
        // wall's top lies 2.3 m to 2.7 m up (TOP in cave_kit.py), so the copy's top hides in the
        // base of the piece above it.
        public const float ChasmLiningDrop = 2.3f;

        // Within this, in meters, a lining's foot reaches the bed.
        private const float LiningTolerance = 0.001f;

        // Within this, in meters, a piece's collider reaches the containment height.
        private const float BarrierTolerance = 0.001f;

        private UndergroundRoomLayout(
            IReadOnlyList<UndergroundRoomPiece> pieces,
            IReadOnlyList<UndergroundRoomFloorCell> floor,
            IReadOnlyList<UndergroundRoomSlopeCell> slopes,
            IReadOnlyList<UndergroundRoomHalfCell> halfFloors,
            IReadOnlyList<UndergroundRoomFloorCell> chasms,
            IReadOnlyList<UndergroundRoomFace> ledges,
            IReadOnlyList<UndergroundRoomFace> foundations,
            IReadOnlyList<UndergroundRoomFace> margins,
            Vector2[] footprint,
            float containmentHeight,
            IReadOnlyList<UndergroundRoomBarrier> barriers,
            UndergroundRoomWater water)
        {
            Pieces = pieces;
            Floor = floor;
            Slopes = slopes;
            HalfFloors = halfFloors;
            Chasms = chasms;
            Ledges = ledges;
            Foundations = foundations;
            Margins = margins;
            Footprint = footprint;
            ContainmentHeight = containmentHeight;
            Barriers = barriers;
            Water = water;
        }

        public IReadOnlyList<UndergroundRoomPiece> Pieces { get; }

        // The flat cells, and the bed below every bridge over water, at its level.
        public IReadOnlyList<UndergroundRoomFloorCell> Floor { get; }

        // Every slope cell of a kit whose slopes are ramps; none for a kit with stair pieces.
        public IReadOnlyList<UndergroundRoomSlopeCell> Slopes { get; }

        public IReadOnlyList<UndergroundRoomHalfCell> HalfFloors { get; }

        // Every chasm cell and every bridge cell over a chasm.
        public IReadOnlyList<UndergroundRoomFloorCell> Chasms { get; }

        // The upright faces between two open cells whose floors differ along their edge, each facing
        // the lower cell.
        public IReadOnlyList<UndergroundRoomFace> Ledges { get; }

        // The faces under every wall above the room's lowest base, from that base up to the wall,
        // or for a wall on a chasm's edge or beside water up to its lowest lining's foot, each
        // facing out of the room.
        public IReadOnlyList<UndergroundRoomFace> Foundations { get; }

        // For a kit with a floor margin, every stretch of floor that reaches in under a wall: its
        // normal into the rock, and its bottom and top both the floor's height at each end.
        public IReadOnlyList<UndergroundRoomFace> Margins { get; }

        // The room's area seen from above, as triangles in plan, three points each, x and z: every
        // open cell grown by the wall thickness, every StairUp grown to both sides of its flight,
        // and the cell of every Frame and Shaft.
        public Vector2[] Footprint { get; }

        // The height up to which the rock around the room is closed for walking: the room's
        // highest floor, a ramp's high end included, plus the kit's wall height, the top of the
        // highest wall the room can have.
        public float ContainmentHeight { get; }

        // A barrier above every wall, diagonal wall, Frame, and Shaft whose collider ends below
        // the containment height, so no walk leaves the room over it; none in a room whose walls
        // all reach that height. A StairUp gets none, since its flight rises behind its edge.
        public IReadOnlyList<UndergroundRoomBarrier> Barriers { get; }

        // The surfaces of the room's bodies of water and its waterfalls.
        public UndergroundRoomWater Water { get; }

        public static UndergroundRoomLayout Create(UndergroundRoomMap map)
        {
            if (map == null)
            {
                throw new ArgumentNullException(nameof(map));
            }

            var errors = map.Validate();
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    "An invalid room map has no layout:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
            }

            return new Builder(map, map.CreateGrid()).Build();
        }

        // A cell's south-west corner in room space, x and z.
        public static Vector2 CellCorner(Vector2Int cell, int rowCount)
        {
            return new Vector2(cell.x * UndergroundRoomMap.CellSize, (rowCount - 1 - cell.y) * UndergroundRoomMap.CellSize);
        }

        public static Vector2 CellCenter(Vector2Int cell, int rowCount)
        {
            return CellCorner(cell, rowCount) + Vector2.one * (UndergroundRoomMap.CellSize * 0.5f);
        }

        // A piece's height at a level.
        public static float Height(int level)
        {
            return level * UndergroundRoomMap.LevelHeight;
        }

        // A point of a piece's frame in room space, for a yaw of 0, 90, 180, or 270 degrees.
        public static Vector3 Turn(Vector3 point, int yawDegrees)
        {
            switch (((yawDegrees / 90) % 4 + 4) % 4)
            {
                case 1:
                    return new Vector3(point.z, point.y, -point.x);
                case 2:
                    return new Vector3(-point.x, point.y, -point.z);
                case 3:
                    return new Vector3(-point.z, point.y, point.x);
                default:
                    return point;
            }
        }

        // The unit direction in plan, x east and y for z north, of a piece's local +Z at a yaw.
        public static Vector2 Forward(int yawDegrees)
        {
            if (yawDegrees % 90 == 0)
            {
                var turned = Turn(Vector3.forward, yawDegrees);
                return new Vector2(turned.x, turned.z);
            }

            var radians = yawDegrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
        }

        // Where a post stands in plan at a corner of the grid, given the distinct unit normals that
        // point from the lines of the walls that end there into their rock: at the corner without
        // one, half the thickness into the rock with one, and with two where the middle lines of
        // the two walls meet. A valid map gives no more than two, and never two nearly opposite.
        public static Vector2 PostPlace(Vector2 corner, IReadOnlyList<Vector2> normals, float thickness)
        {
            var distinct = new List<Vector2>();
            foreach (var normal in normals)
            {
                if (!distinct.Exists(known => Vector2.Dot(known, normal) > 0.999f))
                {
                    distinct.Add(normal);
                }
            }

            var half = thickness * 0.5f;
            switch (distinct.Count)
            {
                case 0:
                    return corner;
                case 1:
                    return corner + (half * distinct[0]);
                case 2:
                    var denominator = 1f + Vector2.Dot(distinct[0], distinct[1]);
                    if (denominator < 0.1f)
                    {
                        throw new InvalidOperationException("The walls at the corner " + corner + " face each other.");
                    }

                    return corner + (half * (distinct[0] + distinct[1]) / denominator);
                default:
                    throw new InvalidOperationException("More than two walls of different ways end at the corner " + corner + ".");
            }
        }

        private sealed class Builder
        {
            private static readonly string[] PartitionVariants = { "Partition", "PartitionB" };

            private readonly UndergroundRoomMap map;
            private readonly UndergroundRoomGrid grid;
            private readonly UndergroundRoomKit kit;
            private readonly List<UndergroundRoomPiece> pieces = new List<UndergroundRoomPiece>();
            private readonly List<UndergroundRoomFace> foundations = new List<UndergroundRoomFace>();
            private readonly List<UndergroundRoomFace> margins = new List<UndergroundRoomFace>();

            // The wall, partition, arch, StairUp, Frame, or Shaft on each edge of the grid, by piece
            // index, or -1: the west edges of the cells, one more column than the map, and the north
            // edges, one more row.
            private readonly int[,] westEdges;
            private readonly int[,] northEdges;

            // The diagonal wall of each half cell, by piece index, or -1.
            private readonly int[,] diagonals;

            // The levels at both ends of every piece on an edge and of every diagonal wall, by piece
            // index, the western or southern end first; they differ only for a wall beside a ramp.
            private readonly Dictionary<int, (int Start, int End)> pieceLevels = new Dictionary<int, (int Start, int End)>();

            // The walls on a chasm's edge and beside water, which have linings, by piece index, and
            // the height of the foot of the lowest of their linings.
            private readonly Dictionary<int, float> linedWalls = new Dictionary<int, float>();
            private readonly List<int> arches = new List<int>();
            private readonly int lowestBase;

            public Builder(UndergroundRoomMap map, UndergroundRoomGrid grid)
            {
                this.map = map;
                this.grid = grid;
                kit = grid.Kit;
                westEdges = Filled(grid.Columns + 1, grid.Rows);
                northEdges = Filled(grid.Columns, grid.Rows + 1);
                diagonals = Filled(grid.Columns, grid.Rows);
                lowestBase = int.MaxValue;
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.IsOpen(cell))
                        {
                            lowestBase = Math.Min(lowestBase, grid.Level(cell));
                        }
                    }
                }
            }

            public UndergroundRoomLayout Build()
            {
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column <= grid.Columns; column++)
                    {
                        PlaceEdge(new Vector2Int(column - 1, row), UndergroundRoomDirection.East);
                    }
                }

                for (var row = 0; row <= grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        PlaceEdge(new Vector2Int(column, row - 1), UndergroundRoomDirection.South);
                    }
                }

                PlaceDiagonals();
                PlaceBridges();
                JoinArches();
                PlaceStairsDown();
                PlacePosts();
                PlaceCells();
                var containment = ContainmentHeight();
                return new UndergroundRoomLayout(
                    pieces, Floor(), Slopes(), HalfFloors(), Chasms(), Ledges(), foundations, margins, Footprint(),
                    containment, Barriers(containment), UndergroundRoomWater.Create(grid));
            }

            // The top of the highest wall the room can have: its highest floor, a ramp's or a
            // stair's high end included, plus the kit's wall height.
            private float ContainmentHeight()
            {
                var highest = int.MinValue;
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.IsOpen(cell))
                        {
                            var rise = grid.Kind(cell) == UndergroundRoomCellKind.Stair ? Math.Max(0, grid.Rise(cell)) : 0;
                            highest = Math.Max(highest, grid.Level(cell) + rise);
                        }
                    }
                }

                return Height(highest) + kit.WallHeight;
            }

            // A barrier above every wall, diagonal wall, Frame, and Shaft whose collider ends below
            // the containment height. A leaning wall's collider reaches its high end's top all
            // along, as the builder leans it.
            private List<UndergroundRoomBarrier> Barriers(float containment)
            {
                var barriers = new List<UndergroundRoomBarrier>();
                for (var index = 0; index < pieces.Count; index++)
                {
                    var piece = pieces[index];
                    if (piece.Kind != UndergroundRoomPieceKind.Wall
                        && piece.Kind != UndergroundRoomPieceKind.Frame
                        && piece.Kind != UndergroundRoomPieceKind.Shaft)
                    {
                        continue;
                    }

                    var top = piece.Position.y + (Mathf.Abs(piece.Slope) * 0.5f) + kit.WallHeight;
                    if (containment - top <= BarrierTolerance)
                    {
                        continue;
                    }

                    // A diagonal wall crosses its cell from corner to corner.
                    var length = piece.YawDegrees % 90 == 0
                        ? UndergroundRoomMap.CellSize
                        : UndergroundRoomMap.CellSize * Mathf.Sqrt(2f);
                    var depth = kit.WallThickness;
                    var behind = Quaternion.Euler(0f, piece.YawDegrees, 0f) * new Vector3(0f, 0f, -depth * 0.5f);
                    var center = new Vector3(piece.Position.x, (top + containment) * 0.5f, piece.Position.z) + behind;
                    barriers.Add(new UndergroundRoomBarrier(index, center, new Vector3(length, containment - top, depth), piece.YawDegrees));
                }

                return barriers;
            }

            // The edge between the cell and its neighbor to the east or to the south.
            private void PlaceEdge(Vector2Int cell, UndergroundRoomDirection direction)
            {
                var neighbor = cell + UndergroundRoomDirections.Step(direction);
                var cellSolid = grid.IsSolid(cell);
                var neighborSolid = grid.IsSolid(neighbor);
                if (cellSolid && neighborSolid)
                {
                    return;
                }

                var middle = EdgeMiddle(cell, direction);
                if (cellSolid || neighborSolid)
                {
                    PlaceSolidEdge(cell, direction, cellSolid ? neighbor : cell, cellSolid ? cell : neighbor, middle);
                    return;
                }

                var cellChasm = grid.Kind(cell) == UndergroundRoomCellKind.Chasm;
                var neighborChasm = grid.Kind(neighbor) == UndergroundRoomCellKind.Chasm;
                if (cellChasm || neighborChasm)
                {
                    // A curb on the edge of a floor toward a chasm, facing the floor.
                    var floor = cellChasm ? neighbor : cell;
                    if (cellChasm != neighborChasm && grid.IsFlat(floor))
                    {
                        AddCurb(floor, cellChasm ? direction : UndergroundRoomDirections.Opposite(direction), middle);
                    }

                    return;
                }

                // A dry floor beside water deep enough to block a walker has the same curb, so a
                // straight walk stops at the bank as it does at a chasm's rim.
                if (UndergroundRoomWater.NeedsCurb(grid, cell, direction))
                {
                    AddCurb(cell, UndergroundRoomDirections.Opposite(direction), middle);
                    return;
                }

                if (UndergroundRoomWater.NeedsCurb(grid, neighbor, UndergroundRoomDirections.Opposite(direction)))
                {
                    AddCurb(neighbor, direction, middle);
                    return;
                }

                var mark = grid.EdgeMark(cell, direction);
                if (mark == UndergroundRoomEdgeMark.None)
                {
                    return;
                }

                // A partition's mark belongs to the cell east of its edge or north of it, and the
                // piece's +Z points into that cell.
                var marked = direction == UndergroundRoomDirection.East ? neighbor : cell;
                var partitionYaw = UndergroundRoomDirections.Yaw(
                    direction == UndergroundRoomDirection.East ? UndergroundRoomDirection.East : UndergroundRoomDirection.North);
                var partitionLevel = grid.Level(marked);
                var partitionPosition = new Vector3(middle.x, Height(partitionLevel), middle.y);
                if (mark == UndergroundRoomEdgeMark.Partition)
                {
                    Record(cell, direction, partitionLevel, Add(new UndergroundRoomPiece(
                        Variant(PartitionVariants, partitionPosition, partitionYaw),
                        UndergroundRoomPieceKind.Partition,
                        partitionPosition,
                        partitionYaw,
                        marked)));
                    return;
                }

                var arch = Add(new UndergroundRoomPiece(
                    "Arch", UndergroundRoomPieceKind.Arch, partitionPosition, partitionYaw, marked));
                Record(cell, direction, partitionLevel, arch);
                arches.Add(arch);
                foreach (var hinge in new[] { UndergroundRoomMap.FirstGateLeafPoint, UndergroundRoomMap.SecondGateLeafPoint })
                {
                    Add(new UndergroundRoomPiece(
                        "GateLeaf",
                        UndergroundRoomPieceKind.GateLeaf,
                        partitionPosition + Turn(hinge, partitionYaw),
                        partitionYaw,
                        marked));
                }
            }

            // The edge between an open cell and a solid one: a wall, or the piece of an opening in
            // the wall on its entry edge.
            private void PlaceSolidEdge(Vector2Int cell, UndergroundRoomDirection direction, Vector2Int open, Vector2Int rock, Vector2 middle)
            {
                var inward = open == cell ? UndergroundRoomDirections.Opposite(direction) : direction;
                var outward = UndergroundRoomDirections.Plan(UndergroundRoomDirections.Opposite(inward));
                var level = grid.Level(open);
                var yaw = UndergroundRoomDirections.Yaw(inward);
                var position = new Vector3(middle.x, Height(level), middle.y);
                EdgeEnds(cell, direction, out var start, out var end);
                var opening = grid.Opening(rock);
                if (opening != null)
                {
                    // Only the entry edge of a StairUp, a Frame, or a Shaft holds a piece: its own.
                    if (rock == opening.First && open == opening.Entry)
                    {
                        var kind = PieceKind(opening.Kind);
                        Record(cell, direction, level, Add(new UndergroundRoomPiece(
                            UndergroundRoomOpeningKinds.Piece(opening.Kind),
                            kind,
                            position,
                            yaw,
                            opening.First,
                            transitionId: opening.TransitionId)));
                        if (kind != UndergroundRoomPieceKind.StairUp)
                        {
                            AddFoundation(start, end, outward, level);
                            AddOpeningMargins(start, end, outward, level);
                        }
                    }

                    return;
                }

                var openKind = grid.Kind(open);
                if (openKind == UndergroundRoomCellKind.Half || openKind == UndergroundRoomCellKind.Bridge)
                {
                    return;
                }

                // Beside a ramp the wall follows the floor along its edge: at the mean of the
                // edge's two heights, leaning by their difference along its local X.
                var startLevel = level;
                var endLevel = level;
                var slope = 0f;
                if (kit.HasRamps && openKind == UndergroundRoomCellKind.Stair)
                {
                    EdgeLevels(open, UndergroundRoomDirections.Opposite(inward), out startLevel, out endLevel);
                    var alongX = Turn(Vector3.right, yaw);
                    var startToEnd = end - start;
                    var sign = Mathf.Sign((alongX.x * startToEnd.x) + (alongX.z * startToEnd.y));
                    slope = sign * (Height(endLevel) - Height(startLevel));
                    position.y = (Height(startLevel) + Height(endLevel)) * 0.5f;
                }

                // Beside water the wall stands at the water's bank level, so its top lies as high
                // as beside a dry floor on the bank, and copies of it line the rock below down to
                // the bed, as on a chasm's edge. A ramp whose edge rises above the bank level keeps
                // its leaning wall.
                var bed = int.MaxValue;
                if (grid.IsWater(open))
                {
                    var bank = UndergroundRoomWater.BankLevel(grid, open);
                    if (Math.Max(startLevel, endLevel) <= bank)
                    {
                        bed = Math.Min(startLevel, endLevel);
                        startLevel = endLevel = bank;
                        slope = 0f;
                        position.y = Height(bank);
                    }
                }

                // A water wall's edge holds the kit's Spout or Outlet of the wall variant in its
                // place, at the bank level as any wall beside water; its linings are the variant.
                var variant = Variant(kit.WallVariants, position, yaw);
                var waterWall = grid.WaterWallOn(rock, open);
                var wall = Add(new UndergroundRoomPiece(
                    waterWall != null ? kit.WaterWallPiece(waterWall.Kind, variant) : variant,
                    UndergroundRoomPieceKind.Wall,
                    position,
                    yaw,
                    open,
                    slope: slope));
                Record(cell, direction, startLevel, endLevel, wall);
                if (openKind == UndergroundRoomCellKind.Chasm)
                {
                    // The lining closes the wall's edge down into the chasm; below its foot the
                    // black reaches down to the lowest base, so the cut that hides both leaves
                    // no view in under the chasm.
                    AddLinings(wall, open, 1, variant);
                    AddFoundationUpTo(start, end, outward, Height(level) - ChasmLiningDrop);
                    return;
                }

                if (bed != int.MaxValue)
                {
                    // The black below the lowest lining's foot; the bed's margin reaches in under
                    // the linings.
                    var linings = LiningCount(Height(startLevel) - Height(bed));
                    AddLinings(wall, open, linings, variant);
                    AddFoundationUpTo(start, end, outward, Height(startLevel) - (linings * ChasmLiningDrop));
                }
                else
                {
                    AddFoundation(start, end, outward, startLevel, endLevel);
                }

                if (openKind != UndergroundRoomCellKind.StairDown)
                {
                    EdgeLevels(open, UndergroundRoomDirections.Opposite(inward), out var marginStart, out var marginEnd);
                    AddMargin(start, end, outward, Height(marginStart), Height(marginEnd));
                }
            }

            // A WallDiagonal on every half cell, facing its open half.
            private void PlaceDiagonals()
            {
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.Kind(cell) != UndergroundRoomCellKind.Half)
                        {
                            continue;
                        }

                        var level = grid.Level(cell);
                        var yaw = UndergroundRoomHalves.Yaw(grid.OpenHalf(cell));
                        var center = CellCenter(cell, grid.Rows);
                        var index = Add(new UndergroundRoomPiece(
                            "WallDiagonal",
                            UndergroundRoomPieceKind.Wall,
                            new Vector3(center.x, Height(level), center.y),
                            yaw,
                            cell));
                        diagonals[column, row] = index;
                        pieceLevels.Add(index, (level, level));
                        DiagonalEnds(cell, out var start, out var end);
                        var rockNormal = -Forward(yaw);
                        AddFoundation(start, end, rockNormal, level);
                        AddMargin(start, end, rockNormal, Height(level), Height(level));
                    }
                }
            }

            // A Bridge on every bridge cell, along the way it is crossed.
            private void PlaceBridges()
            {
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.Kind(cell) != UndergroundRoomCellKind.Bridge)
                        {
                            continue;
                        }

                        var center = CellCenter(cell, grid.Rows);
                        Add(new UndergroundRoomPiece(
                            "Bridge",
                            UndergroundRoomPieceKind.Bridge,
                            new Vector3(center.x, Height(grid.Level(cell)), center.y),
                            UndergroundRoomDirections.Yaw(grid.BridgeDirection(cell)),
                            cell));
                    }
                }
            }

            // An arch joins the partitions on the two edges in line with it.
            private void JoinArches()
            {
                foreach (var arch in arches)
                {
                    var piece = pieces[arch];
                    var joins = new List<int>();
                    var marked = piece.Cell;
                    var along = piece.YawDegrees == 0 ? new Vector2Int(1, 0) : new Vector2Int(0, 1);
                    foreach (var side in new[] { marked - along, marked + along })
                    {
                        var index = piece.YawDegrees == 0 ? NorthEdge(side.x, side.y + 1) : WestEdge(side.x, side.y);
                        if (index >= 0 && pieces[index].Kind == UndergroundRoomPieceKind.Partition)
                        {
                            joins.Add(index);
                        }
                    }

                    pieces[arch] = new UndergroundRoomPiece(piece.Name, piece.Kind, piece.Position, piece.YawDegrees, piece.Cell, joins);
                }
            }

            // A StairDown stands at the middle of its entry edge, its local -Z along its way down.
            private void PlaceStairsDown()
            {
                foreach (var opening in grid.Openings)
                {
                    if (opening.Kind != UndergroundRoomOpeningKind.StairDown)
                    {
                        continue;
                    }

                    var middle = EdgeMiddle(opening.Entry, opening.Toward);
                    var level = grid.Level(opening.First);
                    Add(new UndergroundRoomPiece(
                        UndergroundRoomMap.StairDownPiece,
                        UndergroundRoomPieceKind.StairDown,
                        new Vector3(middle.x, Height(level), middle.y),
                        UndergroundRoomDirections.Yaw(UndergroundRoomDirections.Opposite(opening.Toward)),
                        opening.First,
                        transitionId: opening.TransitionId));
                }
            }

            // A post where pieces on edges or diagonal walls end at a corner of the grid, unless
            // exactly two pieces of one run (IsRun) leave it in line.
            private void PlacePosts()
            {
                for (var row = 0; row <= grid.Rows; row++)
                {
                    for (var column = 0; column <= grid.Columns; column++)
                    {
                        // The pieces that end at the corner and the ways they leave it in, in
                        // eighths of a turn clockwise from north: the edges north, east, south, and
                        // west of it, then the diagonals of the cells north-west, north-east,
                        // south-west, and south-east of it.
                        var ending = new List<(int Piece, int Way)>();
                        AddEnding(ending, WestEdge(column, row - 1), 0);
                        AddEnding(ending, NorthEdge(column, row), 2);
                        AddEnding(ending, WestEdge(column, row), 4);
                        AddEnding(ending, NorthEdge(column - 1, row), 6);
                        AddEnding(ending, Diagonal(new Vector2Int(column - 1, row - 1), UndergroundRoomHalf.NorthEast), 7);
                        AddEnding(ending, Diagonal(new Vector2Int(column, row - 1), UndergroundRoomHalf.NorthWest), 1);
                        AddEnding(ending, Diagonal(new Vector2Int(column - 1, row), UndergroundRoomHalf.NorthWest), 5);
                        AddEnding(ending, Diagonal(new Vector2Int(column, row), UndergroundRoomHalf.NorthEast), 3);
                        if (ending.Count == 0
                            || ending.Count == 2 && (ending[0].Way + 4) % 8 == ending[1].Way && IsRun(ending[0], ending[1]))
                        {
                            continue;
                        }

                        var joins = new List<int>();
                        var normals = new List<Vector2>();
                        var level = int.MaxValue;
                        var linedWall = -1;
                        var liningsFoot = float.MaxValue;
                        foreach (var (piece, way) in ending)
                        {
                            joins.Add(piece);
                            level = Math.Min(level, LevelAtCorner(piece, way));
                            if (linedWalls.TryGetValue(piece, out var foot))
                            {
                                linedWall = linedWall < 0 ? piece : linedWall;
                                liningsFoot = Math.Min(liningsFoot, foot);
                            }

                            if (HasRock(pieces[piece].Kind))
                            {
                                normals.Add(-Forward(pieces[piece].YawDegrees));
                            }
                        }

                        var corner = new Vector2(column * UndergroundRoomMap.CellSize, (grid.Rows - row) * UndergroundRoomMap.CellSize);
                        var place = PostPlace(corner, normals, kit.WallThickness);
                        var position = new Vector3(place.x, Height(level), place.y);
                        var cell = new Vector2Int(column, row);
                        foreach (var candidate in new[]
                                 {
                                     new Vector2Int(column - 1, row - 1), new Vector2Int(column, row - 1),
                                     new Vector2Int(column - 1, row), new Vector2Int(column, row)
                                 })
                        {
                            if (grid.IsOpen(candidate))
                            {
                                cell = candidate;
                                break;
                            }
                        }

                        Add(new UndergroundRoomPiece("Post", UndergroundRoomPieceKind.Post, position, 0, cell, joins));

                        // A post's linings are the end of the first lined wall that the post joins,
                        // so they are hidden with that wall's linings, not with the post, which a
                        // cut of another wall at its corner hides: at least one, and as many as
                        // reach down to the lowest lining's foot of the lined walls at the corner.
                        var linings = linedWall < 0 ? 0 : LiningCount(position.y - liningsFoot);
                        for (var lining = 1; lining <= linings; lining++)
                        {
                            Add(new UndergroundRoomPiece(
                                "Post", UndergroundRoomPieceKind.Lining, position + (Vector3.down * (lining * ChasmLiningDrop)), 0, cell, linedPiece: linedWall));
                        }
                    }
                }
            }

            private static void AddEnding(List<(int Piece, int Way)> ending, int piece, int way)
            {
                if (piece >= 0)
                {
                    ending.Add((piece, way));
                }
            }

            // The diagonal wall of the cell when it runs through the cell's corners the half holds
            // at its north edge: NorthEast for \, NorthWest for /. Else -1.
            private int Diagonal(Vector2Int cell, UndergroundRoomHalf northHalf)
            {
                if (!grid.Contains(cell) || grid.Kind(cell) != UndergroundRoomCellKind.Half || grid.Halves(cell)[0] != northHalf)
                {
                    return -1;
                }

                return diagonals[cell.x, cell.y];
            }

            // A piece with rock behind it, whose -Z points into the rock.
            private static bool HasRock(UndergroundRoomPieceKind kind)
            {
                return kind == UndergroundRoomPieceKind.Wall || kind == UndergroundRoomPieceKind.StairUp
                    || kind == UndergroundRoomPieceKind.Frame || kind == UndergroundRoomPieceKind.Shaft;
            }

            // Two pieces that end at one height at a corner and join there without a post: two
            // walls, two partitions, or a wall and a Frame or a Shaft, which ends with a wall's seam.
            private bool IsRun((int Piece, int Way) first, (int Piece, int Way) second)
            {
                if (LevelAtCorner(first.Piece, first.Way) != LevelAtCorner(second.Piece, second.Way))
                {
                    return false;
                }

                var kind = pieces[first.Piece].Kind;
                var other = pieces[second.Piece].Kind;
                return (kind == other && (kind == UndergroundRoomPieceKind.Wall || kind == UndergroundRoomPieceKind.Partition))
                    || (kind == UndergroundRoomPieceKind.Wall && IsFrameOrShaft(other))
                    || (other == UndergroundRoomPieceKind.Wall && IsFrameOrShaft(kind));
            }

            // The level at which a piece ends at a corner that it leaves in the way: a piece that
            // leaves north or east starts there, one that leaves south or west ends there. A
            // diagonal wall has one level.
            private int LevelAtCorner(int piece, int way)
            {
                var levels = pieceLevels[piece];
                return way == 4 || way == 6 ? levels.End : levels.Start;
            }

            private static bool IsFrameOrShaft(UndergroundRoomPieceKind kind)
            {
                return kind == UndergroundRoomPieceKind.Frame || kind == UndergroundRoomPieceKind.Shaft;
            }

            // The stair cells of a kit with stair pieces and the pieces on cells, row by row.
            private void PlaceCells()
            {
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        var center = CellCenter(cell, grid.Rows);
                        var level = grid.Level(cell);
                        var kind = grid.Kind(cell);
                        if (kind == UndergroundRoomCellKind.Stair && !kit.HasRamps)
                        {
                            Add(new UndergroundRoomPiece(
                                grid.Rise(cell) == 1 ? "Stair05" : "Stair10",
                                UndergroundRoomPieceKind.Stair,
                                new Vector3(center.x, Height(level), center.y),
                                UndergroundRoomDirections.Yaw(grid.StairDirection(cell)),
                                cell));
                        }
                        else if (kind == UndergroundRoomCellKind.Prop)
                        {
                            var piece = map.Pieces[grid.PieceDeclaration(cell)];
                            Add(new UndergroundRoomPiece(
                                piece.piece,
                                UndergroundRoomPieceKind.Prop,
                                new Vector3(center.x + piece.east, Height(level), center.y + piece.north),
                                piece.turnDegrees,
                                cell));
                        }
                    }
                }
            }

            private List<UndergroundRoomFloorCell> Floor()
            {
                return Cells(cell => grid.IsFlat(cell) || grid.IsWaterBridge(cell), cell => new UndergroundRoomFloorCell(cell, grid.BedLevel(cell)));
            }

            private List<UndergroundRoomSlopeCell> Slopes()
            {
                return Cells(
                    cell => kit.HasRamps && grid.Kind(cell) == UndergroundRoomCellKind.Stair,
                    cell => new UndergroundRoomSlopeCell(cell, grid.Level(cell), grid.Rise(cell), grid.StairDirection(cell)));
            }

            private List<UndergroundRoomHalfCell> HalfFloors()
            {
                return Cells(
                    cell => grid.Kind(cell) == UndergroundRoomCellKind.Half,
                    cell => new UndergroundRoomHalfCell(cell, grid.Level(cell), grid.OpenHalf(cell)));
            }

            private List<UndergroundRoomFloorCell> Chasms()
            {
                return Cells(
                    cell => grid.Kind(cell) == UndergroundRoomCellKind.Chasm
                        || grid.Kind(cell) == UndergroundRoomCellKind.Bridge && !grid.IsWater(cell),
                    cell => new UndergroundRoomFloorCell(cell, grid.Level(cell)));
            }

            // The cells that match, row by row.
            private List<T> Cells<T>(Func<Vector2Int, bool> match, Func<Vector2Int, T> create)
            {
                var cells = new List<T>();
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (match(cell))
                        {
                            cells.Add(create(cell));
                        }
                    }
                }

                return cells;
            }

            // A face on every edge between two open cells whose floors differ along it, but on an
            // edge of a chasm or a bridge cell; then the faces that close the rock around a
            // bridge's ends.
            private List<UndergroundRoomFace> Ledges()
            {
                var ledges = new List<UndergroundRoomFace>();
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        AddLedge(ledges, cell, UndergroundRoomDirection.East);
                        AddLedge(ledges, cell, UndergroundRoomDirection.South);
                    }
                }

                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        AddBridgeEnds(ledges, cell, UndergroundRoomDirection.East);
                        AddBridgeEnds(ledges, cell, UndergroundRoomDirection.South);
                    }
                }

                return ledges;
            }

            // A bridge's end has no curb, whose rock face would close the chasm below the floor's
            // edge, so a face closes the edge between a floor and a bridge cell down to the
            // chasm's bottom, or down to the bed below a bridge over water. A curb's rock face
            // stands the curb's depth out in its chasm cell or its water cell, so where a curb
            // ends at a bridge cell a face closes the gap from the floor's edge out to that rock,
            // on the line between the chasm or the water and the bridge, from the floor down to
            // the chasm's bottom or the bed. All of them face the bridge.
            private void AddBridgeEnds(List<UndergroundRoomFace> ledges, Vector2Int cell, UndergroundRoomDirection direction)
            {
                var neighbor = cell + UndergroundRoomDirections.Step(direction);
                var cellKind = grid.Kind(cell);
                var neighborKind = grid.Kind(neighbor);
                var cellBridge = cellKind == UndergroundRoomCellKind.Bridge;
                var neighborBridge = neighborKind == UndergroundRoomCellKind.Bridge;
                var bridgeEnd = cellBridge ? cell : neighbor;

                // A bridge over water has flat cells of its water on its sides too, which need none.
                if (cellBridge != neighborBridge && grid.IsFlat(cellBridge ? neighbor : cell)
                    && UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(bridgeEnd)))
                {
                    var floor = cellBridge ? neighbor : cell;
                    var towardBridge = cellBridge ? UndergroundRoomDirections.Opposite(direction) : direction;
                    EdgeEnds(floor, towardBridge, out var start, out var end);
                    ledges.Add(BridgeEndFace(start, end, towardBridge, grid.Level(floor), bridgeEnd));
                    return;
                }

                var cellChasm = cellKind == UndergroundRoomCellKind.Chasm;
                var neighborChasm = neighborKind == UndergroundRoomCellKind.Chasm;
                Vector2Int outside;
                UndergroundRoomDirection outward;
                if (cellChasm != neighborChasm && grid.IsFlat(cellChasm ? neighbor : cell))
                {
                    outside = cellChasm ? cell : neighbor;
                    outward = cellChasm ? UndergroundRoomDirections.Opposite(direction) : direction;
                }
                else if (UndergroundRoomWater.NeedsCurb(grid, cell, direction))
                {
                    outside = neighbor;
                    outward = direction;
                }
                else if (UndergroundRoomWater.NeedsCurb(grid, neighbor, UndergroundRoomDirections.Opposite(direction)))
                {
                    outside = cell;
                    outward = UndergroundRoomDirections.Opposite(direction);
                }
                else
                {
                    return;
                }

                // The curb on this edge, from the floor toward the chasm or the water.
                var bank = outside - UndergroundRoomDirections.Step(outward);
                EdgeEnds(outside, UndergroundRoomDirections.Opposite(outward), out var curbStart, out var curbEnd);
                var rock = UndergroundRoomDirections.Plan(outward) * UndergroundRoomBuilder.CurbDepth;
                foreach (var along in UndergroundRoomDirections.Across(outward))
                {
                    var bridge = outside + UndergroundRoomDirections.Step(along);
                    if (grid.Kind(bridge) != UndergroundRoomCellKind.Bridge)
                    {
                        continue;
                    }

                    // The curb's end on the bridge's side.
                    var plan = UndergroundRoomDirections.Plan(along);
                    var corner = Vector2.Dot(curbStart, plan) > Vector2.Dot(curbEnd, plan) ? curbStart : curbEnd;
                    ledges.Add(BridgeEndFace(corner, corner + rock, along, grid.Level(bank), bridge));
                }
            }

            // A face from the floor's level down to the chasm's bottom below the bridge, or to the
            // bed below a bridge over water, facing the bridge.
            private UndergroundRoomFace BridgeEndFace(Vector2 start, Vector2 end, UndergroundRoomDirection towardBridge, int level, Vector2Int bridge)
            {
                var top = Height(level);
                var bottom = grid.IsWaterBridge(bridge) ? Height(grid.BedLevel(bridge)) : top - UndergroundRoomBuilder.ChasmDepth;
                return new UndergroundRoomFace(start, end, UndergroundRoomDirections.Plan(towardBridge), bottom, top, bottom, top);
            }

            private void AddLedge(List<UndergroundRoomFace> ledges, Vector2Int cell, UndergroundRoomDirection direction)
            {
                var neighbor = cell + UndergroundRoomDirections.Step(direction);
                if (!grid.IsOpen(cell) || !grid.IsOpen(neighbor) || IsChasmOrBridge(cell) || IsChasmOrBridge(neighbor))
                {
                    return;
                }

                EdgeLevels(cell, direction, out var cellStart, out var cellEnd);
                EdgeLevels(neighbor, UndergroundRoomDirections.Opposite(direction), out var neighborStart, out var neighborEnd);
                if (cellStart == neighborStart && cellEnd == neighborEnd)
                {
                    return;
                }

                var cellHigher = cellStart >= neighborStart && cellEnd >= neighborEnd;
                var normal = UndergroundRoomDirections.Plan(cellHigher ? direction : UndergroundRoomDirections.Opposite(direction));
                EdgeEnds(cell, direction, out var start, out var end);
                ledges.Add(new UndergroundRoomFace(
                    start,
                    end,
                    normal,
                    Height(Math.Min(cellStart, neighborStart)),
                    Height(Math.Max(cellStart, neighborStart)),
                    Height(Math.Min(cellEnd, neighborEnd)),
                    Height(Math.Max(cellEnd, neighborEnd))));
            }

            private bool IsChasmOrBridge(Vector2Int cell)
            {
                var kind = grid.Kind(cell);
                return kind == UndergroundRoomCellKind.Chasm || kind == UndergroundRoomCellKind.Bridge;
            }

            private void EdgeLevels(Vector2Int cell, UndergroundRoomDirection direction, out int start, out int end)
            {
                grid.EdgeLevels(cell, direction, out start, out end);
            }

            // Every row's runs of open cells, every StairUp, and the cell of every Frame and
            // Shaft, as rectangles of two triangles.
            private Vector2[] Footprint()
            {
                var points = new List<Vector2>();
                var grow = kit.WallThickness;
                for (var row = 0; row < grid.Rows; row++)
                {
                    var column = 0;
                    while (column < grid.Columns)
                    {
                        if (!grid.IsOpen(new Vector2Int(column, row)))
                        {
                            column++;
                            continue;
                        }

                        var first = column;
                        while (column < grid.Columns && grid.IsOpen(new Vector2Int(column, row)))
                        {
                            column++;
                        }

                        var minimum = CellCorner(new Vector2Int(first, row), grid.Rows);
                        var maximum = CellCorner(new Vector2Int(column - 1, row), grid.Rows) + Vector2.one * UndergroundRoomMap.CellSize;
                        AddRectangle(points, minimum - Vector2.one * grow, maximum + Vector2.one * grow);
                    }
                }

                foreach (var opening in grid.Openings)
                {
                    if (opening.Kind == UndergroundRoomOpeningKind.StairUp)
                    {
                        var minimum = Vector2.Min(CellCorner(opening.First, grid.Rows), CellCorner(opening.Second, grid.Rows));
                        var maximum = Vector2.Max(CellCorner(opening.First, grid.Rows), CellCorner(opening.Second, grid.Rows))
                            + Vector2.one * UndergroundRoomMap.CellSize;
                        var flight = UndergroundRoomDirections.Plan(opening.Toward);
                        var sideways = new Vector2(Mathf.Abs(flight.y), Mathf.Abs(flight.x)) * grow;
                        AddRectangle(points, minimum - sideways, maximum + sideways);
                    }
                    else if (opening.Kind != UndergroundRoomOpeningKind.StairDown)
                    {
                        var corner = CellCorner(opening.First, grid.Rows);
                        AddRectangle(points, corner, corner + Vector2.one * UndergroundRoomMap.CellSize);
                    }
                }

                return points.ToArray();
            }

            private static void AddRectangle(List<Vector2> points, Vector2 minimum, Vector2 maximum)
            {
                points.Add(minimum);
                points.Add(new Vector2(maximum.x, minimum.y));
                points.Add(maximum);
                points.Add(minimum);
                points.Add(maximum);
                points.Add(new Vector2(minimum.x, maximum.y));
            }

            // The black under a wall above the room's lowest base, from that base up to the wall.
            private void AddFoundation(Vector2 start, Vector2 end, Vector2 outward, int level)
            {
                AddFoundation(start, end, outward, level, level);
            }

            // The same under a wall whose foot lies at a level at each end, the start's first.
            private void AddFoundation(Vector2 start, Vector2 end, Vector2 outward, int startLevel, int endLevel)
            {
                if (Math.Max(startLevel, endLevel) > lowestBase)
                {
                    foundations.Add(new UndergroundRoomFace(
                        start, end, outward, Height(lowestBase), Height(startLevel), Height(lowestBase), Height(endLevel)));
                }
            }

            // The black under a lining, from the room's lowest base up to the lining's foot, a
            // height that need not be a level's; none when that foot is no higher than the base.
            private void AddFoundationUpTo(Vector2 start, Vector2 end, Vector2 outward, float top)
            {
                var bottom = Height(lowestBase);
                if (top > bottom)
                {
                    foundations.Add(new UndergroundRoomFace(start, end, outward, bottom, top, bottom, top));
                }
            }

            // The floor that reaches in under a wall, for a kit with a floor margin.
            private void AddMargin(Vector2 start, Vector2 end, Vector2 outward, float startHeight, float endHeight)
            {
                if (kit.FloorMargin > 0f)
                {
                    margins.Add(new UndergroundRoomFace(start, end, outward, startHeight, startHeight, endHeight, endHeight));
                }
            }

            // The margins beside the opening of a Frame or a Shaft, at both ends of its edge.
            private void AddOpeningMargins(Vector2 start, Vector2 end, Vector2 outward, int level)
            {
                var length = (UndergroundRoomMap.CellSize - UndergroundRoomKit.FrameOpening) * 0.5f;
                var along = (end - start).normalized * length;
                AddMargin(start, start + along, outward, Height(level), Height(level));
                AddMargin(end - along, end, outward, Height(level), Height(level));
            }

            // Wall variants, or Partition and PartitionB, take turns along a run: by the piece's
            // position along its own local X in room space, in steps of one cell.
            private static string Variant(IReadOnlyList<string> names, Vector3 position, int yawDegrees)
            {
                var alongX = Vector3.Dot(position, Turn(Vector3.right, yawDegrees));
                var step = Mathf.FloorToInt(alongX / UndergroundRoomMap.CellSize);
                return names[((step % names.Count) + names.Count) % names.Count];
            }

            private static UndergroundRoomPieceKind PieceKind(UndergroundRoomOpeningKind kind)
            {
                switch (kind)
                {
                    case UndergroundRoomOpeningKind.StairUp:
                        return UndergroundRoomPieceKind.StairUp;
                    case UndergroundRoomOpeningKind.StairDown:
                        return UndergroundRoomPieceKind.StairDown;
                    case UndergroundRoomOpeningKind.Frame:
                        return UndergroundRoomPieceKind.Frame;
                    default:
                        return UndergroundRoomPieceKind.Shaft;
                }
            }

            // The middle of the edge between the cell and its neighbor in the direction, in plan.
            private Vector2 EdgeMiddle(Vector2Int cell, UndergroundRoomDirection direction)
            {
                return CellCenter(cell, grid.Rows) + UndergroundRoomDirections.Plan(direction) * (UndergroundRoomMap.CellSize * 0.5f);
            }

            // The ends of that edge, the western or the southern first.
            private void EdgeEnds(Vector2Int cell, UndergroundRoomDirection direction, out Vector2 start, out Vector2 end)
            {
                var middle = EdgeMiddle(cell, direction);
                var plan = UndergroundRoomDirections.Plan(direction);
                var along = new Vector2(Mathf.Abs(plan.y), Mathf.Abs(plan.x)) * (UndergroundRoomMap.CellSize * 0.5f);
                start = middle - along;
                end = middle + along;
            }

            // The ends of a half cell's diagonal, the western first: from the south-west corner to
            // the north-east for /, from the north-west to the south-east for \.
            private void DiagonalEnds(Vector2Int cell, out Vector2 start, out Vector2 end)
            {
                var corner = CellCorner(cell, grid.Rows);
                var size = UndergroundRoomMap.CellSize;
                if (grid.Halves(cell)[0] == UndergroundRoomHalf.NorthWest)
                {
                    start = corner;
                    end = corner + new Vector2(size, size);
                }
                else
                {
                    start = corner + new Vector2(0f, size);
                    end = corner + new Vector2(size, 0f);
                }
            }

            private int Add(UndergroundRoomPiece piece)
            {
                pieces.Add(piece);
                return pieces.Count - 1;
            }

            // The wall's linings, each the named piece, the wall's variant, ChasmLiningDrop below the
            // one above it, so a Spout or an Outlet is lined with plain wall.
            private void AddLinings(int wall, Vector2Int open, int count, string name)
            {
                var piece = pieces[wall];
                for (var lining = 1; lining <= count; lining++)
                {
                    Add(new UndergroundRoomPiece(
                        name,
                        UndergroundRoomPieceKind.Lining,
                        piece.Position + (Vector3.down * (lining * ChasmLiningDrop)),
                        piece.YawDegrees,
                        open,
                        linedPiece: wall));
                }

                linedWalls.Add(wall, piece.Position.y - (count * ChasmLiningDrop));
            }

            // How many linings, one below the other, reach this far down below their wall's foot.
            private static int LiningCount(float depth)
            {
                return Math.Max(1, Mathf.CeilToInt((depth - LiningTolerance) / ChasmLiningDrop));
            }

            // A curb on the middle of a flat cell's edge at the cell's height, facing the cell.
            private void AddCurb(Vector2Int floor, UndergroundRoomDirection towardFloor, Vector2 middle)
            {
                Add(new UndergroundRoomPiece(
                    "Curb",
                    UndergroundRoomPieceKind.Curb,
                    new Vector3(middle.x, Height(grid.Level(floor)), middle.y),
                    UndergroundRoomDirections.Yaw(towardFloor),
                    floor));
            }

            // Notes the piece on the edge between the cell and its neighbor to the east or south.
            private void Record(Vector2Int cell, UndergroundRoomDirection direction, int level, int piece)
            {
                Record(cell, direction, level, level, piece);
            }

            // The same with the levels at the edge's western or southern end and at its other end.
            private void Record(Vector2Int cell, UndergroundRoomDirection direction, int startLevel, int endLevel, int piece)
            {
                if (direction == UndergroundRoomDirection.East)
                {
                    westEdges[cell.x + 1, cell.y] = piece;
                }
                else
                {
                    northEdges[cell.x, cell.y + 1] = piece;
                }

                pieceLevels.Add(piece, (startLevel, endLevel));
            }

            // The piece on the west edge of the cell, by the grid's line of columns, or -1.
            private int WestEdge(int column, int row)
            {
                return column >= 0 && column <= grid.Columns && row >= 0 && row < grid.Rows ? westEdges[column, row] : -1;
            }

            // The piece on the north edge of the cell, by the grid's line of rows, or -1.
            private int NorthEdge(int column, int row)
            {
                return column >= 0 && column < grid.Columns && row >= 0 && row <= grid.Rows ? northEdges[column, row] : -1;
            }

            private static int[,] Filled(int columns, int rows)
            {
                var edges = new int[columns, rows];
                for (var column = 0; column < columns; column++)
                {
                    for (var row = 0; row < rows; row++)
                    {
                        edges[column, row] = -1;
                    }
                }

                return edges;
            }
        }
    }
}
