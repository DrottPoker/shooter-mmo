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
        StairDown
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
            string transitionId = "")
        {
            Name = name;
            Kind = kind;
            Position = position;
            YawDegrees = yawDegrees;
            Cell = cell;
            Joins = joins ?? Array.Empty<int>();
            TransitionId = transitionId ?? string.Empty;
        }

        // The name of the kit's root, such as Wall or WallB.
        public string Name { get; }

        public UndergroundRoomPieceKind Kind { get; }

        public Vector3 Position { get; }

        public int YawDegrees { get; }

        // The cell of the map the piece comes from, for messages.
        public Vector2Int Cell { get; }

        // For a post or an arch, the indices of the pieces whose cut also cuts it.
        public IReadOnlyList<int> Joins { get; }

        // For a StairUp or a StairDown, the transition it is an end of.
        public string TransitionId { get; }
    }

    // A flat cell, where the builder draws the floor.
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

    // An upright face along an edge of the grid, in room space: its end points and its horizontal
    // unit normal in plan (x east, y for z north), and its bottom and top heights.
    internal readonly struct UndergroundRoomFace
    {
        public UndergroundRoomFace(Vector2 start, Vector2 end, Vector2 normal, float bottom, float top)
        {
            Start = start;
            End = end;
            Normal = normal;
            Bottom = bottom;
            Top = top;
        }

        public Vector2 Start { get; }

        public Vector2 End { get; }

        public Vector2 Normal { get; }

        public float Bottom { get; }

        public float Top { get; }
    }

    // What a valid room map builds: every piece of the kit where it stands, the floor, the faces
    // between levels and under raised walls, and the room's footprint. Underground Room Maps in
    // content/README.md describes the rules; it is plain data, the scene builder sets it.
    internal sealed class UndergroundRoomLayout
    {
        private UndergroundRoomLayout(
            IReadOnlyList<UndergroundRoomPiece> pieces,
            IReadOnlyList<UndergroundRoomFloorCell> floor,
            IReadOnlyList<UndergroundRoomFace> ledges,
            IReadOnlyList<UndergroundRoomFace> foundations,
            Vector2[] footprint)
        {
            Pieces = pieces;
            Floor = floor;
            Ledges = ledges;
            Foundations = foundations;
            Footprint = footprint;
        }

        public IReadOnlyList<UndergroundRoomPiece> Pieces { get; }

        public IReadOnlyList<UndergroundRoomFloorCell> Floor { get; }

        // The upright faces between two open cells of different base, each facing the lower cell.
        public IReadOnlyList<UndergroundRoomFace> Ledges { get; }

        // The faces under every wall above the room's lowest base, from that base up to the wall,
        // each facing out of the room.
        public IReadOnlyList<UndergroundRoomFace> Foundations { get; }

        // The room's area seen from above, as triangles in plan, three points each, x and z: every
        // open cell grown by the wall thickness, and every StairUp grown to both sides of its flight.
        public Vector2[] Footprint { get; }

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

        private sealed class Builder
        {
            private readonly UndergroundRoomMap map;
            private readonly UndergroundRoomGrid grid;
            private readonly List<UndergroundRoomPiece> pieces = new List<UndergroundRoomPiece>();
            private readonly List<UndergroundRoomFace> foundations = new List<UndergroundRoomFace>();

            // The wall, partition, arch, or StairUp on each edge of the grid, by piece index, or -1:
            // the west edges of the cells, one more column than the map, and the north edges, one
            // more row.
            private readonly int[,] westEdges;
            private readonly int[,] northEdges;

            // The level of every piece on an edge, by piece index.
            private readonly Dictionary<int, int> edgeLevels = new Dictionary<int, int>();
            private readonly List<int> arches = new List<int>();
            private readonly int lowestBase;

            public Builder(UndergroundRoomMap map, UndergroundRoomGrid grid)
            {
                this.map = map;
                this.grid = grid;
                westEdges = Filled(grid.Columns + 1, grid.Rows);
                northEdges = Filled(grid.Columns, grid.Rows + 1);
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

                JoinArches();
                PlaceStairsDown();
                PlacePosts();
                PlaceCells();
                return new UndergroundRoomLayout(pieces, Floor(), Ledges(), foundations, Footprint());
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
                    var open = cellSolid ? neighbor : cell;
                    var rock = cellSolid ? cell : neighbor;
                    var inward = cellSolid ? direction : UndergroundRoomDirections.Opposite(direction);
                    var level = grid.Level(open);
                    var yaw = UndergroundRoomDirections.Yaw(inward);
                    var position = new Vector3(middle.x, Height(level), middle.y);
                    var stairUp = grid.Opening(rock);
                    if (stairUp != null)
                    {
                        // Only the entry edge of a StairUp holds a piece: its own.
                        if (rock == stairUp.First && open == stairUp.Entry)
                        {
                            Record(cell, direction, level, Add(new UndergroundRoomPiece(
                                UndergroundRoomMap.StairUpPiece,
                                UndergroundRoomPieceKind.StairUp,
                                position,
                                yaw,
                                stairUp.First,
                                transitionId: stairUp.TransitionId)));
                        }

                        return;
                    }

                    Record(cell, direction, level, Add(new UndergroundRoomPiece(
                        Variant("Wall", "WallB", position, yaw),
                        UndergroundRoomPieceKind.Wall,
                        position,
                        yaw,
                        open)));
                    if (level > lowestBase)
                    {
                        var outward = UndergroundRoomDirections.Plan(UndergroundRoomDirections.Opposite(inward));
                        EdgeEnds(cell, direction, out var start, out var end);
                        foundations.Add(new UndergroundRoomFace(start, end, outward, Height(lowestBase), Height(level)));
                    }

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
                        Variant("Partition", "PartitionB", partitionPosition, partitionYaw),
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
                    if (opening.StairUp)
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

            // A post where walls, partitions, arches, or a StairUp meet, unless one straight run of
            // walls or of partitions at one level passes the corner.
            private void PlacePosts()
            {
                var offset = UndergroundRoomMap.WallThickness * 0.5f;
                for (var row = 0; row <= grid.Rows; row++)
                {
                    for (var column = 0; column <= grid.Columns; column++)
                    {
                        // The edges that meet at the corner, north, east, south, and west of it.
                        var north = WestEdge(column, row - 1);
                        var east = NorthEdge(column, row);
                        var south = WestEdge(column, row);
                        var west = NorthEdge(column - 1, row);
                        var joins = new List<int>();
                        var level = int.MaxValue;
                        foreach (var edge in new[] { north, east, south, west })
                        {
                            if (edge >= 0)
                            {
                                joins.Add(edge);
                                level = Math.Min(level, edgeLevels[edge]);
                            }
                        }

                        if (joins.Count == 0 || joins.Count == 2 && (IsRun(north, south) || IsRun(west, east)))
                        {
                            continue;
                        }

                        var northWest = new Vector2Int(column - 1, row - 1);
                        var northEast = new Vector2Int(column, row - 1);
                        var southWest = new Vector2Int(column - 1, row);
                        var southEast = new Vector2Int(column, row);
                        var westSolid = Solid(northWest) + Solid(southWest);
                        var eastSolid = Solid(northEast) + Solid(southEast);
                        var northSolid = Solid(northWest) + Solid(northEast);
                        var southSolid = Solid(southWest) + Solid(southEast);
                        var position = new Vector3(
                            column * UndergroundRoomMap.CellSize + Math.Sign(eastSolid - westSolid) * offset,
                            Height(level),
                            (grid.Rows - row) * UndergroundRoomMap.CellSize + Math.Sign(northSolid - southSolid) * offset);
                        var cell = southEast;
                        foreach (var candidate in new[] { northWest, northEast, southWest, southEast })
                        {
                            if (grid.IsOpen(candidate))
                            {
                                cell = candidate;
                                break;
                            }
                        }

                        Add(new UndergroundRoomPiece("Post", UndergroundRoomPieceKind.Post, position, 0, cell, joins));
                    }
                }
            }

            // Two opposite edges that carry walls, or partitions, at one level.
            private bool IsRun(int first, int second)
            {
                if (first < 0 || second < 0)
                {
                    return false;
                }

                var kind = pieces[first].Kind;
                return kind == pieces[second].Kind
                    && (kind == UndergroundRoomPieceKind.Wall || kind == UndergroundRoomPieceKind.Partition)
                    && edgeLevels[first] == edgeLevels[second];
            }

            // The stair cells and the pieces on cells, row by row.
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
                        if (kind == UndergroundRoomCellKind.Stair)
                        {
                            var direction = grid.StairDirection(cell);
                            var high = cell + UndergroundRoomDirections.Step(direction);
                            Add(new UndergroundRoomPiece(
                                grid.Level(high) - level == 1 ? "Stair05" : "Stair10",
                                UndergroundRoomPieceKind.Stair,
                                new Vector3(center.x, Height(level), center.y),
                                UndergroundRoomDirections.Yaw(direction),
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
                var floor = new List<UndergroundRoomFloorCell>();
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.IsFlat(cell))
                        {
                            floor.Add(new UndergroundRoomFloorCell(cell, grid.Level(cell)));
                        }
                    }
                }

                return floor;
            }

            // A face on every edge between two open cells of different base, but on the edge
            // between a stair cell and the cell at its high end.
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

                return ledges;
            }

            private void AddLedge(List<UndergroundRoomFace> ledges, Vector2Int cell, UndergroundRoomDirection direction)
            {
                var neighbor = cell + UndergroundRoomDirections.Step(direction);
                if (!grid.IsOpen(cell) || !grid.IsOpen(neighbor) || grid.Level(cell) == grid.Level(neighbor))
                {
                    return;
                }

                var cellHigher = grid.Level(cell) > grid.Level(neighbor);
                var high = cellHigher ? cell : neighbor;
                var low = cellHigher ? neighbor : cell;
                if (grid.Kind(low) == UndergroundRoomCellKind.Stair
                    && high == low + UndergroundRoomDirections.Step(grid.StairDirection(low)))
                {
                    return;
                }

                var normal = UndergroundRoomDirections.Plan(cellHigher ? direction : UndergroundRoomDirections.Opposite(direction));
                EdgeEnds(cell, direction, out var start, out var end);
                ledges.Add(new UndergroundRoomFace(start, end, normal, Height(grid.Level(low)), Height(grid.Level(high))));
            }

            // Every row's runs of open cells and every StairUp, as rectangles of two triangles.
            private Vector2[] Footprint()
            {
                var points = new List<Vector2>();
                var grow = UndergroundRoomMap.WallThickness;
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
                    if (!opening.StairUp)
                    {
                        continue;
                    }

                    var minimum = Vector2.Min(CellCorner(opening.First, grid.Rows), CellCorner(opening.Second, grid.Rows));
                    var maximum = Vector2.Max(CellCorner(opening.First, grid.Rows), CellCorner(opening.Second, grid.Rows))
                        + Vector2.one * UndergroundRoomMap.CellSize;
                    var flight = UndergroundRoomDirections.Plan(opening.Toward);
                    var sideways = new Vector2(Mathf.Abs(flight.y), Mathf.Abs(flight.x)) * grow;
                    AddRectangle(points, minimum - sideways, maximum + sideways);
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

            // Wall and WallB, or Partition and PartitionB, alternate along a run: by the piece's
            // position along its own local X in room space, in steps of one cell.
            private static string Variant(string first, string second, Vector3 position, int yawDegrees)
            {
                var alongX = Vector3.Dot(position, Turn(Vector3.right, yawDegrees));
                var step = Mathf.FloorToInt(alongX / UndergroundRoomMap.CellSize);
                return (step & 1) == 0 ? first : second;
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

            private int Add(UndergroundRoomPiece piece)
            {
                pieces.Add(piece);
                return pieces.Count - 1;
            }

            // Notes the piece on the edge between the cell and its neighbor to the east or south.
            private void Record(Vector2Int cell, UndergroundRoomDirection direction, int level, int piece)
            {
                if (direction == UndergroundRoomDirection.East)
                {
                    westEdges[cell.x + 1, cell.y] = piece;
                }
                else
                {
                    northEdges[cell.x, cell.y + 1] = piece;
                }

                edgeLevels.Add(piece, level);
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

            private int Solid(Vector2Int cell)
            {
                return grid.IsSolid(cell) ? 1 : 0;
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
