using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The lid over the cut rock of a cave, on a small map with a chasm, half cells, a ramp, a Frame,
    // and a Shaft. UndergroundRoomSceneTests holds the built rooms to it.
    public sealed class CaveRockCapTests
    {
        private const float Tolerance = 0.001f;

        // A base is at least this high above its wall's foot, BASE_TOP in cave_kit.py.
        private const float LowestBaseTop = 0.25f;

        [Test]
        public void TheLidCoversTheRockAndNoFloor()
        {
            var grid = Map(CaveRoom()).CreateGrid();
            var layout = Layout(CaveRoom());
            var cap = CaveRockCap.Create(grid, layout);
            var plan = cap.Triangles
                .Select(triangle => triangle.Corners.Select(corner => new Vector2(cap.Point(corner).x, cap.Point(corner).z)).ToArray())
                .ToArray();
            var rock = 0;
            var open = 0;
            for (var x = -4.9f; x < (grid.Columns * UndergroundRoomMap.CellSize) + 5f; x += 0.37f)
            {
                for (var z = -4.9f; z < (grid.Rows * UndergroundRoomMap.CellSize) + 5f; z += 0.37f)
                {
                    var point = new Vector2(x, z);
                    var cell = new Vector2Int(
                        Mathf.FloorToInt(x / UndergroundRoomMap.CellSize), grid.Rows - 1 - Mathf.FloorToInt(z / UndergroundRoomMap.CellSize));
                    var nearest = Walls(layout).Min(wall => Distance(wall, point));
                    if (grid.Kind(cell) == UndergroundRoomCellKind.Half || grid.Opening(cell) != null)
                    {
                        continue;
                    }

                    var covering = plan.Count(triangle => Covers(triangle, point));
                    if (grid.IsOpen(cell))
                    {
                        Assert.That(covering, Is.Zero, "the floor at " + point);
                        open++;
                    }
                    else if (nearest > grid.Kit.WallThickness && nearest < CaveRockCap.Reach - UndergroundRoomMap.CellSize)
                    {
                        Assert.That(covering, Is.GreaterThan(0), "the rock at " + point);
                        rock++;
                    }
                }
            }

            Assert.That(rock, Is.GreaterThan(100));
            Assert.That(open, Is.GreaterThan(100));
        }

        // The edge starts in the middle of the wall's base, or of the post's where two walls meet,
        // below the base's top, so the player never sees it, also along a ramp and behind a
        // diagonal wall.
        [Test]
        public void TheLidsEdgeHidesInTheBases()
        {
            var layout = Layout(CaveRoom());
            var cap = CaveRockCap.Create(Map(CaveRoom()).CreateGrid(), layout);
            var hidden = 0;
            foreach (var point in cap.Triangles.SelectMany(triangle => triangle.Corners).Distinct().Select(cap.Point))
            {
                var plan = new Vector2(point.x, point.z);
                var near = Walls(layout).Where(wall => Distance(wall, plan) < UndergroundRoomKit.Cave.WallThickness).ToArray();
                if (near.Length == 0)
                {
                    continue;
                }

                hidden++;
                Assert.That(near.Min(wall => Mathf.Abs(Local(wall, plan).z)), Is.EqualTo(UndergroundRoomKit.Cave.WallThickness * 0.5f).Within(Tolerance), point.ToString());
                Assert.That(near.Any(wall => point.y > Foot(wall, plan) && point.y < Foot(wall, plan) + LowestBaseTop), Is.True, point.ToString());
            }

            Assert.That(hidden, Is.GreaterThan(20));
        }

        [Test]
        public void TheLidFacesUpAndFadesToBlackAwayFromTheWalls()
        {
            var layout = Layout(CaveRoom());
            var cap = CaveRockCap.Create(Map(CaveRoom()).CreateGrid(), layout);
            foreach (var (_, corners) in cap.Triangles)
            {
                var normal = Vector3.Cross(cap.Point(corners[1]) - cap.Point(corners[0]), cap.Point(corners[2]) - cap.Point(corners[0]));
                Assert.That(normal.y, Is.Positive, cap.Point(corners[0]).ToString());
                Assert.That(corners.All(corner => Mathf.Abs(cap.Normal(corner).magnitude - 1f) < Tolerance && cap.Normal(corner).y > 0f), Is.True);
            }

            // West of the wall that ends the west room, at column 1, row 3.
            var wall = new Vector2(UndergroundRoomMap.CellSize, 11f);
            var shades = new[] { 0f, 0.6f, 2f, 4f, CaveRockCap.Reach, 20f }.Select(away => cap.Shade(wall + (Vector2.left * away))).ToArray();
            Assert.That(shades[0], Is.EqualTo(1f));
            Assert.That(shades[1], Is.EqualTo(1f).Within(Tolerance));
            Assert.That(shades[2], Is.LessThan(shades[1]));
            Assert.That(shades[3], Is.LessThan(shades[2]).And.Positive);
            Assert.That(shades[4], Is.Zero.Within(Tolerance));
            Assert.That(shades[5], Is.Zero);
        }

        private static IEnumerable<UndergroundRoomPiece> Walls(UndergroundRoomLayout layout)
        {
            return layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Wall
                || piece.Kind == UndergroundRoomPieceKind.Frame || piece.Kind == UndergroundRoomPieceKind.Shaft);
        }

        private static float Distance(UndergroundRoomPiece wall, Vector2 point)
        {
            var local = Local(wall, point);
            return new Vector2(Mathf.Max(0f, Mathf.Abs(local.x) - HalfLength(wall)), local.z).magnitude;
        }

        // The height of the wall's foot beside the point.
        private static float Foot(UndergroundRoomPiece wall, Vector2 point)
        {
            var along = Mathf.Clamp(Local(wall, point).x, -HalfLength(wall), HalfLength(wall));
            return wall.Position.y + (wall.Slope * along / UndergroundRoomMap.CellSize);
        }

        private static Vector3 Local(UndergroundRoomPiece wall, Vector2 point)
        {
            return Quaternion.Euler(0f, -wall.YawDegrees, 0f) * new Vector3(point.x - wall.Position.x, 0f, point.y - wall.Position.z);
        }

        private static float HalfLength(UndergroundRoomPiece wall)
        {
            return UndergroundRoomMap.CellSize * 0.5f * (wall.YawDegrees % 90 == 0 ? 1f : Mathf.Sqrt(2f));
        }
    }
}
