using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The map of an underground room that a World builds of a kit, read from
    // content/worlds/<world-id>/rooms/<place-id>.json, and its validation. Underground Room Maps in
    // content/README.md describes the format and the rules; UndergroundRoomLayout turns a valid map
    // into the pieces of the room.
    internal sealed class UndergroundRoomMap
    {
        public const int FormatVersion = 1;

        // The directory of a World's room maps, below the World's content directory.
        public const string DirectoryName = "rooms";

        // A cell of the map, in meters on each side: a kit's length of wall (CELL in kit.py).
        public const float CellSize = 2f;

        // One step of a cell's level, in meters: two steps of a stair cell (RISE in masonry_kit.py).
        public const float LevelHeight = 0.5f;

        // A wall's and a partition's thickness, in meters (T in masonry_kit.py).
        public const float WallThickness = 0.4f;

        // How far a cell's piece may stand from the cell's center, in meters on each axis.
        public const float MaximumPieceOffset = 0.8f;

        // The hinges of the two GateLeaf pieces in an arch's frame, so they stand open toward the
        // arch's +Z side: just past the partition's face (T / 2 in masonry_kit.py), inside the
        // gateway of one cell, each leaf 0.05 m thick along X.
        public static readonly Vector3 FirstGateLeafPoint = new Vector3(-0.77f, 0f, 0.23f);
        public static readonly Vector3 SecondGateLeafPoint = new Vector3(0.72f, 0f, 0.23f);

        public const string StairUpPiece = "StairUp";
        public const string StairDownPiece = "StairDown";

        // The pieces the layout places itself, which no entry of pieces may name.
        public static readonly string[] LayoutPieces =
        {
            "Wall", "WallB", "Partition", "PartitionB", "Post", "Arch", "GateLeaf", "Stair05", "Stair10",
            StairUpPiece, StairDownPiece, "Floor"
        };

        private const string PartitionCharacters = ".|_LGg";
        private const int HighestLevel = 9;

        // How far a place's size may differ from the map's, in meters.
        private const float BoundsTolerance = 0.001f;

        private readonly UndergroundRoomDocument document;

        public UndergroundRoomMap(string filePath, UndergroundRoomDocument document)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                throw new ArgumentException("A room map needs the path of its file.", nameof(filePath));
            }

            FilePath = filePath;
            PlaceId = Path.GetFileNameWithoutExtension(filePath);
            this.document = document ?? throw new ArgumentNullException(nameof(document));
        }

        public string FilePath { get; }

        // The id of the room's place in world.json, the file's name.
        public string PlaceId { get; }

        public string Kit
        {
            get { return document.kit; }
        }

        public IReadOnlyList<UndergroundRoomPieceDocument> Pieces
        {
            get { return document.pieces ?? Array.Empty<UndergroundRoomPieceDocument>(); }
        }

        // The directory of a World's room maps.
        public static string Directory(string worldDirectory)
        {
            return Path.Combine(worldDirectory, DirectoryName);
        }

        public static UndergroundRoomMap Load(string path)
        {
            UndergroundRoomDocument document;
            try
            {
                document = JsonUtility.FromJson<UndergroundRoomDocument>(File.ReadAllText(path));
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(path + " is no valid JSON: " + exception.Message, exception);
            }

            if (document == null)
            {
                throw new InvalidDataException(path + " holds no room map.");
            }

            return new UndergroundRoomMap(path, document);
        }

        // Every error of the file and its grid. The grid's rules are checked once the file has the
        // right shape, characters, marks, and openings.
        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (!CheckFile(errors))
            {
                return errors;
            }

            var grid = CreateGrid();
            CheckRing(grid, errors);
            CheckCorners(grid, errors);
            CheckStairs(grid, errors);
            CheckStairsUp(grid, errors);
            CheckStairsDown(grid, errors);
            CheckPartitions(grid, errors);
            CheckPaths(grid, errors);
            return errors;
        }

        // Every error of Validate(), and those of the room's place and transitions in the World.
        public IReadOnlyList<string> Validate(WorldManifestDocument manifest)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            var errors = new List<string>(Validate());
            CheckPlace(manifest, errors);
            foreach (var opening in document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>())
            {
                if (opening != null)
                {
                    CheckTransition(manifest, opening, errors);
                }
            }

            return errors;
        }

        // The cells of a map whose file passes the first checks of Validate().
        internal UndergroundRoomGrid CreateGrid()
        {
            var rows = document.rows;
            var columns = rows[0].Length;
            var kinds = new UndergroundRoomCellKind[columns, rows.Length];
            var levels = new int[columns, rows.Length];
            var stairs = new UndergroundRoomDirection[columns, rows.Length];
            var declarations = new int[columns, rows.Length];
            var westMarks = new UndergroundRoomEdgeMark[columns, rows.Length];
            var southMarks = new UndergroundRoomEdgeMark[columns, rows.Length];
            var pieces = Pieces;
            var openingDocuments = document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>();
            var openingCells = new List<Vector2Int>[openingDocuments.Length];
            for (var row = 0; row < rows.Length; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var character = rows[row][column];
                    var cell = new Vector2Int(column, row);
                    if (Given(document.levels))
                    {
                        levels[column, row] = document.levels[row][column] - '0';
                    }

                    if (Given(document.partitions))
                    {
                        ReadPartition(document.partitions[row][column], out westMarks[column, row], out southMarks[column, row]);
                    }

                    if (character == '#')
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Rock;
                    }
                    else if (character == '.')
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Floor;
                    }
                    else if (UndergroundRoomDirections.TryParseStair(character, out var direction))
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Stair;
                        stairs[column, row] = direction;
                    }
                    else
                    {
                        var piece = IndexOfMark(pieces, character);
                        if (piece >= 0)
                        {
                            kinds[column, row] = UndergroundRoomCellKind.Prop;
                            declarations[column, row] = piece;
                            continue;
                        }

                        var opening = IndexOfMark(openingDocuments, character);
                        kinds[column, row] = IsStairUp(openingDocuments[opening])
                            ? UndergroundRoomCellKind.StairUp
                            : UndergroundRoomCellKind.StairDown;
                        declarations[column, row] = opening;
                        openingCells[opening] = openingCells[opening] ?? new List<Vector2Int>();
                        openingCells[opening].Add(cell);
                    }
                }
            }

            var openings = new UndergroundRoomOpening[openingDocuments.Length];
            for (var index = 0; index < openingDocuments.Length; index++)
            {
                var opening = openingDocuments[index];
                UndergroundRoomDirections.TryParse(opening.toward, out var toward);
                var cells = openingCells[index];
                var first = cells[0] + UndergroundRoomDirections.Step(toward) == cells[1] ? cells[0] : cells[1];
                openings[index] = new UndergroundRoomOpening(opening.mark, IsStairUp(opening), toward, opening.transition, first);
            }

            return new UndergroundRoomGrid(kinds, levels, stairs, declarations, westMarks, southMarks, openings);
        }

        public static string CellName(Vector2Int cell)
        {
            return "column " + cell.x.ToString(CultureInfo.InvariantCulture)
                + ", row " + cell.y.ToString(CultureInfo.InvariantCulture);
        }

        // The checks of the file itself, rule 1 and rule 8, and that every opening stands in two
        // cells in line. Returns whether the grid can be read.
        private bool CheckFile(List<string> errors)
        {
            if (document.formatVersion != FormatVersion)
            {
                errors.Add(Error("formatVersion is " + document.formatVersion.ToString(CultureInfo.InvariantCulture)
                    + "; the format is " + FormatVersion.ToString(CultureInfo.InvariantCulture) + "."));
            }

            if (string.IsNullOrWhiteSpace(document.kit))
            {
                errors.Add(Error("kit names no kit."));
            }

            var ready = CheckShape(errors);
            var declared = CheckDeclarations(errors, ref ready);
            var marks = new Dictionary<char, List<Vector2Int>>();
            foreach (var mark in CheckCharacters(errors, ref ready))
            {
                marks.Add(mark.Key, mark.Value);
                if (!declared.Contains(mark.Key))
                {
                    errors.Add(Error("the mark '" + mark.Key + "' at " + CellName(mark.Value[0])
                        + " is declared in neither pieces nor openings."));
                    ready = false;
                }
            }

            foreach (var mark in declared)
            {
                if (!marks.ContainsKey(mark))
                {
                    errors.Add(Error("the mark '" + mark + "' is declared but stands in no cell."));
                    ready = false;
                }
            }

            if (!ready)
            {
                return false;
            }

            foreach (var opening in document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>())
            {
                UndergroundRoomDirections.TryParse(opening.toward, out var toward);
                var cells = marks[opening.mark[0]];
                var step = UndergroundRoomDirections.Step(toward);
                if (cells.Count != 2 || cells[0] + step != cells[1] && cells[1] + step != cells[0])
                {
                    errors.Add(Error("the opening '" + opening.mark + "' at " + CellName(cells[0])
                        + " must stand in exactly two cells, one after the other toward "
                        + UndergroundRoomDirections.Name(toward) + "."));
                    ready = false;
                }
            }

            return ready;
        }

        // Rule 1: the rows, and the levels and partitions when given, have one shape.
        private bool CheckShape(List<string> errors)
        {
            var rows = document.rows;
            if (rows == null || rows.Length == 0)
            {
                errors.Add(Error("rows holds no row."));
                return false;
            }

            var ready = true;
            var width = rows[0] == null ? 0 : rows[0].Length;
            if (width == 0)
            {
                errors.Add(Error("the first row holds no cell."));
                return false;
            }

            for (var row = 1; row < rows.Length; row++)
            {
                var length = rows[row] == null ? 0 : rows[row].Length;
                if (length != width)
                {
                    errors.Add(Error("row " + row.ToString(CultureInfo.InvariantCulture) + " has "
                        + length.ToString(CultureInfo.InvariantCulture) + " cells; every row has "
                        + width.ToString(CultureInfo.InvariantCulture) + ", as the first."));
                    ready = false;
                }
            }

            ready &= CheckLayerShape("levels", document.levels, rows.Length, width, errors);
            ready &= CheckLayerShape("partitions", document.partitions, rows.Length, width, errors);
            return ready;
        }

        private bool CheckLayerShape(string field, string[] lines, int rowCount, int width, List<string> errors)
        {
            if (!Given(lines))
            {
                return true;
            }

            if (lines.Length != rowCount)
            {
                errors.Add(Error(field + " has " + lines.Length.ToString(CultureInfo.InvariantCulture)
                    + " rows; rows has " + rowCount.ToString(CultureInfo.InvariantCulture) + "."));
                return false;
            }

            var ready = true;
            for (var row = 0; row < lines.Length; row++)
            {
                var length = lines[row] == null ? 0 : lines[row].Length;
                if (length != width)
                {
                    errors.Add(Error(field + " row " + row.ToString(CultureInfo.InvariantCulture) + " has "
                        + length.ToString(CultureInfo.InvariantCulture) + " characters; every row of the map has "
                        + width.ToString(CultureInfo.InvariantCulture) + "."));
                    ready = false;
                }
            }

            return ready;
        }

        // Rule 1 for the marks of pieces and openings, and rule 8. Returns the valid marks.
        private HashSet<char> CheckDeclarations(List<string> errors, ref bool ready)
        {
            var declared = new HashSet<char>();
            var pieces = document.pieces ?? Array.Empty<UndergroundRoomPieceDocument>();
            for (var index = 0; index < pieces.Length; index++)
            {
                var piece = pieces[index];
                if (piece == null)
                {
                    errors.Add(Error("pieces[" + index.ToString(CultureInfo.InvariantCulture) + "] is empty."));
                    ready = false;
                    continue;
                }

                if (!Declare(piece.mark, "pieces", index, declared, errors))
                {
                    ready = false;
                    continue;
                }

                var name = "the piece '" + piece.mark + "'";
                if (piece.turnDegrees != 0 && piece.turnDegrees != 90 && piece.turnDegrees != 180 && piece.turnDegrees != 270)
                {
                    errors.Add(Error(name + " turns " + piece.turnDegrees.ToString(CultureInfo.InvariantCulture)
                        + " degrees; turnDegrees is 0, 90, 180, or 270."));
                }

                if (!(Mathf.Abs(piece.east) <= MaximumPieceOffset) || !(Mathf.Abs(piece.north) <= MaximumPieceOffset))
                {
                    errors.Add(Error(name + " stands too far from its cell's center; east and north lie within "
                        + Meters(-MaximumPieceOffset) + " and " + Meters(MaximumPieceOffset) + "."));
                }

                if (string.IsNullOrWhiteSpace(piece.piece))
                {
                    errors.Add(Error(name + " names no piece of the kit."));
                }
                else if (Array.IndexOf(LayoutPieces, piece.piece) >= 0)
                {
                    errors.Add(Error(name + " names '" + piece.piece + "', which the layout places itself."));
                }
            }

            var openings = document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>();
            for (var index = 0; index < openings.Length; index++)
            {
                var opening = openings[index];
                if (opening == null)
                {
                    errors.Add(Error("openings[" + index.ToString(CultureInfo.InvariantCulture) + "] is empty."));
                    ready = false;
                    continue;
                }

                if (!Declare(opening.mark, "openings", index, declared, errors))
                {
                    ready = false;
                    continue;
                }

                var name = "the opening '" + opening.mark + "'";
                if (!string.Equals(opening.piece, StairUpPiece, StringComparison.Ordinal)
                    && !string.Equals(opening.piece, StairDownPiece, StringComparison.Ordinal))
                {
                    errors.Add(Error(name + " names the piece '" + opening.piece + "'; an opening is a "
                        + StairUpPiece + " or a " + StairDownPiece + "."));
                    ready = false;
                }

                if (!UndergroundRoomDirections.TryParse(opening.toward, out _))
                {
                    errors.Add(Error(name + " leads toward '" + opening.toward
                        + "'; toward is north, east, south, or west."));
                    ready = false;
                }
            }

            return declared;
        }

        private bool Declare(string mark, string field, int index, HashSet<char> declared, List<string> errors)
        {
            if (mark == null || mark.Length != 1 || !IsAsciiLetter(mark[0])
                || UndergroundRoomDirections.TryParseStair(mark[0], out _))
            {
                errors.Add(Error("the mark '" + mark + "' of " + field + "[" + index.ToString(CultureInfo.InvariantCulture)
                    + "] must be one ASCII letter other than n, e, s, and w."));
                return false;
            }

            if (!declared.Add(mark[0]))
            {
                errors.Add(Error("the mark '" + mark + "' is declared more than once."));
                return false;
            }

            return true;
        }

        // Rule 1 for the characters of every layer. Returns the cells of every mark in rows, the
        // marks in the order they first stand.
        private List<KeyValuePair<char, List<Vector2Int>>> CheckCharacters(List<string> errors, ref bool ready)
        {
            var marks = new List<KeyValuePair<char, List<Vector2Int>>>();
            var rows = document.rows ?? Array.Empty<string>();
            for (var row = 0; row < rows.Length; row++)
            {
                var line = rows[row] ?? string.Empty;
                for (var column = 0; column < line.Length; column++)
                {
                    var character = line[column];
                    var cell = new Vector2Int(column, row);
                    if (character == '#' || character == '.' || UndergroundRoomDirections.TryParseStair(character, out _))
                    {
                        continue;
                    }

                    if (!IsAsciiLetter(character))
                    {
                        errors.Add(UnknownCharacter("rows", character, cell));
                        ready = false;
                        continue;
                    }

                    var found = marks.FindIndex(entry => entry.Key == character);
                    if (found < 0)
                    {
                        marks.Add(new KeyValuePair<char, List<Vector2Int>>(character, new List<Vector2Int>()));
                        found = marks.Count - 1;
                    }

                    marks[found].Value.Add(cell);
                }
            }

            ready &= CheckLayerCharacters("levels", document.levels, character => character >= '0' && character <= '0' + HighestLevel, errors);
            ready &= CheckLayerCharacters("partitions", document.partitions, character => PartitionCharacters.IndexOf(character) >= 0, errors);
            return marks;
        }

        private bool CheckLayerCharacters(string field, string[] lines, Func<char, bool> known, List<string> errors)
        {
            var ready = true;
            if (!Given(lines))
            {
                return true;
            }

            for (var row = 0; row < lines.Length; row++)
            {
                var line = lines[row] ?? string.Empty;
                for (var column = 0; column < line.Length; column++)
                {
                    if (!known(line[column]))
                    {
                        errors.Add(UnknownCharacter(field, line[column], new Vector2Int(column, row)));
                        ready = false;
                    }
                }
            }

            return ready;
        }

        // Rule 2: the outer ring is rock or a StairUp.
        private void CheckRing(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    var ring = row == 0 || column == 0 || row == grid.Rows - 1 || column == grid.Columns - 1;
                    var kind = grid.Kind(cell);
                    if (ring && kind != UndergroundRoomCellKind.Rock && kind != UndergroundRoomCellKind.StairUp)
                    {
                        errors.Add(Error(CellName(cell) + " lies on the map's outer ring and must be rock (#) or a cell of a "
                            + StairUpPiece + "."));
                    }
                }
            }
        }

        // Rule 3: no two open cells touch only at a corner.
        private void CheckCorners(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row + 1 < grid.Rows; row++)
            {
                for (var column = 0; column + 1 < grid.Columns; column++)
                {
                    var northWest = new Vector2Int(column, row);
                    var northEast = new Vector2Int(column + 1, row);
                    var southWest = new Vector2Int(column, row + 1);
                    var southEast = new Vector2Int(column + 1, row + 1);
                    CheckCorner(grid, northWest, southEast, northEast, southWest, errors);
                    CheckCorner(grid, northEast, southWest, northWest, southEast, errors);
                }
            }
        }

        private void CheckCorner(
            UndergroundRoomGrid grid,
            Vector2Int first,
            Vector2Int second,
            Vector2Int between,
            Vector2Int otherBetween,
            List<string> errors)
        {
            if (grid.IsOpen(first) && grid.IsOpen(second) && grid.IsSolid(between) && grid.IsSolid(otherBetween))
            {
                errors.Add(Error("the open cells at " + CellName(first) + " and " + CellName(second)
                    + " touch only at a corner."));
            }
        }

        // Rule 4: a stair cell leads from a flat cell at its level to a flat cell 0.5 m or 1 m higher.
        private void CheckStairs(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.Kind(cell) != UndergroundRoomCellKind.Stair)
                    {
                        continue;
                    }

                    var step = UndergroundRoomDirections.Step(grid.StairDirection(cell));
                    var low = cell - step;
                    var high = cell + step;
                    var name = "the stair cell at " + CellName(cell);
                    if (!grid.IsFlat(low) || grid.Level(low) != grid.Level(cell))
                    {
                        errors.Add(Error(name + " needs a flat cell at its own level behind its low end, at "
                            + CellName(low) + "."));
                    }

                    if (!grid.IsFlat(high))
                    {
                        errors.Add(Error(name + " needs a flat cell at its high end, at " + CellName(high) + "."));
                        continue;
                    }

                    var rise = grid.Level(high) - grid.Level(cell);
                    if (rise != 1 && rise != 2)
                    {
                        errors.Add(Error(name + " rises " + Meters(rise * LevelHeight) + " to " + CellName(high)
                            + "; a stair cell rises 0.5 m or 1 m."));
                    }
                }
            }
        }

        // Rule 5: a StairUp opens to a flat entry cell, with rock beside both its cells.
        private void CheckStairsUp(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var opening in grid.Openings)
            {
                if (!opening.StairUp)
                {
                    continue;
                }

                var name = "the " + StairUpPiece + " '" + opening.Mark + "'";
                if (!grid.IsFlat(opening.Entry))
                {
                    errors.Add(Error("the entry cell of " + name + " at " + CellName(opening.Entry)
                        + " must be a flat cell."));
                }

                foreach (var cell in new[] { opening.First, opening.Second })
                {
                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        if (direction == opening.Toward || direction == UndergroundRoomDirections.Opposite(opening.Toward))
                        {
                            continue;
                        }

                        var beside = cell + UndergroundRoomDirections.Step(direction);
                        if (!grid.Contains(beside) || grid.Kind(beside) != UndergroundRoomCellKind.Rock)
                        {
                            errors.Add(Error(CellName(beside) + " beside " + name + " must be rock (#)."));
                        }
                    }
                }
            }
        }

        // Rule 6: a StairDown lies in a floor of its own level, with nothing on its edges.
        private void CheckStairsDown(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var opening in grid.Openings)
            {
                if (opening.StairUp)
                {
                    continue;
                }

                var name = "the " + StairDownPiece + " '" + opening.Mark + "'";
                var level = grid.Level(opening.First);
                if (grid.Level(opening.Second) != level)
                {
                    errors.Add(Error("the two cells of " + name + " at " + CellName(opening.First) + " and "
                        + CellName(opening.Second) + " must have the same level."));
                }

                if (!grid.IsFlat(opening.Entry) || grid.Level(opening.Entry) != level)
                {
                    errors.Add(Error("the entry cell of " + name + " at " + CellName(opening.Entry)
                        + " must be a flat cell at the stair's level."));
                }

                foreach (var cell in new[] { opening.First, opening.Second })
                {
                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        var neighbor = cell + UndergroundRoomDirections.Step(direction);
                        if (cell == opening.Second && neighbor == opening.First)
                        {
                            continue;
                        }

                        if (grid.EdgeMark(cell, direction) != UndergroundRoomEdgeMark.None)
                        {
                            errors.Add(Error("a partition or a gateway lies on the " + UndergroundRoomDirections.Name(direction)
                                + " edge of " + name + " at " + CellName(cell) + "."));
                        }

                        if (opening.Holds(neighbor) || neighbor == opening.Entry || !grid.Contains(neighbor)
                            || grid.Kind(neighbor) == UndergroundRoomCellKind.Rock
                            || grid.IsFlat(neighbor) && grid.Level(neighbor) == level)
                        {
                            continue;
                        }

                        errors.Add(Error(CellName(neighbor) + " beside " + name
                            + " must be rock (#) or a flat cell at the stair's level."));
                    }
                }
            }
        }

        // Rule 7: a partition or a gateway lies between two flat cells of the same level. One on an
        // edge of a StairDown is the StairDown's error.
        private void CheckPartitions(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    CheckPartition(grid, grid.WestMark(cell), cell, UndergroundRoomDirection.West, errors);
                    CheckPartition(grid, grid.SouthMark(cell), cell, UndergroundRoomDirection.South, errors);
                }
            }
        }

        private void CheckPartition(
            UndergroundRoomGrid grid,
            UndergroundRoomEdgeMark mark,
            Vector2Int cell,
            UndergroundRoomDirection edge,
            List<string> errors)
        {
            if (mark == UndergroundRoomEdgeMark.None)
            {
                return;
            }

            var neighbor = cell + UndergroundRoomDirections.Step(edge);
            if (grid.Kind(cell) == UndergroundRoomCellKind.StairDown || grid.Kind(neighbor) == UndergroundRoomCellKind.StairDown)
            {
                return;
            }

            if (!grid.IsFlat(cell) || !grid.IsFlat(neighbor) || grid.Level(cell) != grid.Level(neighbor))
            {
                errors.Add(Error("the " + (mark == UndergroundRoomEdgeMark.Partition ? "partition" : "gateway")
                    + " on the " + UndergroundRoomDirections.Name(edge) + " edge of " + CellName(cell)
                    + " must lie between two flat cells of the same level."));
            }
        }

        // Rule 9: the room has an opening, and every entry cell is reached from every other.
        private void CheckPaths(UndergroundRoomGrid grid, List<string> errors)
        {
            if (grid.Openings.Count == 0)
            {
                errors.Add(Error("the room needs at least one opening, a " + StairUpPiece + " or a "
                    + StairDownPiece + "."));
                return;
            }

            // An entry cell that is not flat, or not at a StairDown's level, is the error of its
            // opening.
            var entries = new List<UndergroundRoomOpening>();
            foreach (var opening in grid.Openings)
            {
                if (grid.IsFlat(opening.Entry)
                    && (opening.StairUp || grid.Level(opening.Entry) == grid.Level(opening.First)))
                {
                    entries.Add(opening);
                }
            }

            if (entries.Count < 2)
            {
                return;
            }

            var reached = new bool[grid.Columns, grid.Rows];
            var queue = new Queue<Vector2Int>();
            reached[entries[0].Entry.x, entries[0].Entry.y] = true;
            queue.Enqueue(entries[0].Entry);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = cell + UndergroundRoomDirections.Step(direction);
                    if (!IsWalkable(grid, entries, neighbor) || reached[neighbor.x, neighbor.y]
                        || !CanStep(grid, cell, neighbor, direction))
                    {
                        continue;
                    }

                    reached[neighbor.x, neighbor.y] = true;
                    queue.Enqueue(neighbor);
                }
            }

            for (var index = 1; index < entries.Count; index++)
            {
                var entry = entries[index].Entry;
                if (!reached[entry.x, entry.y])
                {
                    errors.Add(Error("the entry cell of the opening '" + entries[index].Mark + "' at " + CellName(entry)
                        + " cannot be reached from the entry cell of the opening '" + entries[0].Mark + "' at "
                        + CellName(entries[0].Entry) + "."));
                }
            }
        }

        // A cell of floor without a piece, a stair cell, or an entry cell.
        private static bool IsWalkable(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries, Vector2Int cell)
        {
            if (!grid.Contains(cell))
            {
                return false;
            }

            var kind = grid.Kind(cell);
            if (kind == UndergroundRoomCellKind.Floor || kind == UndergroundRoomCellKind.Stair)
            {
                return true;
            }

            return entries.Exists(opening => opening.Entry == cell);
        }

        // A step between two walkable neighbors: through a stair cell between its two ends, or
        // between two flat cells of the same level without a partition between them.
        private static bool CanStep(UndergroundRoomGrid grid, Vector2Int from, Vector2Int to, UndergroundRoomDirection direction)
        {
            var fromStair = grid.Kind(from) == UndergroundRoomCellKind.Stair;
            var toStair = grid.Kind(to) == UndergroundRoomCellKind.Stair;
            if (fromStair || toStair)
            {
                return (!fromStair || grid.IsStairEnd(from, to)) && (!toStair || grid.IsStairEnd(to, from));
            }

            return grid.Level(from) == grid.Level(to)
                && grid.EdgeMark(from, direction) != UndergroundRoomEdgeMark.Partition;
        }

        private void CheckPlace(WorldManifestDocument manifest, List<string> errors)
        {
            WorldPlaceDocument place = null;
            foreach (var candidate in manifest.places ?? Array.Empty<WorldPlaceDocument>())
            {
                if (candidate != null && string.Equals(candidate.id, PlaceId, StringComparison.Ordinal))
                {
                    place = candidate;
                    break;
                }
            }

            if (place == null)
            {
                errors.Add(Error("World '" + manifest.worldId + "' has no place '" + PlaceId + "', which the file names."));
                return;
            }

            if (!string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal))
            {
                errors.Add(Error("the place '" + PlaceId + "' is of kind '" + place.kind + "'; a room's place is "
                    + WorldPlaceKinds.Underground + "."));
            }

            var rows = document.rows;
            if (rows == null || rows.Length == 0 || rows[0] == null || place.bounds == null)
            {
                return;
            }

            var width = rows[0].Length * CellSize;
            var depth = rows.Length * CellSize;
            var placeWidth = place.bounds.maximumX - place.bounds.minimumX;
            var placeDepth = place.bounds.maximumZ - place.bounds.minimumZ;
            if (Mathf.Abs(placeWidth - width) > BoundsTolerance || Mathf.Abs(placeDepth - depth) > BoundsTolerance)
            {
                errors.Add(Error("the place '" + PlaceId + "' is " + Meters(placeWidth) + " by " + Meters(placeDepth)
                    + "; the map is " + Meters(width) + " by " + Meters(depth) + "."));
            }
        }

        private void CheckTransition(WorldManifestDocument manifest, UndergroundRoomOpeningDocument opening, List<string> errors)
        {
            foreach (var transition in manifest.transitions ?? Array.Empty<WorldTransitionDocument>())
            {
                if (transition == null || !string.Equals(transition.id, opening.transition, StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var end in transition.ends ?? Array.Empty<WorldTransitionEndDocument>())
                {
                    if (end != null && string.Equals(end.placeId, PlaceId, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                errors.Add(Error("the opening '" + opening.mark + "' names the transition '" + opening.transition
                    + "', which has no end in the place '" + PlaceId + "'."));
                return;
            }

            errors.Add(Error("the opening '" + opening.mark + "' names the transition '" + opening.transition
                + "', which World '" + manifest.worldId + "' does not have."));
        }

        private static void ReadPartition(char character, out UndergroundRoomEdgeMark west, out UndergroundRoomEdgeMark south)
        {
            west = character == '|' || character == 'L'
                ? UndergroundRoomEdgeMark.Partition
                : character == 'G' ? UndergroundRoomEdgeMark.Gateway : UndergroundRoomEdgeMark.None;
            south = character == '_' || character == 'L'
                ? UndergroundRoomEdgeMark.Partition
                : character == 'g' ? UndergroundRoomEdgeMark.Gateway : UndergroundRoomEdgeMark.None;
        }

        private static int IndexOfMark(IReadOnlyList<UndergroundRoomPieceDocument> pieces, char mark)
        {
            for (var index = 0; index < pieces.Count; index++)
            {
                if (pieces[index].mark[0] == mark)
                {
                    return index;
                }
            }

            return -1;
        }

        private static int IndexOfMark(UndergroundRoomOpeningDocument[] openings, char mark)
        {
            for (var index = 0; index < openings.Length; index++)
            {
                if (openings[index].mark[0] == mark)
                {
                    return index;
                }
            }

            return -1;
        }

        private static bool IsStairUp(UndergroundRoomOpeningDocument opening)
        {
            return string.Equals(opening.piece, StairUpPiece, StringComparison.Ordinal);
        }

        private static bool Given(string[] lines)
        {
            return lines != null && lines.Length > 0;
        }

        private static bool IsAsciiLetter(char character)
        {
            return character >= 'a' && character <= 'z' || character >= 'A' && character <= 'Z';
        }

        private static string Meters(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture) + " m";
        }

        private string UnknownCharacter(string field, char character, Vector2Int cell)
        {
            return Error(field + " has the unknown character '" + character + "' at " + CellName(cell) + ".");
        }

        private string Error(string sentence)
        {
            return FilePath + ": " + sentence;
        }
    }
}
