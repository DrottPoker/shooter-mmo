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
        private static readonly string[] WaterWallKeys = { "mark", "piece", "body" };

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
            ReadEntries(tree, "waterWalls", "a water wall", WaterWallKeys, null);
        }

        // Water rule 1: every body is declared once with a mark, a valid and unique id, a kind, and
        // for a River the body it flows into or its own Outlet and a speed above 0, the rivers
        // flow into no ring, every water wall is declared once with a mark that no body has, a
        // piece the kit has, and a declared body, every mark of the water layer is declared,
        // every body stands in a cell, and every water wall in exactly one. The builder names a
        // body's objects and meshes by its id in Pascal case, so those names are unique too,
        // ignoring case, as file names on Windows are. Returns whether the grid's water can be
        // read.
        private bool CheckWaterDeclarations(UndergroundRoomKit kit, List<string> errors)
        {
            var bodies = document.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>();
            var walls = document.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>();
            var layer = document.water;
            if (bodies.Length == 0 && walls.Length == 0 && !Given(layer))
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

            var wallMarks = CheckWaterWallDeclarations(kit, walls, marks, errors, ref ready);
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
                else if (body.to.Length == 1 && wallMarks.TryGetValue(body.to[0], out var wallIndex))
                {
                    // A water wall without a known piece has its own error already.
                    var wall = walls[wallIndex];
                    if (!UndergroundRoomWaterWallKinds.TryParse(wall.piece, out var wallKind))
                    {
                        ready = false;
                    }
                    else if (wallKind != UndergroundRoomWaterWallKind.Outlet)
                    {
                        errors.Add(Error(river + " flows into '" + body.to + "', which is " + WaterWallName(wall) + "; a " + RiverKind
                            + " flows into a body or ends in an Outlet of its own."));
                        ready = false;
                    }
                    else if (!string.Equals(wall.body, body.mark, StringComparison.Ordinal))
                    {
                        errors.Add(Error(river + " ends in " + WaterWallName(wall) + ", whose body is '" + wall.body + "'; a " + RiverKind
                            + " ends only in an Outlet whose body is the " + RiverKind + " itself."));
                        ready = false;
                    }
                }
                else if (body.to.Length != 1 || !marks.ContainsKey(body.to[0]))
                {
                    errors.Add(Error(river + " flows into '" + body.to + "', which is the mark of no water body. to is the mark of the body it flows into "
                        + "or of the Outlet it ends in."));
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
            var wallCells = new Dictionary<char, List<Vector2Int>>();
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
                        else if (wallMarks.ContainsKey(character))
                        {
                            if (!wallCells.TryGetValue(character, out var cells))
                            {
                                cells = new List<Vector2Int>();
                                wallCells.Add(character, cells);
                            }

                            cells.Add(cell);
                        }
                        else if (!marks.ContainsKey(character))
                        {
                            if (standing.Add(character))
                            {
                                errors.Add(Error("the water mark '" + character + "' at " + CellName(cell) + " is declared in none of waterBodies and waterWalls."));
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

            foreach (var entry in wallMarks)
            {
                var name = WaterWallName(walls[entry.Value]);
                if (!wallCells.TryGetValue(entry.Key, out var cells))
                {
                    errors.Add(Error(name + " is declared but stands in no cell of water; a water wall's mark stands in water on one rock cell."));
                    ready = false;
                }
                else if (cells.Count != 1)
                {
                    errors.Add(Error(name + " at " + CellName(cells[0]) + " stands in " + cells.Count.ToString(CultureInfo.InvariantCulture)
                        + " cells, also at " + CellName(cells[1]) + "; a water wall's mark stands in exactly one cell."));
                    ready = false;
                }
            }

            return ready;
        }

        // The water walls of waterWalls: each declared once with a mark of one ASCII letter that no
        // body and no other water wall has, a piece of the water walls that the kit has, and the
        // mark of a declared body. Returns the index of each declared mark in waterWalls.
        private Dictionary<char, int> CheckWaterWallDeclarations(
            UndergroundRoomKit kit,
            UndergroundRoomWaterWallDocument[] walls,
            Dictionary<char, int> bodyMarks,
            List<string> errors,
            ref bool ready)
        {
            var marks = new Dictionary<char, int>();
            for (var index = 0; index < walls.Length; index++)
            {
                var wall = walls[index];
                if (wall == null)
                {
                    errors.Add(Error("waterWalls[" + Index(index) + "] is empty."));
                    ready = false;
                    continue;
                }

                if (wall.mark == null || wall.mark.Length != 1 || !IsAsciiLetter(wall.mark[0]))
                {
                    errors.Add(Error("the mark '" + wall.mark + "' of waterWalls[" + Index(index) + "] must be one ASCII letter."));
                    ready = false;
                    continue;
                }

                if (bodyMarks.ContainsKey(wall.mark[0]) || marks.ContainsKey(wall.mark[0]))
                {
                    errors.Add(Error("the water mark '" + wall.mark + "' is declared more than once."));
                    ready = false;
                    continue;
                }

                marks.Add(wall.mark[0], index);
                var name = WaterWallName(wall);
                if (!UndergroundRoomWaterWallKinds.TryParse(wall.piece, out var kind))
                {
                    errors.Add(Error(name + " has the piece '" + wall.piece + "'; the piece of a water wall is "
                        + UndergroundRoomWaterWallKinds.Piece(UndergroundRoomWaterWallKind.Spout) + " or "
                        + UndergroundRoomWaterWallKinds.Piece(UndergroundRoomWaterWallKind.Outlet) + "."));
                    ready = false;
                }
                else if (kit != null && !kit.Has(kind))
                {
                    errors.Add(Error(name + " needs the kit's " + UndergroundRoomWaterWallKinds.Piece(kind) + ", which the kit " + kit.Name
                        + " does not have."));
                    ready = false;
                }

                if (string.IsNullOrEmpty(wall.body) || wall.body.Length != 1 || !bodyMarks.ContainsKey(wall.body[0]))
                {
                    errors.Add(Error(name + " names the body '" + wall.body + "', which is the mark of no water body; body is the mark of the body "
                        + "whose water comes through it."));
                    ready = false;
                }
            }

            return marks;
        }

        // A water wall as its errors name it: by its piece and mark, such as the Spout 'o'.
        private static string WaterWallName(UndergroundRoomWaterWallDocument wall)
        {
            return UndergroundRoomWaterWallKinds.TryParse(wall.piece, out var kind)
                ? "the " + UndergroundRoomWaterWallKinds.Piece(kind) + " '" + wall.mark + "'"
                : "the water wall '" + wall.mark + "'";
        }

        // No river flows on through other rivers back into itself. A river that ends in an Outlet
        // ends the walk.
        private void CheckWaterRings(UndergroundRoomWaterBodyDocument[] bodies, Dictionary<char, int> marks, List<string> errors, ref bool ready)
        {
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in marks)
            {
                var visited = new List<int> { entry.Value };
                var current = entry.Value;
                while (TryParseWaterKind(bodies[current].kind, out var kind) && kind == WaterBodyKind.River)
                {
                    if (!marks.TryGetValue(bodies[current].to[0], out var next))
                    {
                        break;
                    }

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
            var walls = document.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>();
            var bodies = new List<UndergroundRoomWaterBody>();
            for (var index = 0; index < documents.Length; index++)
            {
                var body = documents[index];
                TryParseWaterKind(body.kind, out var kind);
                var to = -1;
                var outlet = -1;
                if (kind == WaterBodyKind.River)
                {
                    to = Array.FindIndex(documents, candidate => candidate.mark[0] == body.to[0]);
                    outlet = Array.FindIndex(walls, candidate => candidate.mark[0] == body.to[0]);
                }

                var speedGiven = waterSpeedsGiven.Contains(index) || body.speed != 0f;
                var speed = kind != WaterBodyKind.River ? 0f : speedGiven ? body.speed : UndergroundRoomWater.DefaultRiverSpeed;
                bodies.Add(new UndergroundRoomWaterBody(body.mark[0], body.id, BodyId(body.id), kind, body.surface, to, speed, outlet));
            }

            return bodies;
        }

        // The water walls of a map whose file passes the first checks of Validate(), in the order
        // of waterWalls: each on the one cell of its mark, with the ways to the cells of its body
        // beside that cell, which the grid's water rules hold to exactly one.
        private List<UndergroundRoomWaterWall> CreateWaterWalls(int[,] water)
        {
            var documents = document.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>();
            var bodies = document.waterBodies ?? Array.Empty<UndergroundRoomWaterBodyDocument>();
            var walls = new List<UndergroundRoomWaterWall>();
            foreach (var wall in documents)
            {
                UndergroundRoomWaterWallKinds.TryParse(wall.piece, out var kind);
                var body = Array.FindIndex(bodies, candidate => candidate.mark[0] == wall.body[0]);
                var cell = WaterMarkCell(wall.mark[0]);
                var sides = new List<UndergroundRoomDirection>();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = cell + UndergroundRoomDirections.Step(direction);
                    if (neighbor.x >= 0 && neighbor.y >= 0 && neighbor.x < water.GetLength(0) && neighbor.y < water.GetLength(1)
                        && water[neighbor.x, neighbor.y] == body)
                    {
                        sides.Add(direction);
                    }
                }

                walls.Add(new UndergroundRoomWaterWall(wall.mark[0], kind, body, cell, sides));
            }

            return walls;
        }

        // The cell of the water layer with the mark.
        private Vector2Int WaterMarkCell(char mark)
        {
            for (var row = 0; row < document.water.Length; row++)
            {
                var column = document.water[row].IndexOf(mark);
                if (column >= 0)
                {
                    return new Vector2Int(column, row);
                }
            }

            throw new InvalidOperationException("The water mark '" + mark + "' stands in no cell.");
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

        // Water rules 2 to 9 on the grid. Rule 2 decides where water may lie at all, so the others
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
            CheckWaterWalls(grid, errors);
        }

        // Water rule 9: a water wall stands on a rock cell that shares an edge with exactly one
        // cell of its body, a flat cell, neither a ramp nor below a bridge; a body has at most one
        // Outlet, and a River that flows into a body has none; and the water of a Spout lands on a
        // cell of its body, where the layout's fall lands, as rule 6 asks of a waterfall.
        private void CheckWaterWalls(UndergroundRoomGrid grid, List<string> errors)
        {
            var outlets = new Dictionary<int, UndergroundRoomWaterWall>();
            for (var index = 0; index < grid.WaterWalls.Count; index++)
            {
                var wall = grid.WaterWalls[index];
                var body = grid.WaterBodies[wall.Body];
                var name = "the " + UndergroundRoomWaterWallKinds.Piece(wall.Kind) + " '" + wall.Mark + "' at " + CellName(wall.Cell);
                if (grid.Kind(wall.Cell) != UndergroundRoomCellKind.Rock)
                {
                    var opening = grid.Opening(wall.Cell);
                    errors.Add(Error(name + " stands on " + (opening != null ? "a cell of the opening '" + opening.Mark + "'" : "an open cell")
                        + "; a water wall's mark stands in the water layer on a rock cell beside its body."));
                    continue;
                }

                if (wall.Sides.Count != 1)
                {
                    var count = wall.Sides.Count == 0 ? "no cell" : wall.Sides.Count.ToString(CultureInfo.InvariantCulture) + " cells";
                    errors.Add(Error(name + " shares an edge with " + count + " of the water '" + body.Mark
                        + "'; a water wall shares an edge with exactly one cell of its body, the edge it stands on."));
                    continue;
                }

                var water = wall.Water;
                if (grid.IsRamp(water) || grid.IsWaterBridge(water))
                {
                    errors.Add(Error(name + " stands beside the water '" + body.Mark + "' at " + CellName(water) + ", which is "
                        + (grid.IsRamp(water) ? "a ramp cell" : "below a bridge") + "; a water wall stands beside a flat cell of its body."));
                    continue;
                }

                if (wall.Kind == UndergroundRoomWaterWallKind.Outlet)
                {
                    if (outlets.TryGetValue(wall.Body, out var first))
                    {
                        errors.Add(Error("the water '" + body.Mark + "' has two Outlets, '" + first.Mark + "' at " + CellName(first.Cell) + " and '"
                            + wall.Mark + "' at " + CellName(wall.Cell) + "; a body has at most one Outlet."));
                    }
                    else
                    {
                        outlets.Add(wall.Body, wall);
                    }

                    if (body.IsRiver && body.To >= 0)
                    {
                        errors.Add(Error("the " + RiverKind + " '" + body.Mark + "' flows into '" + grid.WaterBodies[body.To].Mark + "' and has " + name
                            + " too; a " + RiverKind + " that flows into a body has no Outlet. End it in the Outlet instead, with to '" + wall.Mark + "'."));
                    }

                    continue;
                }

                var fall = UndergroundRoomWater.Fall(grid, wall);
                var landing = UndergroundRoomWater.CellAt(grid, fall.Landing);
                if (grid.WaterBody(landing) != wall.Body)
                {
                    errors.Add(Error(name + " pours " + Meters(fall.Surface - fall.LandingLevel) + " down into '" + body.Mark + "' and lands "
                        + Meters(Vector2.Distance(fall.Lip, fall.Landing)) + " out from its lip, over " + CellName(landing) + ", which is no cell of '"
                        + body.Mark + "'; the water of a Spout lands on its body, so give that body cells there."));
                }
            }
        }

        // Water rule 2: water lies on a flat cell without a piece or on a ramp cell, and below a
        // bridge whose sides rule 12 lets cross it; never on a piece's cell, rock, a stair piece's
        // cell, a half cell, a chasm cell, an opening's cells or its entry cell, or a drop's cell.
        // Returns whether every water cell lies where it may; rule 12 reports a bridge cell over
        // water whose sides do not hold.
        private bool CheckWaterCells(UndergroundRoomGrid grid, List<string> errors)
        {
            var valid = true;
            foreach (var cell in WaterCellsOf(grid))
            {
                var ground = ForbiddenGround(grid, cell);
                if (ground != null)
                {
                    errors.Add(Error(WaterName(grid, cell) + " lies on " + ground + "; water lies on a flat cell without a piece or on a ramp cell, "
                        + "or below a bridge."));
                    valid = false;
                }
                else if (grid.IsWaterBridge(cell) && !HasWaterSides(grid, cell))
                {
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
                case UndergroundRoomCellKind.Bridge:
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

        // Water rule 4: every flat water cell lies below its body's surface, every ramp water cell
        // has its low end below it, and below a bridge the bed lies below it.
        private void CheckWaterBelowSurface(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var cell in WaterCellsOf(grid))
            {
                var surface = grid.WaterBodies[grid.WaterBody(cell)].Surface;
                var floor = UndergroundRoomLayout.Height(grid.BedLevel(cell));
                if (floor < surface - UndergroundRoomWater.SurfaceTolerance)
                {
                    continue;
                }

                var what = grid.IsRamp(cell) ? "the low end of its ramp at " : grid.IsWaterBridge(cell) ? "the bed below its bridge at " : "its floor at ";
                errors.Add(Error(WaterName(grid, cell) + " has " + what + Meters(floor) + ", not below the body's surface at "
                    + Meters(surface) + "; lower the floor or raise the surface."));
            }
        }

        // Water rule 5: the water stays in. Along every edge between a cell of a body and an open
        // cell outside it, the other cell's floor lies at both ends of the edge at least
        // UndergroundRoomWater.BankHeightAboveSurface above the surface, so a baked deep water edge
        // never stands above a floor beside the water. The edges of a junction, to a body of the
        // same surface, and of a waterfall, from a river into the lower body it flows into, have
        // water on both sides. No water borders a chasm, a bridge over a chasm, or a stair piece.
        // Below a bridge over water the floor beside the water is its bed, and the floors at the
        // bridge's ends are banks; its deck lies at least UndergroundRoomWater.BridgeClearance
        // above the surface, so the kit's bridge stays out of the water and above the baked deep
        // water edges, which also keeps its ends high enough. Two bodies that touch at a corner
        // lie at the same surface or at least UndergroundRoomWater.MinimumFall apart, as rule 6
        // asks of a fall, since the World Builder's validation requires two surfaces that touch
        // within WaterValidation.MeetingHeight to agree.
        private void CheckWaterStaysIn(UndergroundRoomGrid grid, List<string> errors)
        {
            var bodies = grid.WaterBodies;
            foreach (var cell in WaterCellsOf(grid))
            {
                var index = grid.WaterBody(cell);
                var body = bodies[index];
                var lowDeck = grid.IsWaterBridge(cell) && !CheckBridgeClearance(grid, cell, errors);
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
                            + "; water borders no chasm, bridge over a chasm, or stair piece."));
                        continue;
                    }

                    if (other >= 0 && (UndergroundRoomWater.IsJunction(body, bodies[other]) || UndergroundRoomWater.IsWaterfallEdge(bodies, index, other)))
                    {
                        continue;
                    }

                    // The bridge's deck too low already says that its ends lie too low.
                    if (lowDeck && UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(cell)))
                    {
                        continue;
                    }

                    grid.BedEdgeLevels(neighbor, UndergroundRoomDirections.Opposite(direction), out var start, out var end);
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

        // Water rule 5 for a bridge cell over water: its deck lies at least
        // UndergroundRoomWater.BridgeClearance above the surface. Returns whether it does.
        private bool CheckBridgeClearance(UndergroundRoomGrid grid, Vector2Int bridge, List<string> errors)
        {
            var body = grid.WaterBodies[grid.WaterBody(bridge)];
            var deck = UndergroundRoomLayout.Height(grid.Level(bridge));
            var clearance = UndergroundRoomWater.BridgeClearance(grid.Kit);
            if (deck >= body.Surface + clearance - UndergroundRoomWater.SurfaceTolerance)
            {
                return true;
            }

            var lowest = Mathf.CeilToInt((body.Surface + clearance - UndergroundRoomWater.SurfaceTolerance) / LevelHeight);
            errors.Add(Error("the bridge cell at " + CellName(bridge) + " over the water '" + body.Mark + "' has its deck at " + Meters(deck)
                + " and the surface at " + Meters(body.Surface) + "; a bridge over water keeps its deck at least " + Meters(clearance)
                + " above the surface, so its structure, which the kit " + grid.Kit.Name + " hangs " + Meters(grid.Kit.BridgeStructureDepth)
                + " below the deck, stays out of the water and the deck above the deep water edges " + Meters(UndergroundRoomWater.BankHeightAboveSurface)
                + " above it. Raise the bridge and its ends to " + LevelName(lowest) + " or higher, or lower the surface to at most "
                + Meters(deck - clearance) + "."));
            return false;
        }

        // A chasm, a bridge over a chasm, or a stair piece's cell, as water rule 5 names it, or
        // null.
        private static string ForbiddenNeighbor(UndergroundRoomGrid grid, Vector2Int cell)
        {
            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Chasm:
                    return "the chasm cell";
                case UndergroundRoomCellKind.Bridge:
                    return grid.IsWater(cell) ? null : "the bridge cell";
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
        // where the layout's fall lands. A River that ends in its Outlet is held by rule 9.
        private void CheckRivers(UndergroundRoomGrid grid, List<string> errors)
        {
            var bodies = grid.WaterBodies;
            for (var index = 0; index < bodies.Count; index++)
            {
                var river = bodies[index];
                if (!river.IsRiver || river.Outlet >= 0)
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
        // walker may stand above that depth, so the walk starts there from the shallower part. A
        // bridge over water has two floors, its deck, which is dry, and its bed, on which a walker
        // in the water passes below it only when the bridge leaves a walker's height above the bed;
        // below a lower bridge the water is closed, which traps the water that has no other way out.
        private void CheckWaterExits(UndergroundRoomGrid grid, List<string> errors)
        {
            var entries = Entries(grid);
            if (entries.Count == 0)
            {
                return;
            }

            var reached = ReachStates(grid, entries, entries.ConvertAll(opening => opening.Entry));
            var leaves = new bool[grid.Columns, grid.Rows, WalkStates];
            var queue = new Queue<(Vector2Int Cell, bool Bed, bool Deep)>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    var dry = !grid.IsWater(cell) || grid.IsWaterBridge(cell);
                    if (dry && (reached[column, row, WalkState(false, false)] || reached[column, row, WalkState(false, true)]))
                    {
                        leaves[column, row, WalkState(false, false)] = true;
                        queue.Enqueue((cell, false, false));
                    }
                }
            }

            // From the dry floor back to every state that a walker leaves the water from: a cell,
            // whether the walker is on the bed below a bridge over water, and whether it stands
            // deep there.
            while (queue.Count > 0)
            {
                var (cell, bed, deep) = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var from = cell + UndergroundRoomDirections.Step(direction);
                    var toward = UndergroundRoomDirections.Opposite(direction);
                    if (!grid.Contains(from) || (!grid.IsWater(from) && leaves[from.x, from.y, WalkState(false, false)])
                        || !IsWalkable(grid, entries, from))
                    {
                        continue;
                    }

                    foreach (var fromBed in grid.IsWaterBridge(from) ? BothFloors : DeckOnly)
                    {
                        if (fromBed && !UndergroundRoomWater.IsBedOpen(grid, from)
                            || !TryEnter(grid, entries, from, fromBed, toward, out _, out var toBed) || toBed != bed
                            || !CanWalkDown(grid, from, fromBed, cell, bed, toward))
                        {
                            continue;
                        }

                        var inWater = grid.IsWater(from) && (fromBed || !grid.IsWaterBridge(from));
                        foreach (var fromDeep in inWater ? BothDepths : ShallowOnly)
                        {
                            var state = WalkState(fromBed, fromDeep);
                            if (leaves[from.x, from.y, state] || !CanWade(grid, from, fromBed, fromDeep, toward, bed, out var arrivesDeep)
                                || arrivesDeep != deep)
                            {
                                continue;
                            }

                            leaves[from.x, from.y, state] = true;
                            queue.Enqueue((from, fromBed, fromDeep));
                        }
                    }
                }
            }

            // One error for each body, at its first stuck cell; the water below a bridge that
            // leaves too little headroom is closed, so nobody stands there.
            bool Stuck(Vector2Int cell)
            {
                var bed = grid.IsWaterBridge(cell);
                return grid.IsWater(cell) && (!bed || UndergroundRoomWater.IsBedOpen(grid, cell))
                    && !leaves[cell.x, cell.y, WalkState(bed, IsDeepThroughout(grid, cell))];
            }

            var stepHeight = CharacterCollisionSettings.Default.StepHeight;
            var reported = new HashSet<int>();
            foreach (var cell in WaterCellsOf(grid))
            {
                if (!Stuck(cell) || !reported.Add(grid.WaterBody(cell)))
                {
                    continue;
                }

                errors.Add(Error(WaterName(grid, cell) + " traps a walker: no walk from there that keeps level or goes down, and never steps "
                    + "from shallower water into water " + Meters(WaterRules.BlockDepth) + " deep, reaches dry floor that the openings reach. "
                    + "A character steps up at most " + Meters(stepHeight) + ", less than a level, and a deep water edge stops a walker in "
                    + "shallower water, so give the water a way out at its own level or lower, such as a ramp, that a walker there reaches "
                    + "without going deeper." + LowBridges(grid, grid.WaterBody(cell), Stuck)));
            }
        }

        // What the trap of the body owes to bridges over it too low to pass below: one sentence
        // for each such bridge beside a stuck cell of the body.
        private static string LowBridges(UndergroundRoomGrid grid, int body, Func<Vector2Int, bool> stuck)
        {
            var text = string.Empty;
            foreach (var cell in WaterCellsOf(grid))
            {
                if (grid.WaterBody(cell) != body || !grid.IsWaterBridge(cell) || UndergroundRoomWater.IsBedOpen(grid, cell)
                    || !Array.Exists(BridgeSides(grid, cell), side => stuck(side)))
                {
                    continue;
                }

                text += " The bridge at " + CellName(cell) + " leaves " + Meters(UndergroundRoomWater.BedHeadroom(grid, cell))
                    + " of headroom and a walker needs " + Meters(CharacterCollisionSettings.Default.Height)
                    + ", so a walker in the water does not pass below it.";
            }

            return text;
        }

        // A walker below a bridge over water is on its bed or on its deck; elsewhere there is one
        // floor.
        private static readonly bool[] BothFloors = { false, true };
        private static readonly bool[] DeckOnly = { false };
        private static readonly bool[] BothDepths = { false, true };
        private static readonly bool[] ShallowOnly = { false };

        // Whether a walker on the cell, on the bed below a bridge over water when fromBed is set,
        // deep when it stands where the water reaches WaterRules.BlockDepth, steps across the
        // cell's edge in the direction past the baked deep water edges, onto the bed of the
        // neighbor when toBed is set, and whether it stands deep on the other side. Those edges are
        // one-sided: they stop a walker on dry floor or in shallower water where the water reaches
        // that depth, and let a walker already that deep walk on and out. So a step into water that
        // reaches the depth along the shared edge needs a deep walker and water that deep on its
        // own side, and a deep walker steps anywhere a shallow one does. A walker on a ramp that
        // reaches the depth at its low end only is deep when it came in at that end.
        private static bool CanWade(
            UndergroundRoomGrid grid,
            Vector2Int from,
            bool fromBed,
            bool deep,
            UndergroundRoomDirection direction,
            bool toBed,
            out bool arrivesDeep)
        {
            var fromDeep = IsDeepAt(grid, from, fromBed, direction);
            arrivesDeep = IsDeepAt(grid, from + UndergroundRoomDirections.Step(direction), toBed, UndergroundRoomDirections.Opposite(direction));
            return arrivesDeep ? deep && fromDeep : deep || !fromDeep;
        }

        // Whether the cell's water reaches WaterRules.BlockDepth at an end of its edge in the
        // direction, for a walker in it; on the deck of a bridge over water, when bed is not set,
        // a walker stands above the water.
        private static bool IsDeepAt(UndergroundRoomGrid grid, Vector2Int cell, bool bed, UndergroundRoomDirection direction)
        {
            return grid.IsWater(cell) && (bed || !grid.IsWaterBridge(cell))
                && UndergroundRoomWater.DeepestAt(grid, cell, direction) >= WaterRules.BlockDepth;
        }

        // Whether the cell's water reaches WaterRules.BlockDepth everywhere in it, also where its
        // floor, or the bed below its bridge, lies highest, so a walker in it always stands deep.
        private static bool IsDeepThroughout(UndergroundRoomGrid grid, Vector2Int cell)
        {
            if (!grid.IsWater(cell))
            {
                return false;
            }

            var highest = int.MinValue;
            foreach (var direction in UndergroundRoomDirections.All)
            {
                grid.BedEdgeLevels(cell, direction, out var start, out var end);
                highest = Math.Max(highest, Math.Max(start, end));
            }

            return grid.WaterBodies[grid.WaterBody(cell)].Surface - UndergroundRoomLayout.Height(highest) >= WaterRules.BlockDepth;
        }

        // Whether a step that TryEnter lets from the cell to its neighbor in the direction, each on
        // the floor that the walker is on there, keeps level or goes down: no partition stands
        // between them, and the neighbor's floor along their edge lies at both ends no higher than
        // the cell's.
        private static bool CanWalkDown(UndergroundRoomGrid grid, Vector2Int from, bool fromBed, Vector2Int to, bool toBed, UndergroundRoomDirection direction)
        {
            if (grid.EdgeMark(from, direction) == UndergroundRoomEdgeMark.Partition)
            {
                return false;
            }

            FloorEdgeLevels(grid, from, fromBed, direction, out var fromStart, out var fromEnd);
            FloorEdgeLevels(grid, to, toBed, UndergroundRoomDirections.Opposite(direction), out var toStart, out var toEnd);
            return toStart <= fromStart && toEnd <= fromEnd;
        }

        // Water rule 8: a bank beside water that reaches WaterRules.BlockDepth at an end of their
        // edge is a dry flat cell, which the layout lines with the kit's curb, so a straight walk
        // stops there; so the kit has a curb. The floors at a bridge's ends are no such banks,
        // since the walk goes on over the bridge, above the water.
        private void CheckDeepBanks(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var cell in WaterCellsOf(grid))
            {
                if (grid.IsWaterBridge(cell))
                {
                    continue;
                }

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
