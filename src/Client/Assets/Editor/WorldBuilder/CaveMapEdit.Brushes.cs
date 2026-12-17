using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    internal enum CaveBrush { Carve, Fill, Raise, Lower, Level, Ramp, Water, Drain, Chasm, Restore }

    internal sealed partial class CaveMapEdit
    {
        public string Describe(Vector2Int p)
        {
            if (Grid.Kind(p) == UndergroundRoomCellKind.Niche) return "Entrance";
            if (Grid.IsSolid(p)) return "Rock";
            if (Mark(p) == '~') return "Chasm";
            var height = UndergroundRoomLayout.Height(Grid.Level(p));
            var label = height.ToString("0.#") + " m";
            if (Grid.IsWater(p))
            {
                var body = Grid.WaterBodies[Grid.WaterBody(p)];
                return body.Id + "    surface " + body.Surface.ToString("0.##") + " m";
            }

            return Grid.IsRamp(p) ? label + " uphill " + UndergroundRoomDirections.Name(Grid.StairDirection(p)) : label;
        }

        public int Sample(Vector2Int p, CaveBrush brush)
        {
            if (brush == CaveBrush.Water && PondAt(p, out var pond))
            {
                return pond.Bank;
            }

            return FloorLevel(p);
        }

        public bool CanPaint(Vector2Int p, CaveBrush brush, int level)
        {
            if (brush == CaveBrush.Carve || brush == CaveBrush.Fill)
            {
                return CanPaint(p, brush == CaveBrush.Fill);
            }

            if (!Grid.Contains(p) || protectedCells.Contains(p))
            {
                return false;
            }

            if (brush == CaveBrush.Drain)
            {
                return PondAt(p, out _);
            }

            if (Wet(p))
            {
                return false;
            }

            if (brush == CaveBrush.Restore)
            {
                return Mark(p) == '~';
            }

            if (brush == CaveBrush.Level && Grid.IsRamp(p))
            {
                return true;
            }

            if (Mark(p) != '.')
            {
                return false;
            }

            var here = Grid.Level(p);
            switch (brush)
            {
                case CaveBrush.Raise: return here < UndergroundRoomMap.HighestLevel;
                case CaveBrush.Lower: return here > UndergroundRoomMap.LowestCaveLevel;
                case CaveBrush.Level: return here != level;
                case CaveBrush.Ramp: return TryRamp(p, out _, out _);
                case CaveBrush.Chasm: return CanCut(p, here, false);
                case CaveBrush.Water: return here == level && level >= UndergroundRoomMap.LowestCaveLevel + PondDepth
                    && CanCut(p, here, true);
                default: return false;
            }
        }

        // A bank can overlook water, but a chasm's curb needs an even rim.
        private bool CanCut(Vector2Int p, int level, bool water)
        {
            foreach (var direction in UndergroundRoomDirections.All)
            {
                var other = p + UndergroundRoomDirections.Step(direction);
                if (Grid.IsSolid(other))
                {
                    continue;
                }

                if (Wet(other))
                {
                    if (water && PondAt(other, out var pond) && pond.Bank == level)
                    {
                        continue;
                    }

                    return false;
                }

                var neighbor = Mark(other);
                if (!water && neighbor == '~' && Grid.Level(other) == level)
                {
                    continue;
                }

                if ((!Grid.IsFlat(other) && neighbor != '.') || (water ? Grid.Level(other) < level : Grid.Level(other) != level))
                {
                    return false;
                }
            }

            return true;
        }

        private bool TryRamp(Vector2Int p, out char mark, out int low)
        {
            foreach (var direction in UndergroundRoomDirections.All)
            {
                var step = UndergroundRoomDirections.Step(direction);
                var from = p - step;
                var to = p + step;
                if (!DryFloor(from) || !DryFloor(to))
                {
                    continue;
                }

                low = Grid.Level(from);
                var high = Grid.Level(to);
                // Use the lower row only, even when a wide stroke spans both sides of the step.
                if (Grid.Level(p) == low && high > low && high <= low + 2)
                {
                    mark = UndergroundRoomDirections.Name(direction)[0];
                    return true;
                }
            }

            mark = default;
            low = 0;
            return false;
        }

        private bool DryFloor(Vector2Int p) => Grid.Contains(p) && Mark(p) == '.' && !Wet(p);

        public string Paint(IEnumerable<Vector2Int> stroke, CaveBrush brush, int level)
        {
            var cells = stroke.Where(p => CanPaint(p, brush, level)).ToArray();
            if (cells.Length == 0)
            {
                return text;
            }

            var tree = UndergroundRoomJson.Parse(text);
            var changes = new Layers(this, tree);
            if (brush == CaveBrush.Water || brush == CaveBrush.Drain)
            {
                return PaintWater(changes, tree, cells, brush == CaveBrush.Drain, level);
            }

            foreach (var p in cells)
            {
                var here = Grid.Level(p);
                switch (brush)
                {
                    case CaveBrush.Carve:
                    case CaveBrush.Level:
                        changes.Set(p, '.', level);
                        break;
                    case CaveBrush.Fill: changes.Set(p, '#', 0); break;
                    case CaveBrush.Raise: changes.Set(p, '.', here + 1); break;
                    case CaveBrush.Lower: changes.Set(p, '.', here - 1); break;
                    case CaveBrush.Chasm: changes.Set(p, '~', here); break;
                    case CaveBrush.Restore: changes.Set(p, '.', here); break;
                    case CaveBrush.Ramp:
                        if (TryRamp(p, out var direction, out var low))
                        {
                            changes.Set(p, direction, low);
                        }

                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(brush));
                }
            }

            return changes.Finish();
        }

        // Accumulate one stroke by row. Only a new layer or a changed body list needs a full write.
        private sealed class Layers
        {
            private readonly CaveMapEdit edit;
            private readonly UndergroundRoomJson tree;
            private readonly Dictionary<(string Layer, int Row), char[]> lines = new Dictionary<(string, int), char[]>();

            public Layers(CaveMapEdit edit, UndergroundRoomJson tree)
            {
                this.edit = edit;
                this.tree = tree;
            }

            public void Set(Vector2Int p, char mark, int level, char water = '.')
            {
                Put("rows", p, edit.data.rows[p.y], mark);
                Put("levels", p, Line(edit.data.levels, p.y), UndergroundRoomMap.LevelMark(level));
                Put("water", p, Line(edit.data.water, p.y), water);
            }

            private static string Line(string[] layer, int row) => layer == null || layer.Length == 0 ? null : layer[row];
            private static char Empty(string layer) => layer == "levels" ? '0' : '.';

            private void Put(string layer, Vector2Int p, string original, char value)
            {
                var key = (layer, p.y);
                if (!lines.TryGetValue(key, out var line))
                {
                    if ((original == null ? Empty(layer) : original[p.x]) == value)
                    {
                        return;
                    }

                    line = (original ?? new string(Empty(layer), edit.Grid.Columns)).ToCharArray();
                    lines.Add(key, line);
                }

                line[p.x] = value;
            }

            public string Finish(bool structureChanged = false)
            {
                var edits = new List<(int Start, int Length, string Value)>();
                foreach (var pair in lines)
                {
                    var (name, row) = pair.Key;
                    var layer = tree.Get(name);
                    if (layer == null || layer.Items.Count == 0)
                    {
                        layer = UndergroundRoomJson.NewArray();
                        var blank = UndergroundRoomJson.FromString(new string(Empty(name), edit.Grid.Columns));
                        for (var y = 0; y < edit.Grid.Rows; y++)
                        {
                            layer.Add(blank);
                        }

                        tree.Set(name, layer);
                        structureChanged = true;
                    }

                    var previous = layer.Items[row];
                    layer.ReplaceString(row, new string(pair.Value));
                    edits.Add((previous.StringStart, previous.Text.Length, layer.Items[row].Text));
                }

                if (structureChanged)
                {
                    return edit.Write(tree);
                }

                var output = new StringBuilder(edit.text.Length);
                var offset = 0;
                foreach (var change in edits.OrderBy(e => e.Start))
                {
                    output.Append(edit.text, offset, change.Start - offset);
                    output.Append(change.Value);
                    offset = change.Start + change.Length;
                }

                return output.Append(edit.text, offset, edit.text.Length - offset).ToString();
            }
        }
    }
}
