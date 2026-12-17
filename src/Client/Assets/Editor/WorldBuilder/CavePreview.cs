using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // One temporary mesh for the edited room. No scene objects, colliders or asset writes.
    internal sealed class CavePreview : IDisposable
    {
        private readonly Mesh mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
        private readonly Material material = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Color32> colors = new List<Color32>();
        private readonly List<int> indices = new List<int>();
        private readonly Color rock = new Color32(32, 42, 54, 255);
        private const float Size = UndergroundRoomMap.CellSize;

        public CavePreview()
        {
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetInt("_ZWrite", 1);
            material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
        }

        public void Dispose()
        {
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(material);
        }

        public void Draw(Vector3 origin)
        {
            if (material.SetPass(0))
            {
                Graphics.DrawMeshNow(mesh, Matrix4x4.Translate(origin));
            }
        }

        // One batch for the whole drag. Only newly covered cells are tested while dragging.
        public void DrawStroke(Vector3 origin, List<Vector3> cells, Color tint)
        {
            if (cells.Count == 0 || !material.SetPass(0))
            {
                return;
            }

            var a = Vector3.right * (Size * 0.44f);
            var b = Vector3.forward * (Size * 0.44f);
            GL.Begin(GL.QUADS);
            GL.Color(tint);
            foreach (var cell in cells)
            {
                var c = origin + cell;
                GL.Vertex(c - a - b);
                GL.Vertex(c - a + b);
                GL.Vertex(c + a + b);
                GL.Vertex(c + a - b);
            }

            GL.End();
        }

        public static Vector2Int Cell(Vector3 point, int rows)
        {
            return new Vector2Int(Mathf.FloorToInt(point.x / Size), rows - 1 - Mathf.FloorToInt(point.z / Size));
        }

        public static Vector3 Center(Vector2Int p, int rows)
        {
            var center = UndergroundRoomLayout.CellCenter(p, rows);
            return new Vector3(center.x, 0f, center.y);
        }

        public void Rebuild(CaveMapEdit edit, bool relief, bool valid)
        {
            vertices.Clear();
            indices.Clear();
            colors.Clear();
            var grid = edit.Grid;
            var east = Vector3.right * (Size / 2f);
            var north = Vector3.forward * (Size / 2f);
            for (var y = 0; y < grid.Rows; y++)
            {
                for (var x = 0; x < grid.Columns; x++)
                {
                    var p = new Vector2Int(x, y);
                    var center = Center(p, grid.Rows);
                    var kind = grid.Kind(p);
                    var height = relief ? UndergroundRoomLayout.Height(grid.Level(p)) : 0f;
                    var floor = center + Vector3.up * height;
                    var level = grid.Level(p);
                    var shade = Mathf.Abs(level) / (Mathf.Abs(level) + 2f);
                    var color = Color.Lerp(new Color32(113, 162, 153, 255),
                        level < 0 ? new Color32(52, 65, 103, 255) : new Color32(255, 219, 136, 255), shade);
                    if (kind == UndergroundRoomCellKind.Rock || kind == UndergroundRoomCellKind.Half)
                    {
                        Tile(center - Vector3.up * 0.03f, rock);
                    }

                    if (kind == UndergroundRoomCellKind.Rock)
                    {
                        continue;
                    }

                    if (kind == UndergroundRoomCellKind.Half)
                    {
                        var half = grid.OpenHalf(p);
                        var a = half == UndergroundRoomHalf.NorthEast || half == UndergroundRoomHalf.SouthEast ? east : -east;
                        var b = half == UndergroundRoomHalf.NorthEast || half == UndergroundRoomHalf.NorthWest ? north : -north;
                        Triangle(floor + a + b, floor + a - b, floor - a + b, color);
                        continue;
                    }

                    if (kind == UndergroundRoomCellKind.Niche) color = new Color32(255, 176, 55, 255);
                    else if (kind == UndergroundRoomCellKind.Bridge) color = new Color32(178, 132, 89, 255);
                    else if (grid.IsWater(p))
                    {
                        var surface = grid.WaterBodies[grid.WaterBody(p)].Surface;
                        var depth = surface - UndergroundRoomLayout.Height(grid.Level(p));
                        var blue = Color.Lerp(new Color32(79, 205, 244, 255), new Color32(17, 74, 164, 255), depth / 1.5f);
                        if (relief)
                        {
                            Tile(center + Vector3.up * surface, blue);
                        }

                        color = relief ? new Color32(134, 180, 160, 255) : blue;
                    }
                    else if (kind == UndergroundRoomCellKind.Chasm)
                    {
                        Tile(floor, Color.black);
                        foreach (var direction in UndergroundRoomDirections.All)
                        {
                            if (grid.Kind(p + UndergroundRoomDirections.Step(direction)) == UndergroundRoomCellKind.Chasm)
                            {
                                continue;
                            }

                            var normal = UndergroundRoomDirections.Plan(direction);
                            var outward = new Vector3(normal.x, 0f, normal.y) * (Size / 2f);
                            var side = Vector3.Cross(outward, Vector3.up);
                            var edge = floor + outward + Vector3.up * 0.01f;
                            var inner = edge - outward * 0.18f;
                            Quad(edge - side, edge + side, inner + side, inner - side, new Color32(134, 101, 154, 255));
                        }

                        continue;
                    }
                    else if (grid.IsRamp(p)) color = new Color32(224, 172, 110, 255);
                    else if (edit.Mark(p) != '.') color = new Color32(153, 128, 181, 255);

                    if (relief && valid && grid.IsRamp(p))
                    {
                        var direction = UndergroundRoomDirections.Plan(grid.StairDirection(p));
                        var high = new Vector3(direction.x, 0, direction.y);
                        var side = Vector3.Cross(high, Vector3.up);
                        var top = floor + high + Vector3.up * UndergroundRoomLayout.Height(grid.Rise(p));
                        Quad(floor - high - side, floor - high + side, top + side, top - side, color);
                    }
                    else
                    {
                        Tile(floor, color);
                    }

                    if (!relief && grid.IsRamp(p))
                    {
                        var up = UndergroundRoomDirections.Plan(grid.StairDirection(p));
                        var aim = new Vector3(up.x, 0f, up.y);
                        var side = Vector3.Cross(aim, Vector3.up) * 0.42f;
                        var mid = center + Vector3.up * 0.01f;
                        Triangle(mid + aim * 0.7f, mid - aim * 0.4f + side, mid - aim * 0.4f - side, Color.white);
                    }
                }
            }

            if (relief && valid)
            {
                var layout = UndergroundRoomLayout.Create(edit.Map);
                foreach (var ledge in layout.Ledges)
                {
                    var a = new Vector3(ledge.Start.x, 0f, ledge.Start.y);
                    var b = new Vector3(ledge.End.x, 0f, ledge.End.y);
                    Quad(a + Vector3.up * ledge.StartBottom, b + Vector3.up * ledge.EndBottom,
                        b + Vector3.up * ledge.EndTop, a + Vector3.up * ledge.StartTop, new Color32(85, 78, 70, 255));
                }

                foreach (var piece in layout.Pieces)
                {
                    if (piece.Kind != UndergroundRoomPieceKind.Wall)
                    {
                        continue;
                    }

                    var span = Quaternion.Euler(0, piece.YawDegrees, 0) * east * (piece.Name == "WallDiagonal" ? Mathf.Sqrt(2) : 1f);
                    var left = piece.Position - span;
                    var right = piece.Position + span;
                    var top = Vector3.up * 2.5f;
                    Quad(left, right, right + top, left + top, Color.Lerp(rock, Color.gray, 0.25f + Mathf.Abs(span.x) * 0.35f));
                }
            }

            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);

            void Tile(Vector3 c, Color tint)
            {
                Quad(c - east - north, c - east + north, c + east + north, c + east - north, tint);
            }
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint)
        {
            Triangle(a, b, c, tint);
            Triangle(a, c, d, tint);
        }

        private void Triangle(Vector3 a, Vector3 b, Vector3 c, Color tint)
        {
            var first = vertices.Count;
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            for (var i = 0; i < 3; i++)
            {
                indices.Add(first + i);
                colors.Add(tint);
            }
        }
    }
}
