using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    internal sealed partial class CaveMapEdit
    {
        private const int PondDepth = 2;
        private const float WaterDepth = 0.65f;
        private Dictionary<char, Pond> ponds;

        private sealed class Pond
        {
            public int Bank;
            public readonly List<Vector2Int> Cells = new List<Vector2Int>();
        }

        // Only edit simple brush ponds. A linked lake, waterfall, water wall, bridge or custom
        // bed needs the full map workflow, even if its author reused a generated name.
        private Dictionary<char, Pond> FindPonds()
        {
            var result = new Dictionary<char, Pond>();
            foreach (var body in data.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>())
            {
                if (body.kind == "Lake" && Regex.IsMatch(body.id, @"^pond-[1-9][0-9]*\z"))
                {
                    var bed = Mathf.RoundToInt((body.surface - WaterDepth) / UndergroundRoomMap.LevelHeight);
                    if (Mathf.Approximately(UndergroundRoomLayout.Height(bed) + WaterDepth, body.surface)
                        && bed + PondDepth <= UndergroundRoomMap.HighestLevel)
                    {
                        result.Add(body.mark[0], new Pond { Bank = bed + PondDepth });
                    }
                }
            }

            foreach (var body in data.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>())
            {
                if (!string.IsNullOrEmpty(body.to))
                {
                    result.Remove(body.to[0]);
                }
            }

            foreach (var wall in data.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>())
            {
                result.Remove(wall.body[0]);
            }

            for (var y = 0; result.Count > 0 && y < Grid.Rows; y++)
            {
                for (var x = 0; x < Grid.Columns; x++)
                {
                    var mark = data.water[y][x];
                    if (!result.TryGetValue(mark, out var pond))
                    {
                        continue;
                    }

                    var p = new Vector2Int(x, y);
                    if (Grid.Level(p) != pond.Bank - PondDepth || (Mark(p) != '.' && !Grid.IsRamp(p)))
                    {
                        result.Remove(mark);
                        continue;
                    }

                    pond.Cells.Add(p);
                }
            }

            return result;
        }

        private bool PondAt(Vector2Int p, out Pond pond)
        {
            pond = null;
            return Grid.IsWater(p) && (ponds ??= FindPonds()).TryGetValue(data.water[p.y][p.x], out pond);
        }

        private string PaintWater(Layers changes, UndergroundRoomJson tree, Vector2Int[] cells, bool drain, int bank)
        {
            var touched = new HashSet<char>();
            var wet = new HashSet<Vector2Int>();
            var exposed = new HashSet<Vector2Int>();
            foreach (var cell in cells)
            {
                if (drain)
                {
                    touched.Add(data.water[cell.y][cell.x]);
                    exposed.Add(cell);
                    continue;
                }

                wet.Add(cell);
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var next = cell + UndergroundRoomDirections.Step(direction);
                    if (PondAt(next, out _))
                    {
                        touched.Add(data.water[next.y][next.x]);
                    }
                }
            }

            foreach (var mark in touched)
            {
                var pond = ponds[mark];
                foreach (var p in pond.Cells)
                {
                    if (exposed.Contains(p))
                    {
                        changes.Set(p, '.', pond.Bank);
                    }
                    else
                    {
                        wet.Add(p);
                    }
                }
            }

            var bodies = tree.Get("waterBodies")?.Items.ToList() ?? new List<UndergroundRoomJson>();
            var usedMarks = new HashSet<char>(bodies.Select(b => b.Get("mark").StringValue[0]));
            var usedNames = new HashSet<string>(bodies.Select(b => UndergroundRoomBuilder.PascalCase(b.Get("id").StringValue)),
                StringComparer.OrdinalIgnoreCase);
            foreach (var wall in data.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>())
            {
                usedMarks.Add(wall.mark[0]);
            }

            // Reuse an existing id for the largest surviving part of a split pond.
            var unused = new HashSet<char>(touched);
            var originalCount = bodies.Count;
            foreach (var part in ConnectedParts(wet).OrderByDescending(part => part.Count))
            {
                var existing = part.Where(Grid.IsWater).Select(p => data.water[p.y][p.x]).ToArray();
                var rim = existing.Length > 0 ? ponds[existing[0]].Bank : bank;
                if (drain && part.Count == 1)
                {
                    // A lone wet cell cannot hold both a bed and a way out.
                    changes.Set(part[0], '.', rim);
                    continue;
                }

                var bed = rim - PondDepth;
                var mark = existing.FirstOrDefault(unused.Contains);
                if (mark == default)
                {
                    mark = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ".FirstOrDefault(c => !usedMarks.Contains(c));
                    if (mark == default)
                    {
                        throw new InvalidOperationException("No free water marks in this room. Join ponds or drain one first.");
                    }

                    usedMarks.Add(mark);
                    var number = 1;
                    string id;
                    do
                    {
                        id = "pond-" + number++;
                    }
                    while (!usedNames.Add(UndergroundRoomBuilder.PascalCase(id)));

                    var body = UndergroundRoomJson.NewObject();
                    body.Set("id", UndergroundRoomJson.FromString(id));
                    body.Set("mark", UndergroundRoomJson.FromString(mark.ToString()));
                    body.Set("kind", UndergroundRoomJson.FromString("Lake"));
                    body.Set("surface", UndergroundRoomJson.Number(UndergroundRoomLayout.Height(bed) + WaterDepth));
                    bodies.Add(body);
                }
                else
                {
                    unused.Remove(mark);
                }

                foreach (var p in part)
                {
                    changes.Set(p, '.', bed, mark);
                }

                AddBeach(changes, part, wet, exposed, mark, rim);
            }

            if (unused.Count == 0 && bodies.Count == originalCount)
            {
                return changes.Finish();
            }

            var declarations = UndergroundRoomJson.NewArray();
            foreach (var body in bodies.Where(b => !unused.Contains(b.Get("mark").StringValue[0])))
            {
                declarations.Add(body);
            }

            tree.Set("waterBodies", declarations);
            return changes.Finish(structureChanged: true);
        }

        private void AddBeach(Layers changes, List<Vector2Int> part, HashSet<Vector2Int> wet,
            HashSet<Vector2Int> exposed, char mark, int rim)
        {
            bool Landing(Vector2Int p) => !wet.Contains(p) && (exposed.Contains(p)
                || (DryFloor(p) && Grid.Level(p) == rim));

            foreach (var cell in part)
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var step = UndergroundRoomDirections.Step(direction);
                    if (wet.Contains(cell - step) && Landing(cell + step))
                    {
                        changes.Set(cell, UndergroundRoomDirections.Name(direction)[0], rim - PondDepth, mark);
                        return;
                    }
                }
            }

            // A single click still needs a second cell for a way out.
            if (part.Count == 1)
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var step = UndergroundRoomDirections.Step(direction);
                    var p = part[0] + step;
                    if (Landing(p) && !protectedCells.Contains(p) && Landing(p + step)
                        && CanCut(p, rim, true))
                    {
                        changes.Set(p, UndergroundRoomDirections.Name(direction)[0], rim - PondDepth, mark);
                        return;
                    }
                }
            }

            throw new InvalidOperationException("Leave a straight shore with two pond cells and a dry landing, or drain the whole pond.");
        }

        private static IEnumerable<List<Vector2Int>> ConnectedParts(HashSet<Vector2Int> wet)
        {
            var visited = new HashSet<Vector2Int>();
            var queue = new Queue<Vector2Int>();
            foreach (var seed in wet.OrderBy(p => p.y).ThenBy(p => p.x))
            {
                if (!visited.Add(seed))
                {
                    continue;
                }

                var part = new List<Vector2Int>();
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    var p = queue.Dequeue();
                    part.Add(p);
                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        var next = p + UndergroundRoomDirections.Step(direction);
                        if (wet.Contains(next) && visited.Add(next))
                        {
                            queue.Enqueue(next);
                        }
                    }
                }

                yield return part;
            }
        }
    }
}
