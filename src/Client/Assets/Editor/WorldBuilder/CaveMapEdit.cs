using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // One room in memory. Keep the author's marks, even where the builder infers a diagonal.
    internal sealed partial class CaveMapEdit
    {
        public const int MinimumSize = 12;
        public const int MaximumSize = 128;
        private readonly string text;
        private readonly UndergroundRoomDocument data;
        private readonly HashSet<Vector2Int> protectedCells = new HashSet<Vector2Int>();

        public CaveMapEdit(string path, string json)
        {
            text = json;
            Map = UndergroundRoomMap.Parse(path, json, out data);
            if (Map.Kit != "Cave")
            {
                throw new InvalidOperationException("The brush edits Cave rooms. Masonry uses the room map file.");
            }

            Grid = Map.CreateGrid();
            foreach (var opening in Grid.Openings)
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    protectedCells.Add(opening.First + UndergroundRoomDirections.Step(direction));
                }
            }
        }

        public UndergroundRoomMap Map { get; }
        public UndergroundRoomGrid Grid { get; }
        public string Text => text;
        public bool RoundCorners => data.roundCorners;
        public char Mark(Vector2Int p) => data.rows[p.y][p.x];

        public static string FileName(string id)
        {
            if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, @"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z")
                || Regex.IsMatch(id, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])$"))
            {
                throw new ArgumentException("Use a lower-case room id such as meadow-cave-01.");
            }

            return id + ".json";
        }

        // Try the free strips beside and north of existing rooms before growing the World northward.
        internal static Vector2 FindOrigin(WorldManifestDocument world, float width, float depth)
        {
            var rooms = world.places.Where(p => p.kind == WorldPlaceKinds.Underground).Select(p => p.bounds).ToArray();
            const float gap = WorldPlaceRules.MinimumUndergroundSpacing;
            var xs = new SortedSet<float> { Mathf.Ceil(world.bounds.minimumX) };
            foreach (var room in rooms)
            {
                xs.Add(Mathf.Ceil(room.maximumX + gap));
            }

            var best = new Vector2(0f, float.PositiveInfinity);
            var candidate = new WorldBoundsDocument();
            var ordered = rooms.OrderBy(r => r.maximumZ).ToArray();
            foreach (var x in xs)
            {
                if (x + width > world.bounds.maximumX)
                {
                    continue;
                }

                var z = Mathf.Ceil(world.undergroundStartZ);
                candidate.minimumX = x;
                candidate.maximumX = x + width;
                foreach (var room in ordered)
                {
                    candidate.minimumZ = z;
                    candidate.maximumZ = z + depth;
                    if (UndergroundRoomSync.Distance(room, candidate) < gap)
                    {
                        z = Mathf.Ceil(room.maximumZ + gap);
                    }
                }

                if (z < best.y)
                {
                    best = new Vector2(x, z);
                }
            }

            if (best.y + depth > WorldManifestFormat.MaximumHorizontalCoordinate)
            {
                throw new InvalidOperationException("No space for this room. Try a smaller map.");
            }

            return best;
        }

        public static string Create(WorldManifestDocument world, string id, int columns, int rows, bool hatch,
            Vector2 anchor, UndergroundRoomDirection facing)
        {
            CaveRoomBuild.CheckNewId(world, id);
            if (columns < MinimumSize || rows < MinimumSize || columns > MaximumSize || rows > MaximumSize)
            {
                throw new ArgumentOutOfRangeException(nameof(columns), "Choose 12 to 128 cells on each axis.");
            }

            var origin = FindOrigin(world, columns * UndergroundRoomMap.CellSize, rows * UndergroundRoomMap.CellSize);
            var tree = UndergroundRoomJson.NewObject();
            tree.Set("formatVersion", UndergroundRoomJson.Parse(UndergroundRoomMap.FormatVersion.ToString()));
            tree.Set("kit", UndergroundRoomJson.FromString("Cave"));
            tree.Set("roundCorners", UndergroundRoomJson.Boolean(true));
            var position = UndergroundRoomJson.NewObject();
            position.Set("x", UndergroundRoomJson.Number(origin.x));
            position.Set("z", UndergroundRoomJson.Number(origin.y));
            tree.Set("origin", position);
            var cells = UndergroundRoomJson.NewArray();
            var mid = rows / 2;
            for (var y = 0; y < rows; y++)
            {
                var line = new string('#', columns).ToCharArray();
                var span = Mathf.Abs(y - mid);
                if (span <= 3)
                {
                    for (var x = 1; x <= 8 - Mathf.Max(0, span - 1); x++)
                    {
                        line[x] = '.';
                    }
                }

                if (y == mid)
                {
                    line[0] = hatch ? 'L' : 'F';
                }

                cells.Add(UndergroundRoomJson.FromString(new string(line)));
            }

            tree.Set("rows", cells);
            tree.Set("pieces", UndergroundRoomJson.NewArray());
            var openings = UndergroundRoomJson.NewArray();
            openings.Add(Opening(FreeTransition(world, id, null, hatch), hatch, hatch ? 'L' : 'F', UndergroundRoomDirection.West, anchor, facing));
            tree.Set("openings", openings);
            return tree.Write() + "\n";
        }

        // A transition that nothing in the World uses, by its id or by the name its entrance gets
        // in the scene: a room and a way of another room may differ only in their hyphens.
        private static string FreeTransition(WorldManifestDocument world, string placeId, UndergroundRoomMap map, bool hatch)
        {
            var names = CaveRoomBuild.SceneNames(world);
            if (map != null)
            {
                names.UnionWith(map.Openings.Select(o => o.transition).Concat(map.Drops.Select(d => d.transition))
                    .Select(UndergroundRoomEntrance.GroupName));
            }

            for (var number = map == null ? 1 : 2; ; number++)
            {
                var id = placeId + (number == 1 ? string.Empty : "-" + number) + (hatch ? "-shaft" : "-mouth");
                if (!names.Contains(UndergroundRoomEntrance.GroupName(id)))
                {
                    return id;
                }
            }
        }

        private static UndergroundRoomJson Opening(string transition, bool hatch, char mark, UndergroundRoomDirection toward,
            Vector2 anchor, UndergroundRoomDirection facing)
        {
            var opening = UndergroundRoomJson.NewObject();
            opening.Set("mark", UndergroundRoomJson.FromString(mark.ToString()));
            opening.Set("piece", UndergroundRoomJson.FromString(hatch ? "Shaft" : "Frame"));
            opening.Set("toward", UndergroundRoomJson.FromString(UndergroundRoomDirections.Name(toward)));
            opening.Set("transition", UndergroundRoomJson.FromString(transition));
            opening.Set("surface", Surface(hatch, anchor, facing));
            return opening;
        }

        private static UndergroundRoomJson Surface(bool hatch, Vector2 anchor, UndergroundRoomDirection facing)
        {
            var surface = UndergroundRoomJson.NewObject();
            surface.Set("entrance", UndergroundRoomJson.FromString(hatch ? "Hatch" : "Mouth"));
            surface.Set("x", UndergroundRoomJson.Number(anchor.x));
            surface.Set("z", UndergroundRoomJson.Number(anchor.y));
            surface.Set("facing", UndergroundRoomJson.FromString(UndergroundRoomDirections.Name(facing)));
            return surface;
        }

        // The opening of the transition, or -1 when an undo took it back.
        public int EntranceIndex(string transition)
        {
            for (var index = 0; index < Map.Openings.Count; index++)
            {
                if (Map.Openings[index].transition == transition)
                {
                    return index;
                }
            }

            return -1;
        }

        public string MoveEntrance(int index, Vector2 anchor, UndergroundRoomDirection facing)
        {
            var current = Map.Openings[index].surface?.entrance;
            if (current != "Mouth" && current != "Hatch")
            {
                throw new InvalidOperationException("Only a surface mouth or hatch can be moved.");
            }

            var tree = UndergroundRoomJson.Parse(text);
            tree.Get("openings").Items[index].Set("surface", Surface(current == "Hatch", anchor, facing));
            return Write(tree);
        }

        public string AddEntrance(WorldManifestDocument world, Vector2Int niche, bool hatch, Vector2 anchor,
            UndergroundRoomDirection facing)
        {
            var sides = UndergroundRoomDirections.All.Where(d => Grid.IsFlat(niche - UndergroundRoomDirections.Step(d))).ToArray();
            if (!Grid.Contains(niche) || Mark(niche) != '#' || Wet(niche) || sides.Length != 1)
            {
                throw new InvalidOperationException("Choose a rock cell beside one straight, dry floor edge.");
            }

            var entry = niche - UndergroundRoomDirections.Step(sides[0]);
            if (Mark(entry) != '.' || Wet(entry))
            {
                throw new InvalidOperationException("Leave a plain dry floor cell inside the entrance.");
            }

            var used = string.Concat(data.rows);
            var mark = "FLABCDEFGHIJKLMNOPQRSTUVWXYZ".FirstOrDefault(c => !used.Contains(c));
            if (mark == default)
            {
                throw new InvalidOperationException("The room has no unused entrance letters.");
            }

            var tree = UndergroundRoomJson.Parse(text);
            tree.Get("openings").Add(Opening(FreeTransition(world, Map.PlaceId, Map, hatch), hatch, mark, sides[0], anchor, facing));
            var changes = new Layers(this, tree);
            changes.Set(niche, mark, Grid.Level(entry));
            return changes.Finish(structureChanged: true);
        }

        public string Round(bool enabled)
        {
            if (enabled == RoundCorners)
            {
                return text;
            }

            var tree = UndergroundRoomJson.Parse(text);
            tree.Set("roundCorners", UndergroundRoomJson.Boolean(enabled));
            return Write(tree);
        }

        private bool Wet(Vector2Int p) => data.water != null && data.water.Length > 0 && data.water[p.y][p.x] != '.';

        public bool CanPaint(Vector2Int p, bool fill)
        {
            return p.x > 0 && p.y > 0 && p.x < Grid.Columns - 1 && p.y < Grid.Rows - 1
                && Mark(p) == (fill ? '.' : '#') && !Wet(p) && !protectedCells.Contains(p);
        }

        public int FloorLevel(Vector2Int start)
        {
            if (Grid.IsFlat(start))
            {
                return Grid.Level(start);
            }

            foreach (var d in UndergroundRoomDirections.All)
            {
                var next = start + UndergroundRoomDirections.Step(d);
                if (Grid.IsFlat(next))
                {
                    return Grid.Level(next);
                }
            }

            return 0;
        }

        public string Paint(IEnumerable<Vector2Int> stroke, bool fill, int level)
        {
            return Paint(stroke, fill ? CaveBrush.Fill : CaveBrush.Carve, level);
        }

        private string Write(UndergroundRoomJson tree)
        {
            var body = tree.Write();
            return (text.Contains("\r\n") ? body.Replace("\n", "\r\n") : body) + text.Substring(text.TrimEnd().Length);
        }
    }
}
