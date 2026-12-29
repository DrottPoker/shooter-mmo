using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The cut rock of a cave: a lid of stone over the rock beside its floors, just below the tops
    // of the wall bases that stay when the cutaway cuts the walls down, so only a chasm is black.
    // It starts inside the bases, runs between their heights, and Shade darkens it to black at
    // Reach from the nearest wall. Plain data in room space; the room builder makes the meshes.
    internal sealed class CaveRockCap
    {
        // How far from the nearest wall's line the stone is seen, in meters.
        public const float Reach = 6f;

        // How far the lid's edge lies above a wall's foot: under the lowest top of a base,
        // BASE_TOP in cave_kit.py, so the edge hides inside the base.
        public const float EdgeHeight = 0.2f;

        // The most the stone rises or falls from the even surface between the bases.
        public const float Roughness = 0.14f;

        private const float Size = UndergroundRoomMap.CellSize;
        private const int PointsPerCell = 2;
        private const float Step = Size / PointsPerCell;
        private const int Sweeps = 400;

        private readonly UndergroundRoomGrid grid;
        private readonly float thickness;
        private readonly List<Wall> walls = new List<Wall>();
        private readonly Dictionary<Vector2Int, List<Wall>> edges = new Dictionary<Vector2Int, List<Wall>>();
        private readonly Dictionary<Vector2Int, Vector3> points = new Dictionary<Vector2Int, Vector3>();
        private readonly Dictionary<Vector2Int, Vector3> normals = new Dictionary<Vector2Int, Vector3>();
        private readonly List<(Vector2Int Cell, Vector2Int[] Corners)> triangles = new List<(Vector2Int, Vector2Int[])>();

        private CaveRockCap(UndergroundRoomGrid grid)
        {
            this.grid = grid;
            thickness = grid.Kit.WallThickness;
        }

        // The cells of rock beyond the map's edge that the lid may reach.
        public static int MarginCells
        {
            get { return Mathf.CeilToInt(Reach / Size); }
        }

        // The lid's triangles, each with the cell it lies in, also beyond the map, and its corners
        // clockwise from above, as keys of Point and Normal.
        public IReadOnlyList<(Vector2Int Cell, Vector2Int[] Corners)> Triangles
        {
            get { return triangles; }
        }

        public static CaveRockCap Create(UndergroundRoomGrid grid, UndergroundRoomLayout layout)
        {
            var cap = new CaveRockCap(grid);
            cap.FindWalls(layout);
            cap.PlaceTriangles();
            cap.PlacePoints();
            cap.TurnNormals();
            return cap;
        }

        public Vector3 Point(Vector2Int corner)
        {
            return points[corner];
        }

        public Vector3 Normal(Vector2Int corner)
        {
            return normals[corner];
        }

        // How much of the stone's own color shows at a point in plan: all beside a wall, none
        // from Reach on.
        public float Shade(Vector2 point)
        {
            var open = 1f - Mathf.Clamp01((Distance(point) - thickness) / (Reach - thickness));
            return open * open * (3f - (2f * open));
        }

        private float Distance(Vector2 point)
        {
            var nearest = float.PositiveInfinity;
            foreach (var wall in walls)
            {
                nearest = Mathf.Min(nearest, wall.Distance(point));
            }

            return nearest;
        }

        // Every piece on the room's edge, with the points of the lattice that lie on its line.
        private void FindWalls(UndergroundRoomLayout layout)
        {
            foreach (var piece in layout.Pieces)
            {
                if (piece.Kind != UndergroundRoomPieceKind.Wall && piece.Kind != UndergroundRoomPieceKind.Frame
                    && piece.Kind != UndergroundRoomPieceKind.Shaft)
                {
                    continue;
                }

                var wall = new Wall(piece);
                walls.Add(wall);
                for (var part = 0; part <= PointsPerCell; part++)
                {
                    var point = Vector2.Lerp(wall.Start, wall.End, part / (float)PointsPerCell) / Step;
                    var key = new Vector2Int(Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y));
                    if (!edges.TryGetValue(key, out var meeting))
                    {
                        meeting = new List<Wall>();
                        edges.Add(key, meeting);
                    }

                    meeting.Add(wall);
                }
            }
        }

        private void PlaceTriangles()
        {
            var near = new Dictionary<Vector2Int, bool>();
            for (var row = -MarginCells; row < grid.Rows + MarginCells; row++)
            {
                for (var column = -MarginCells; column < grid.Columns + MarginCells; column++)
                {
                    var cell = new Vector2Int(column, row);
                    var half = grid.Kind(cell) == UndergroundRoomCellKind.Half;
                    if ((!half && !grid.IsSolid(cell)) || grid.Opening(cell) != null)
                    {
                        continue;
                    }

                    var rock = half ? UndergroundRoomHalves.Opposite(grid.OpenHalf(cell)) : default;
                    var corner = new Vector2Int(column, grid.Rows - 1 - row) * PointsPerCell;
                    for (var part = 0; part < PointsPerCell * PointsPerCell; part++)
                    {
                        var x = part % PointsPerCell;
                        var z = part / PointsPerCell;
                        var a = corner + new Vector2Int(x, z);
                        var b = a + Vector2Int.up;
                        var c = a + Vector2Int.one;
                        var d = a + Vector2Int.right;
                        var rising = half
                            ? rock == UndergroundRoomHalf.NorthWest || rock == UndergroundRoomHalf.SouthEast
                            : ((a.x + a.y) & 1) == 0;
                        Add(cell, half, rock, corner, rising ? new[] { a, b, c } : new[] { a, b, d });
                        Add(cell, half, rock, corner, rising ? new[] { a, c, d } : new[] { b, c, d });
                    }
                }
            }

            void Add(Vector2Int cell, bool half, UndergroundRoomHalf rock, Vector2Int corner, Vector2Int[] corners)
            {
                if ((!half || IsRock(rock, corners, corner)) && corners.Any(Near))
                {
                    triangles.Add((cell, corners));
                }
            }

            bool Near(Vector2Int point)
            {
                if (!near.TryGetValue(point, out var found))
                {
                    found = Distance((Vector2)point * Step) < Reach;
                    near.Add(point, found);
                }

                return found;
            }
        }

        // Whether a triangle of a half cell lies in its rock half.
        private static bool IsRock(UndergroundRoomHalf rock, Vector2Int[] corners, Vector2Int corner)
        {
            var middle = (((Vector2)corners[0] + corners[1] + corners[2]) / (3f * PointsPerCell)) - ((Vector2)corner / PointsPerCell);
            switch (rock)
            {
                case UndergroundRoomHalf.NorthWest:
                    return middle.y > middle.x;
                case UndergroundRoomHalf.SouthEast:
                    return middle.y < middle.x;
                case UndergroundRoomHalf.NorthEast:
                    return middle.x + middle.y > 1f;
                default:
                    return middle.x + middle.y < 1f;
            }
        }

        // A point on a wall's line moves to the middle of the walls that meet there, at their
        // height; every other point takes the mean of its neighbors, as a stretched cloth does.
        private void PlacePoints()
        {
            var keys = triangles.SelectMany(triangle => triangle.Corners).Distinct().ToArray();
            var places = Enumerable.Range(0, keys.Length).ToDictionary(index => keys[index]);
            var heights = new float[keys.Length];
            var links = new int[keys.Length][];
            for (var index = 0; index < keys.Length; index++)
            {
                var plan = (Vector2)keys[index] * Step;
                if (edges.TryGetValue(keys[index], out var meeting))
                {
                    heights[index] = meeting.Max(wall => wall.Height(plan)) + EdgeHeight;
                    continue;
                }

                heights[index] = walls.OrderBy(wall => wall.Distance(plan)).First().Height(plan) + EdgeHeight;
                links[index] = new[] { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left }
                    .Where(step => places.ContainsKey(keys[index] + step)).Select(step => places[keys[index] + step]).ToArray();
            }

            for (var sweep = 0; sweep < Sweeps; sweep++)
            {
                for (var index = 0; index < keys.Length; index++)
                {
                    if (links[index] != null)
                    {
                        var sum = 0f;
                        foreach (var link in links[index])
                        {
                            sum += heights[link];
                        }

                        heights[index] = sum / links[index].Length;
                    }
                }
            }

            for (var index = 0; index < keys.Length; index++)
            {
                var plan = (Vector2)keys[index] * Step;
                var height = heights[index];
                if (edges.TryGetValue(keys[index], out var meeting))
                {
                    plan = UndergroundRoomLayout.PostPlace(plan, meeting.Select(wall => wall.IntoRock).ToArray(), thickness);
                }
                else
                {
                    height += (Mathf.PerlinNoise(3.7f + (plan.x * 0.61f), 11.3f + (plan.y * 0.61f)) - 0.5f) * 2f * Roughness;
                }

                points.Add(keys[index], new Vector3(plan.x, height, plan.y));
            }
        }

        private void TurnNormals()
        {
            foreach (var (_, corners) in triangles)
            {
                var normal = Vector3.Cross(points[corners[1]] - points[corners[0]], points[corners[2]] - points[corners[0]]);
                foreach (var corner in corners)
                {
                    normals.TryGetValue(corner, out var sum);
                    normals[corner] = sum + normal;
                }
            }

            foreach (var corner in points.Keys)
            {
                normals[corner] = normals[corner].normalized;
            }
        }

        // The line of a piece on the room's edge in plan, and its foot's height along it.
        private sealed class Wall
        {
            private readonly float startHeight;
            private readonly float endHeight;

            public Wall(UndergroundRoomPiece piece)
            {
                var angle = piece.YawDegrees * Mathf.Deg2Rad;
                var axis = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
                var half = Size * 0.5f * (piece.YawDegrees % 90 == 0 ? 1f : Mathf.Sqrt(2f));
                var middle = new Vector2(piece.Position.x, piece.Position.z);
                Start = middle - (axis * half);
                End = middle + (axis * half);
                IntoRock = -UndergroundRoomLayout.Forward(piece.YawDegrees);
                startHeight = piece.Position.y - (piece.Slope * 0.5f);
                endHeight = piece.Position.y + (piece.Slope * 0.5f);
            }

            public Vector2 Start { get; }

            public Vector2 End { get; }

            public Vector2 IntoRock { get; }

            public float Height(Vector2 point)
            {
                return Mathf.Lerp(startHeight, endHeight, Along(point));
            }

            public float Distance(Vector2 point)
            {
                return Vector2.Distance(point, Vector2.Lerp(Start, End, Along(point)));
            }

            private float Along(Vector2 point)
            {
                return Mathf.Clamp01(Vector2.Dot(point - Start, End - Start) / (End - Start).sqrMagnitude);
            }
        }
    }
}
