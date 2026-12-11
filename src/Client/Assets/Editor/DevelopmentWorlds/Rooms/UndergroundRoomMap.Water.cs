using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The water of a room's map: the water layer, its bodies, and the water rules, as Underground
    // Room Maps in content/README.md numbers them.
    internal sealed partial class UndergroundRoomMap
    {
        private const string LakeKind = "Lake";
        private const string RiverKind = "River";

        private static readonly string[] WaterBodyKeys = { "mark", "id", "kind", "surface", "to", "speed" };

        // The water bodies whose entry in the file gives a speed, which JsonUtility reads as 0 when
        // it is left out, and whether an entry leaves out its surface.
        private readonly HashSet<int> waterSpeedsGiven = new HashSet<int>();
        private bool waterSurfaceMissing;

        private void ReadWaterKeys(UndergroundRoomJson tree)
        {
            ReadEntries(tree, "waterBodies", "a water body", WaterBodyKeys, (index, entry, mark) =>
            {
                if (entry.Has("speed"))
                {
                    waterSpeedsGiven.Add(index);
                }

                if (!entry.Has("surface"))
                {
                    fileErrors.Add(Error("waterBodies[" + Index(index) + "].surface is missing; it is the height of the water in meters."));
                    waterSurfaceMissing = true;
                }
            });
        }

        // Water rule 1: every body is declared once with a mark, a valid and unique id, a kind, and
        // for a River the body it flows into and a speed above 0, the rivers flow into no ring,
        // every mark of the water layer is declared, and every body stands in a cell. The builder
        // names a body's objects and meshes by its id in Pascal case, so those names are unique
        // too, ignoring case, as file names on Windows are. Returns whether the grid's water can
        // be read.
        private bool CheckWaterDeclarations(List<string> errors)
        {
            var bodies = document.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>();
            var layer = document.water;
            if (bodies.Length == 0 && !Given(layer))
            {
                return true;
            }

            var ready = !waterSurfaceMissing;
            var marks = new Dictionary<char, int>();
            for (var index = 0; index < bodies.Length; index++)
            {
                var body = bodies[index];
                if (body == null)
                {
                    errors.Add(Error("waterBodies[" + Index(index) + "] is empty."));
                    ready = false;
                    continue;
                }

                if (body.mark == null || body.mark.Length != 1 || !IsAsciiLetter(body.mark[0]))
                {
                    errors.Add(Error("the mark '" + body.mark + "' of waterBodies[" + Index(index) + "] must be one ASCII letter."));
                    ready = false;
                }
                else if (marks.ContainsKey(body.mark[0]))
                {
                    errors.Add(Error("the water mark '" + body.mark + "' is declared more than once."));
                    ready = false;
                }
                else
                {
                    marks.Add(body.mark[0], index);
                }
            }

            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new Dictionary<string, UndergroundRoomWaterBodyDocument>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in marks)
            {
                var body = bodies[entry.Value];
                var name = "the water body '" + body.mark + "'";
                if (!IsValidWaterId(body.id))
                {
                    errors.Add(Error(name + " has the id '" + body.id + "'; an id is lowercase letters and digits in parts joined by single dashes, "
                        + "and the body's id in the World, " + PlaceId + "-<id>, is at most "
                        + CollisionWaterSurface.MaximumBodyIdLength.ToString(CultureInfo.InvariantCulture) + " characters long."));
                }
                else if (ids.TryGetValue(body.id, out var first))
                {
                    errors.Add(Error(name + " has the id '" + body.id + "', which the water body '" + first + "' has already."));
                }
                else if (names.TryGetValue(UndergroundRoomBuilder.PascalCase(body.id), out var other))
                {
                    errors.Add(Error(name + " has the id '" + body.id + "', whose name for its objects and meshes, "
                        + UndergroundRoomBuilder.PascalCase(body.id) + ", is the name " + UndergroundRoomBuilder.PascalCase(other.id) + " of the id '"
                        + other.id + "' of the water body '" + other.mark + "' when case is ignored; the ids of a room's water give names that "
                        + "differ in more than case."));
                }
                else
                {
                    ids.Add(body.id, body.mark);
                    names.Add(UndergroundRoomBuilder.PascalCase(body.id), body);
                }

                if (!TryParseWaterKind(body.kind, out var kind))
                {
                    errors.Add(Error(name + " is of the kind '" + body.kind + "'; kind is " + LakeKind + " or " + RiverKind + "."));
                    ready = false;
                    continue;
                }

                var speedGiven = waterSpeedsGiven.Contains(entry.Value) || body.speed != 0f;
                if (kind == WaterBodyKind.Lake)
                {
                    if (!string.IsNullOrEmpty(body.to))
                    {
                        errors.Add(Error("the " + LakeKind + " '" + body.mark + "' flows into '" + body.to + "', but only a " + RiverKind + " flows into another body."));
                        ready = false;
                    }

                    if (speedGiven)
                    {
                        errors.Add(Error("the " + LakeKind + " '" + body.mark + "' has a speed, which only a " + RiverKind + " has."));
                    }

                    continue;
                }

                var river = "the " + RiverKind + " '" + body.mark + "'";
                if (string.IsNullOrEmpty(body.to))
                {
                    errors.Add(Error(river + " names no body it flows into; to is the mark of that body."));
                    ready = false;
                }
                else if (body.to.Length != 1 || !marks.ContainsKey(body.to[0]))
                {
                    errors.Add(Error(river + " flows into '" + body.to + "', which is the mark of no water body."));
                    ready = false;
                }
                else if (body.to[0] == body.mark[0])
                {
                    errors.Add(Error(river + " flows into itself."));
                    ready = false;
                }

                if (speedGiven && !(body.speed > 0f))
                {
                    errors.Add(Error(river + " has the speed " + Meters(body.speed) + "/s; a " + RiverKind + "'s speed is above 0."));
                }
            }

            if (ready)
            {
                CheckWaterRings(bodies, marks, errors, ref ready);
            }

            var standing = new HashSet<char>();
            if (Given(layer))
            {
                for (var row = 0; row < layer.Length; row++)
                {
                    var line = layer[row] ?? string.Empty;
                    for (var column = 0; column < line.Length; column++)
                    {
                        var character = line[column];
                        var cell = new Vector2Int(column, row);
                        if (character == '.')
                        {
                            continue;
                        }

                        if (!IsAsciiLetter(character))
                        {
                            errors.Add(UnknownCharacter("water", character, cell));
                            ready = false;
                        }
                        else if (!marks.ContainsKey(character))
                        {
                            if (standing.Add(character))
                            {
                                errors.Add(Error("the water mark '" + character + "' at " + CellName(cell) + " is declared in none of waterBodies."));
                            }

                            ready = false;
                        }
                        else
                        {
                            standing.Add(character);
                        }
                    }
                }
            }

            foreach (var mark in marks.Keys)
            {
                if (!standing.Contains(mark))
                {
                    errors.Add(Error("the water body '" + mark + "' is declared but stands in no cell of water."));
                    ready = false;
                }
            }

            return ready;
        }

        // No river flows on through other rivers back into itself.
        private void CheckWaterRings(UndergroundRoomWaterBodyDocument[] bodies, Dictionary<char, int> marks, List<string> errors, ref bool ready)
        {
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in marks)
            {
                var visited = new List<int> { entry.Value };
                var current = entry.Value;
                while (TryParseWaterKind(bodies[current].kind, out var kind) && kind == WaterBodyKind.River)
                {
                    var next = marks[bodies[current].to[0]];
                    if (next == entry.Value)
                    {
                        var ring = new List<string>();
                        foreach (var index in visited)
                        {
                            ring.Add("'" + bodies[index].mark + "'");
                        }

                        ring.Sort(StringComparer.Ordinal);
                        if (reported.Add(string.Join(",", ring)))
                        {
                            errors.Add(Error("the " + RiverKind + "s " + UndergroundRoomText.List(ring, "and")
                                + " flow into each other in a ring; the water of every river ends in a body that flows into none."));
                        }

                        ready = false;
                        break;
                    }

                    if (visited.Contains(next))
                    {
                        break;
                    }

                    visited.Add(next);
                    current = next;
                }
            }
        }

        // The bodies of a map whose file passes the first checks of Validate(), in the order of
        // waterBodies.
        private List<UndergroundRoomWaterBody> CreateWaterBodies()
        {
            var documents = document.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>();
            var bodies = new List<UndergroundRoomWaterBody>();
            for (var index = 0; index < documents.Length; index++)
            {
                var body = documents[index];
                TryParseWaterKind(body.kind, out var kind);
                var to = -1;
                if (kind == WaterBodyKind.River)
                {
                    to = Array.FindIndex(documents, candidate => candidate.mark[0] == body.to[0]);
                }

                var speedGiven = waterSpeedsGiven.Contains(index) || body.speed != 0f;
                var speed = kind != WaterBodyKind.River ? 0f : speedGiven ? body.speed : UndergroundRoomWater.DefaultRiverSpeed;
                bodies.Add(new UndergroundRoomWaterBody(body.mark[0], body.id, BodyId(body.id), kind, body.surface, to, speed));
            }

            return bodies;
        }

        // The index of every cell's body, or -1.
        private int[,] WaterCells(List<UndergroundRoomWaterBody> bodies)
        {
            var rows = document.rows;
            var cells = new int[rows[0].Length, rows.Length];
            for (var row = 0; row < rows.Length; row++)
            {
                for (var column = 0; column < rows[0].Length; column++)
                {
                    var mark = Given(document.water) ? document.water[row][column] : '.';
                    cells[column, row] = mark == '.' ? -1 : bodies.FindIndex(body => body.Mark == mark);
                }
            }

            return cells;
        }

        // The body's id in the World.
        private string BodyId(string id)
        {
            return PlaceId + "-" + id;
        }

        // An id of lowercase letters and digits in parts joined by single dashes, whose id in the
        // World is valid, so its name in Pascal case drops no empty part.
        private bool IsValidWaterId(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            var partStarts = true;
            foreach (var character in id)
            {
                if (character == '-')
                {
                    if (partStarts)
                    {
                        return false;
                    }

                    partStarts = true;
                }
                else if (character >= 'a' && character <= 'z' || character >= '0' && character <= '9')
                {
                    partStarts = false;
                }
                else
                {
                    return false;
                }
            }

            return !partStarts && CollisionWaterSurface.IsValidBodyId(BodyId(id));
        }

        private static bool TryParseWaterKind(string kind, out WaterBodyKind parsed)
        {
            parsed = string.Equals(kind, RiverKind, StringComparison.Ordinal) ? WaterBodyKind.River : WaterBodyKind.Lake;
            return string.Equals(kind, LakeKind, StringComparison.Ordinal) || string.Equals(kind, RiverKind, StringComparison.Ordinal);
        }

        // Water rules 2 to 8 on the grid. Rule 2 decides where water may lie at all, so the others
        // wait until it holds.
        private void CheckWater(UndergroundRoomGrid grid, List<string> errors)
        {
            if (grid.WaterBodies.Count == 0 || !CheckWaterCells(grid, errors))
            {
                return;
            }

            CheckWaterConnected(grid, errors);
            CheckWaterBelowSurface(grid, errors);
            CheckWaterStaysIn(grid, errors);
            CheckRivers(grid, errors);
            CheckWaterExits(grid, errors);
            CheckDeepBanks(grid, errors);
        }

        // Water rule 2: water lies on a flat cell without a piece or on a ramp cell; never on a
        // piece's cell, rock, a stair piece's cell, a half cell, a chasm or bridge cell, an
        // opening's cells or its entry cell, or a drop's cell. Returns whether every water cell
        // lies where it may.
        private bool CheckWaterCells(UndergroundRoomGrid grid, List<string> errors)
        {
            var valid = true;
            foreach (var cell in WaterCellsOf(grid))
            {
                var ground = ForbiddenGround(grid, cell);
                if (ground != null)
                {
                    errors.Add(Error(WaterName(grid, cell) + " lies on " + ground + "; water lies on a flat cell without a piece or on a ramp cell."));
                    valid = false;
                }
            }

            return valid;
        }

        // What the water cell lies on where water may not lie, or null.
        private string ForbiddenGround(UndergroundRoomGrid grid, Vector2Int cell)
        {
            foreach (var opening in grid.Openings)
            {
                if (opening.Entry == cell)
                {
                    return "the entry cell of the opening '" + opening.Mark + "'";
                }
            }

            foreach (var drop in Drops)
            {
                if (DropCell(drop) == cell)
                {
                    return "the cell of the drop '" + drop.mark + "'";
                }
            }

            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Floor:
                    return null;
                case UndergroundRoomCellKind.Prop:
                    return "the cell of the piece '" + document.rows[cell.y][cell.x] + "'";
                case UndergroundRoomCellKind.Stair:
                    return grid.Kit.HasRamps ? null : "a stair piece's cell";
                case UndergroundRoomCellKind.Rock:
                    return "rock";
                case UndergroundRoomCellKind.Half:
                    return "a half cell";
                case UndergroundRoomCellKind.Chasm:
                    return "a chasm cell";
                case UndergroundRoomCellKind.Bridge:
                    return "a bridge cell";
                default:
                    return "a cell of the opening '" + grid.Opening(cell).Mark + "'";
            }
        }

        // Water rule 3: the cells of one body are connected along their edges.
        private void CheckWaterConnected(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var index = 0; index < grid.WaterBodies.Count; index++)
            {
                var cells = WaterCellsOf(grid).FindAll(cell => grid.WaterBody(cell) == index);
                var reached = new HashSet<Vector2Int> { cells[0] };
                var queue = new Queue<Vector2Int>(reached);
                while (queue.Count > 0)
                {
                    var cell = queue.Dequeue();
                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        var neighbor = cell + UndergroundRoomDirections.Step(direction);
                        if (grid.WaterBody(neighbor) == index && reached.Add(neighbor))
                        {
                            queue.Enqueue(neighbor);
                        }
                    }
                }

                var apart = cells.Find(cell => !reached.Contains(cell));
                if (reached.Count < cells.Count)
                {
                    errors.Add(Error("the water body '" + grid.WaterBodies[index].Mark + "' at " + CellName(apart)
                        + " lies apart from its cell at " + CellName(cells[0]) + "; the cells of a body are connected along their edges."));
                }
            }
        }

        // Water rule 4: every flat water cell lies below its body's surface, and every ramp water
        // cell has its low end below it.
        private void CheckWaterBelowSurface(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var cell in WaterCellsOf(grid))
            {
                var surface = grid.WaterBodies[grid.WaterBody(cell)].Surface;
                var floor = UndergroundRoomLayout.Height(grid.Level(cell));
                if (floor < surface - UndergroundRoomWater.SurfaceTolerance)
                {
                    continue;
                }

                var what = grid.IsRamp(cell) ? "the low end of its ramp at " : "its floor at ";
                errors.Add(Error(WaterName(grid, cell) + " has " + what + Meters(floor) + ", not below the body's surface at "
                    + Meters(surface) + "; lower the floor or raise the surface."));
            }
        }

        // Water rule 5: the water stays in. Along every edge between a cell of a body and an open
        // cell outside it, the other cell's floor lies at both ends of the edge at least
        // UndergroundRoomWater.BankHeightAboveSurface above the surface, so a baked deep water edge
        // never stands above a floor beside the water. The edges of a junction, to a body of the
        // same surface, and of a waterfall, from a river into the lower body it flows into, have
        // water on both sides. No water borders a chasm, a bridge, or a stair piece. Two bodies
        // that touch at a corner lie at the same surface or at least UndergroundRoomWater.MinimumFall
        // apart, as rule 6 asks of a fall, since the World Builder's validation requires two
        // surfaces that touch within WaterValidation.MeetingHeight to agree.
        private void CheckWaterStaysIn(UndergroundRoomGrid grid, List<string> errors)
        {
            var bodies = grid.WaterBodies;
            foreach (var cell in WaterCellsOf(grid))
            {
                var index = grid.WaterBody(cell);
                var body = bodies[index];
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = cell + UndergroundRoomDirections.Step(direction);
                    var other = grid.WaterBody(neighbor);
                    if (grid.IsSolid(neighbor) || other == index)
                    {
                        continue;
                    }

                    var forbidden = ForbiddenNeighbor(grid, neighbor);
                    if (forbidden != null)
                    {
                        errors.Add(Error(WaterName(grid, cell) + " borders " + forbidden + " at " + CellName(neighbor)
                            + "; water borders no chasm, bridge, or stair piece."));
                        continue;
                    }

                    if (other >= 0 && (UndergroundRoomWater.IsJunction(body, bodies[other]) || UndergroundRoomWater.IsWaterfallEdge(bodies, index, other)))
                    {
                        continue;
                    }

                    grid.EdgeLevels(neighbor, UndergroundRoomDirections.Opposite(direction), out var start, out var end);
                    var floor = UndergroundRoomLayout.Height(Math.Min(start, end));
                    var lowest = body.Surface + UndergroundRoomWater.BankHeightAboveSurface;
                    if (floor >= lowest - UndergroundRoomWater.SurfaceTolerance)
                    {
                        continue;
                    }

                    errors.Add(Error(WaterName(grid, cell) + " would run out over " + CellName(neighbor) + ", whose floor beside it lies at "
                        + Meters(floor) + "; a floor beside water lies at least " + Meters(UndergroundRoomWater.BankHeightAboveSurface)
                        + " above its surface at " + Meters(body.Surface) + ". Mark that cell as water of the body, raise its floor there to at least "
                        + Meters(lowest) + ", or lower the surface to at most " + Meters(floor - UndergroundRoomWater.BankHeightAboveSurface) + "."));
                }

                // The two corners toward the next row, so each pair of cells is checked once.
                foreach (var corner in new[] { new Vector2Int(-1, 1), new Vector2Int(1, 1) })
                {
                    var diagonal = cell + corner;
                    var other = grid.WaterBody(diagonal);
                    if (other < 0 || other == index)
                    {
                        continue;
                    }

                    var apart = Mathf.Abs(body.Surface - bodies[other].Surface);
                    if (apart > UndergroundRoomWater.SurfaceTolerance && apart < UndergroundRoomWater.MinimumFall - UndergroundRoomWater.SurfaceTolerance)
                    {
                        errors.Add(Error(WaterName(grid, cell) + " touches " + WaterName(grid, diagonal) + " at a corner, where their surfaces at "
                            + Meters(body.Surface) + " and " + Meters(bodies[other].Surface) + " meet; two bodies that touch lie at the same surface or at least "
                            + Meters(UndergroundRoomWater.MinimumFall) + " apart."));
                    }
                }
            }
        }

        // A chasm, a bridge, or a stair piece's cell, as water rule 5 names it, or null.
        private static string ForbiddenNeighbor(UndergroundRoomGrid grid, Vector2Int cell)
        {
            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Chasm:
                    return "the chasm cell";
                case UndergroundRoomCellKind.Bridge:
                    return "the bridge cell";
                case UndergroundRoomCellKind.StairDown:
                    return "the stair piece's cell";
                case UndergroundRoomCellKind.Stair:
                    return grid.Kit.HasRamps ? null : "the stair piece's cell";
                default:
                    return null;
            }
        }

        // Water rule 6: a River touches the body it flows into, which lies no higher. It meets that
        // body at the same surface, or falls at least UndergroundRoomWater.MinimumFall into it over
        // edges that form one straight unbroken run, and its water lands on a cell of that body,
        // where the layout's fall lands.
        private void CheckRivers(UndergroundRoomGrid grid, List<string> errors)
        {
            var bodies = grid.WaterBodies;
            for (var index = 0; index < bodies.Count; index++)
            {
                var river = bodies[index];
                if (!river.IsRiver)
                {
                    continue;
                }

                var name = "the " + RiverKind + " '" + river.Mark + "'";
                var to = bodies[river.To];
                if (UndergroundRoomWater.MouthEdges(grid, index).Count == 0)
                {
                    errors.Add(Error(name + " touches no cell of the body '" + to.Mark + "' it flows into; a river shares an edge with that body."));
                    continue;
                }

                var fall = river.Surface - to.Surface;
                if (fall < -UndergroundRoomWater.SurfaceTolerance)
                {
                    errors.Add(Error(name + " flows into '" + to.Mark + "', whose surface at " + Meters(to.Surface) + " lies above its own at "
                        + Meters(river.Surface) + "; a river flows into a body at its level or falls into a lower one."));
                }
                else if (fall > UndergroundRoomWater.SurfaceTolerance && fall < UndergroundRoomWater.MinimumFall - UndergroundRoomWater.SurfaceTolerance)
                {
                    errors.Add(Error(name + " falls only " + Meters(fall) + " into '" + to.Mark + "'; a river meets the body it flows into at its level or falls at least "
                        + Meters(UndergroundRoomWater.MinimumFall) + "."));
                }
                else if (UndergroundRoomWater.Falls(bodies, index, river.To))
                {
                    if (!UndergroundRoomWater.TryFindFallRun(grid, index, out var run, out var problem))
                    {
                        errors.Add(Error(name + " falls into '" + to.Mark + "' over edges that are not one straight unbroken run: " + problem + "."));
                        continue;
                    }

                    var waterfall = UndergroundRoomWater.Fall(grid, river, to, run);
                    var landing = UndergroundRoomWater.CellAt(grid, waterfall.Landing);
                    if (grid.WaterBody(landing) != river.To)
                    {
                        errors.Add(Error(name + " falls " + Meters(fall) + " into '" + to.Mark + "' and lands "
                            + Meters(Vector2.Distance(waterfall.Lip, waterfall.Landing)) + " out from its lip, over " + CellName(landing) + ", which is no cell of '"
                            + to.Mark + "'; a waterfall lands on the body it falls into, so give that body cells there or let the river fall less."));
                    }
                }
            }
        }

        // Water rule 7: nobody gets stuck in the water. From every water cell a walker reaches dry
        // floor that the openings reach, by steps between neighboring open cells where the next
        // cell's floor along their edge lies at both ends no higher than the cell's own, a level
        // walk or a drop, and that the deep water lets through, as CanWade says. This rests on a
        // character's step height, the shared simulation's CharacterCollisionSettings.Default.StepHeight
        // of 0.35 m, being less than a level, 0.5 m, so no character climbs a ledge of a level out
        // of the water. On a ramp whose water reaches WaterRules.BlockDepth only at its low end, a
        // walker may stand above that depth, so the walk starts there from the shallower part.
        private void CheckWaterExits(UndergroundRoomGrid grid, List<string> errors)
        {
            var entries = Entries(grid);
            if (entries.Count == 0)
            {
                return;
            }

            var reached = Reach(grid, entries, entries.ConvertAll(opening => opening.Entry));
            var leaves = new bool[grid.Columns, grid.Rows, 2];
            var queue = new Queue<(Vector2Int Cell, bool Deep)>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (reached[column, row] && !grid.IsWater(cell))
                    {
                        leaves[column, row, 0] = true;
                        queue.Enqueue((cell, false));
                    }
                }
            }

            // From the dry floor back to every state, a cell and whether the walker stands deep
            // there, that a walker leaves the water from.
            while (queue.Count > 0)
            {
                var (cell, deep) = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var from = cell + UndergroundRoomDirections.Step(direction);
                    var toward = UndergroundRoomDirections.Opposite(direction);
                    if (!IsWalkable(grid, entries, from) || !CanWalkDown(grid, entries, from, cell, toward))
                    {
                        continue;
                    }

                    foreach (var fromDeep in new[] { false, true })
                    {
                        if (leaves[from.x, from.y, fromDeep ? 1 : 0] || !CanWade(grid, from, fromDeep, toward, out var arrivesDeep)
                            || arrivesDeep != deep)
                        {
                            continue;
                        }

                        leaves[from.x, from.y, fromDeep ? 1 : 0] = true;
                        queue.Enqueue((from, fromDeep));
                    }
                }
            }

            // One error for each body, at its first stuck cell.
            var stepHeight = CharacterCollisionSettings.Default.StepHeight;
            var reported = new HashSet<int>();
            foreach (var cell in WaterCellsOf(grid))
            {
                if (leaves[cell.x, cell.y, IsDeepThroughout(grid, cell) ? 1 : 0] || !reported.Add(grid.WaterBody(cell)))
                {
                    continue;
                }

                errors.Add(Error(WaterName(grid, cell) + " traps a walker: no walk from there that keeps level or goes down, and never steps "
                    + "from shallower water into water " + Meters(WaterRules.BlockDepth) + " deep, reaches dry floor that the openings reach. "
                    + "A character steps up at most " + Meters(stepHeight) + ", less than a level, and a deep water edge stops a walker in "
                    + "shallower water, so give the water a way out at its own level or lower, such as a ramp, that a walker there reaches "
                    + "without going deeper."));
            }
        }

        // Whether a walker on the cell, deep when it stands where the water reaches
        // WaterRules.BlockDepth, steps across the cell's edge in the direction past the baked deep
        // water edges, and whether it stands deep on the other side. Those edges are one-sided:
        // they stop a walker on dry floor or in shallower water where the water reaches that depth,
        // and let a walker already that deep walk on and out. So a step into water that reaches the
        // depth along the shared edge needs a deep walker and water that deep on its own side, and
        // a deep walker steps anywhere a shallow one does. A walker on a ramp that reaches the depth
        // at its low end only is deep when it came in at that end.
        private static bool CanWade(UndergroundRoomGrid grid, Vector2Int from, bool deep, UndergroundRoomDirection direction, out bool arrivesDeep)
        {
            var fromDeep = IsDeepAt(grid, from, direction);
            arrivesDeep = IsDeepAt(grid, from + UndergroundRoomDirections.Step(direction), UndergroundRoomDirections.Opposite(direction));
            return arrivesDeep ? deep && fromDeep : deep || !fromDeep;
        }

        // Whether the cell's water reaches WaterRules.BlockDepth at an end of its edge in the
        // direction.
        private static bool IsDeepAt(UndergroundRoomGrid grid, Vector2Int cell, UndergroundRoomDirection direction)
        {
            return grid.IsWater(cell) && UndergroundRoomWater.DeepestAt(grid, cell, direction) >= WaterRules.BlockDepth;
        }

        // Whether the cell's water reaches WaterRules.BlockDepth everywhere in it, also where its
        // floor lies highest, so a walker there always stands deep.
        private static bool IsDeepThroughout(UndergroundRoomGrid grid, Vector2Int cell)
        {
            if (!grid.IsWater(cell))
            {
                return false;
            }

            var highest = int.MinValue;
            foreach (var direction in UndergroundRoomDirections.All)
            {
                grid.EdgeLevels(cell, direction, out var start, out var end);
                highest = Math.Max(highest, Math.Max(start, end));
            }

            return grid.WaterBodies[grid.WaterBody(cell)].Surface - UndergroundRoomLayout.Height(highest) >= WaterRules.BlockDepth;
        }

        // Whether a walker on the cell steps to its neighbor in the direction without climbing: the
        // neighbor is walkable, the step crosses both cells' edges as CanStep allows, no partition
        // stands between them, and the neighbor's floor along their edge lies at both ends no
        // higher than the cell's.
        private static bool CanWalkDown(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries, Vector2Int from, Vector2Int to, UndergroundRoomDirection direction)
        {
            if (!IsWalkable(grid, entries, to) || !CanCross(grid, from, direction)
                || !CanCross(grid, to, UndergroundRoomDirections.Opposite(direction))
                || grid.EdgeMark(from, direction) == UndergroundRoomEdgeMark.Partition)
            {
                return false;
            }

            grid.EdgeLevels(from, direction, out var fromStart, out var fromEnd);
            grid.EdgeLevels(to, UndergroundRoomDirections.Opposite(direction), out var toStart, out var toEnd);
            return toStart <= fromStart && toEnd <= fromEnd;
        }

        // Water rule 8: a bank beside water that reaches WaterRules.BlockDepth at an end of their
        // edge is a dry flat cell, which the layout lines with the kit's curb, so a straight walk
        // stops there; so the kit has a curb.
        private void CheckDeepBanks(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var cell in WaterCellsOf(grid))
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var bank = cell + UndergroundRoomDirections.Step(direction);
                    if (grid.IsSolid(bank) || grid.IsWater(bank) || ForbiddenNeighbor(grid, bank) != null
                        || UndergroundRoomWater.DeepestAt(grid, cell, direction) < WaterRules.BlockDepth)
                    {
                        continue;
                    }

                    var deep = WaterName(grid, cell) + " reaches " + Meters(WaterRules.BlockDepth) + " deep beside ";
                    if (!grid.IsFlat(bank))
                    {
                        errors.Add(Error(deep + "the dry " + (grid.IsRamp(bank) ? "ramp cell" : "cell") + " at " + CellName(bank)
                            + "; a bank beside water this deep is a flat cell, which the layout lines with a curb."));
                    }
                    else if (!grid.Kit.HasCurb)
                    {
                        errors.Add(Error(deep + "the dry floor at " + CellName(bank) + ", but the kit " + grid.Kit.Name
                            + " has no curb to line a bank beside water this deep; keep the water shallower there."));
                    }
                }
            }
        }

        // The water cells in the order of the rows.
        private static List<Vector2Int> WaterCellsOf(UndergroundRoomGrid grid)
        {
            var cells = new List<Vector2Int>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.IsWater(cell))
                    {
                        cells.Add(cell);
                    }
                }
            }

            return cells;
        }

        private static string WaterName(UndergroundRoomGrid grid, Vector2Int cell)
        {
            return "the water '" + grid.WaterBodies[grid.WaterBody(cell)].Mark + "' at " + CellName(cell);
        }
    }
}
