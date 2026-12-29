using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The map of an underground room that a World builds of a kit, read from
    // content/worlds/<world-id>/rooms/<place-id>.json, and its validation. Underground Room Maps in
    // content/README.md describes the format and the rules; UndergroundRoomLayout turns a valid map
    // into the pieces of the room.
    internal sealed partial class UndergroundRoomMap
    {
        public const int FormatVersion = 2;

        // The values of an opening's way.
        public const string WayBoth = "both";
        public const string WayOut = "out";

        // The directory of a World's room maps, below the World's content directory.
        public const string DirectoryName = "rooms";

        // A cell of the map, in meters on each side: a kit's length of wall (CELL in kit.py).
        public const float CellSize = 2f;

        // One step of a cell's level, in meters: two steps of a stair cell (RISE in masonry_kit.py).
        public const float LevelHeight = 0.5f;

        // How far a cell's piece may stand from the cell's center, in meters on each axis.
        public const float MaximumPieceOffset = 1f;

        // The hinges of the two GateLeaf pieces in an arch's frame, so they stand open toward the
        // arch's +Z side: just past the partition's face (T / 2 in masonry_kit.py), inside the
        // gateway of one cell, each leaf 0.05 m thick along X.
        public static readonly Vector3 FirstGateLeafPoint = new Vector3(-0.77f, 0f, 0.23f);
        public static readonly Vector3 SecondGateLeafPoint = new Vector3(0.72f, 0f, 0.23f);

        public const string StairUpPiece = "StairUp";
        public const string StairDownPiece = "StairDown";
        public const string FramePiece = "Frame";
        public const string ShaftPiece = "Shaft";

        // The pieces the layout places itself, which no entry of pieces may name.
        public static readonly string[] LayoutPieces =
        {
            "Wall", "WallB", "WallC", "WallDiagonal", "Partition", "PartitionB", "Post", "Arch", "GateLeaf",
            "Stair05", "Stair10", "Curb", "Bridge", StairUpPiece, StairDownPiece, FramePiece, ShaftPiece, "Floor",
            "Spout", "SpoutB", "SpoutC", "Outlet", "OutletB", "OutletC"
        };

        private const string PartitionCharacters = ".|_LGg";

        // The characters of rows besides rock, floor, slope cells, and marks.
        private const string CellCharacters = "/\\~=|";

        public const int HighestLevel = 35;
        public const int LowestCaveLevel = -26;

        // How far a place's size may differ from the map's, in meters.
        private const float BoundsTolerance = 0.001f;

        // The keys of each level of the file, which JsonUtility would drop silently when they are
        // misspelled.
        private static readonly string[] RootKeys =
        {
            "formatVersion", "kit", "atmosphere", "roundCorners", "origin", "rows", "levels", "partitions", "pieces", "openings", "drops", "water", "waterBodies", "waterWalls"
        };
        private static readonly string[] OriginKeys = { "x", "z" };
        private static readonly string[] PieceKeys = { "mark", "piece", "turnDegrees", "east", "north" };
        private static readonly string[] OpeningKeys = { "mark", "piece", "toward", "transition", "way", "surface" };
        private static readonly string[] DropKeys = { "mark", "facing", "transition", "surface" };
        private static readonly string[] SurfaceKeys = { "entrance", "x", "z", "facing" };

        private readonly UndergroundRoomDocument document;

        // The errors that only the file's text shows: unknown keys and missing ones.
        private readonly List<string> fileErrors = new List<string>();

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

        public UndergroundAtmosphere Atmosphere => document.atmosphere == nameof(UndergroundAtmosphere.Mineral)
            ? UndergroundAtmosphere.Mineral
            : UndergroundAtmosphere.Default;

        public string Kit
        {
            get { return document.kit; }
        }

        // The world x and z of the room's south-west corner.
        public Vector2 Origin
        {
            get { return document.origin == null ? Vector2.zero : new Vector2(document.origin.x, document.origin.z); }
        }

        // The room's size in meters, x and z, from the first row and the number of rows.
        public Vector2 Size
        {
            get
            {
                var rows = document.rows ?? Array.Empty<string>();
                var columns = rows.Length > 0 && rows[0] != null ? rows[0].Length : 0;
                return new Vector2(columns * CellSize, rows.Length * CellSize);
            }
        }

        public IReadOnlyList<UndergroundRoomPieceDocument> Pieces
        {
            get { return document.pieces ?? Array.Empty<UndergroundRoomPieceDocument>(); }
        }

        public IReadOnlyList<UndergroundRoomOpeningDocument> Openings
        {
            get { return document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>(); }
        }

        public IReadOnlyList<UndergroundRoomDropDocument> Drops
        {
            get { return document.drops ?? Array.Empty<UndergroundRoomDropDocument>(); }
        }

        // The directory of a World's room maps.
        public static string Directory(string worldDirectory)
        {
            return Path.Combine(worldDirectory, DirectoryName);
        }

        // Reads a map's file. JsonUtility reads the values; the file's own keys are checked
        // against the format, so an unknown key, which JsonUtility would drop, is an error of
        // Validate, as is a key the format needs and the file lacks.
        public static UndergroundRoomMap Load(string path)
        {
            return Parse(path, File.ReadAllText(path));
        }

        internal static UndergroundRoomMap Parse(string path, string text)
        {
            return Parse(path, text, out _);
        }

        internal static UndergroundRoomMap Parse(string path, string text, out UndergroundRoomDocument document)
        {
            UndergroundRoomJson tree;
            try
            {
                tree = UndergroundRoomJson.Parse(text);
                document = JsonUtility.FromJson<UndergroundRoomDocument>(text);
            }
            catch (FormatException exception)
            {
                throw new InvalidDataException(path + " is no valid JSON: " + exception.Message, exception);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(path + " is no valid JSON: " + exception.Message, exception);
            }

            if (document == null || tree.Kind != UndergroundRoomJsonKind.Object)
            {
                throw new InvalidDataException(path + " holds no room map.");
            }

            var map = new UndergroundRoomMap(path, document);
            map.ReadKeys(tree);
            return map;
        }

        // The cell of a drop's mark in a map whose file passes the first checks of Validate().
        public Vector2Int DropCell(UndergroundRoomDropDocument drop)
        {
            var rows = document.rows;
            for (var row = 0; row < rows.Length; row++)
            {
                var column = rows[row].IndexOf(drop.mark[0]);
                if (column >= 0)
                {
                    return new Vector2Int(column, row);
                }
            }

            throw new InvalidOperationException(FilePath + ": the drop '" + drop.mark + "' stands in no cell.");
        }

        // Whether an opening leads only out of the room: its way is out.
        public static bool LeadsOnlyOut(UndergroundRoomOpeningDocument opening)
        {
            return string.Equals(opening.way, WayOut, StringComparison.Ordinal);
        }

        // Checks every key of the file against the format, and sets the surfaces that the file
        // leaves out to null, which JsonUtility cannot.
        private void ReadKeys(UndergroundRoomJson tree)
        {
            CheckKeys(tree, string.Empty, "a room map", RootKeys);
            var rounding = tree.Get("roundCorners");
            if (rounding != null && rounding.Kind != UndergroundRoomJsonKind.True && rounding.Kind != UndergroundRoomJsonKind.False)
            {
                fileErrors.Add(Error("roundCorners must be true or false."));
            }

            var atmosphere = tree.Get("atmosphere");
            if (atmosphere != null && (atmosphere.Kind != UndergroundRoomJsonKind.String || atmosphere.StringValue.Length == 0))
            {
                fileErrors.Add(Error("atmosphere must be Default or Mineral."));
            }

            var origin = tree.Get("origin");
            if (origin == null)
            {
                fileErrors.Add(Error("origin is missing; it is the world x and z of the room's south-west corner, as \"origin\": { \"x\": 0, \"z\": 1000 }."));
            }
            else if (CheckKeys(origin, "origin", "origin", OriginKeys))
            {
                foreach (var key in OriginKeys)
                {
                    if (!origin.Has(key))
                    {
                        fileErrors.Add(Error("origin." + key + " is missing."));
                    }
                }
            }

            ReadEntries(tree, "pieces", "a piece", PieceKeys, null);
            ReadEntries(tree, "openings", "an opening", OpeningKeys, (index, entry, mark) =>
            {
                var openings = document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>();
                if (index < openings.Length && openings[index] != null)
                {
                    openings[index].surface = ReadSurface(entry, "openings[" + Index(index) + "]", "the opening '" + mark + "'", openings[index].surface);
                }
            });
            ReadEntries(tree, "drops", "a drop", DropKeys, (index, entry, mark) =>
            {
                var drops = document.drops ?? Array.Empty<UndergroundRoomDropDocument>();
                if (index < drops.Length && drops[index] != null)
                {
                    drops[index].surface = ReadSurface(entry, "drops[" + Index(index) + "]", "the drop '" + mark + "'", drops[index].surface);
                }
            });
            ReadWaterKeys(tree);
        }

        private void ReadEntries(UndergroundRoomJson tree, string field, string noun, string[] keys, Action<int, UndergroundRoomJson, string> read)
        {
            var entries = tree.Get(field);
            if (entries == null || entries.Kind != UndergroundRoomJsonKind.Array)
            {
                return;
            }

            for (var index = 0; index < entries.Items.Count; index++)
            {
                var entry = entries.Items[index];
                var path = field + "[" + Index(index) + "]";
                if (!CheckKeys(entry, path, noun, keys))
                {
                    continue;
                }

                var markValue = entry.Get("mark");
                var mark = markValue != null && markValue.Kind == UndergroundRoomJsonKind.String ? markValue.StringValue : string.Empty;
                read?.Invoke(index, entry, mark);
            }
        }

        // The surface of an entry as read, or null when the entry has none. Custom takes only its
        // entrance; every other entrance takes its anchor and its facing.
        private UndergroundRoomSurfaceDocument ReadSurface(UndergroundRoomJson entry, string path, string owner, UndergroundRoomSurfaceDocument read)
        {
            var surface = entry.Get("surface");
            if (surface == null)
            {
                return null;
            }

            if (!CheckKeys(surface, path + ".surface", "a surface", SurfaceKeys))
            {
                return read;
            }

            var entrance = surface.Get("entrance");
            var custom = entrance != null && entrance.Kind == UndergroundRoomJsonKind.String
                && string.Equals(entrance.StringValue, UndergroundRoomEntrance.Custom.Name, StringComparison.Ordinal);
            if (entrance == null)
            {
                fileErrors.Add(Error(owner + ": " + path + ".surface.entrance is missing."));
            }

            foreach (var key in new[] { "x", "z", "facing" })
            {
                if (custom && surface.Has(key))
                {
                    fileErrors.Add(Error(owner + ": " + path + ".surface." + key + " is given, but the entrance "
                        + UndergroundRoomEntrance.Custom.Name + " takes only its name; its end is written by hand in world.json."));
                }
                else if (!custom && entrance != null && !surface.Has(key))
                {
                    fileErrors.Add(Error(owner + ": " + path + ".surface." + key + " is missing; an entrance other than "
                        + UndergroundRoomEntrance.Custom.Name + " needs x, z, and facing."));
                }
            }

            return read;
        }

        // Every key of an object is one of the format's keys at its place. Returns whether the
        // value is an object.
        private bool CheckKeys(UndergroundRoomJson value, string path, string noun, string[] keys)
        {
            var name = path.Length == 0 ? "the file" : path;
            if (value.Kind != UndergroundRoomJsonKind.Object)
            {
                fileErrors.Add(Error(name + " is no object; it is " + noun + "."));
                return false;
            }

            foreach (var member in value.Members)
            {
                if (Array.IndexOf(keys, member.Key) < 0)
                {
                    var keyPath = path.Length == 0 ? member.Key : path + "." + member.Key;
                    fileErrors.Add(Error("the key '" + keyPath + "' is no part of the format; the keys of " + noun + " are "
                        + UndergroundRoomText.List(keys, "and") + "."));
                }
            }

            return true;
        }

        private static string Index(int index)
        {
            return index.ToString(CultureInfo.InvariantCulture);
        }

        // Uppercase is reserved for cave floors below ground. Masonry still starts at zero.
        public static int ParseLevel(char character)
        {
            if (character >= '0' && character <= '9')
            {
                return character - '0';
            }

            if (character >= 'A' && character <= 'Z')
            {
                return -1 - (character - 'A');
            }

            return character >= 'a' && character <= 'z' ? 10 + (character - 'a') : int.MinValue;
        }

        public static char LevelMark(int level)
        {
            if (level < LowestCaveLevel || level > HighestLevel)
            {
                throw new ArgumentOutOfRangeException(nameof(level));
            }

            return level < 0 ? (char)('A' - level - 1) : "0123456789abcdefghijklmnopqrstuvwxyz"[level];
        }

        // Every error of the file and its grid. The grid's rules are checked once the file has the
        // right shape, kit, characters, marks, and openings.
        public IReadOnlyList<string> Validate() => ValidateGrid(null);

        // The editor already has the derived grid for the current draft. File validation builds its own.
        internal IReadOnlyList<string> ValidateGrid(UndergroundRoomGrid grid)
        {
            var errors = new List<string>(fileErrors);
            if (!CheckFile(errors))
            {
                return errors;
            }

            grid ??= CreateGrid();
            CheckDrops(grid, errors);
            CheckRing(grid, errors);
            CheckCorners(grid, errors);
            CheckStairs(grid, errors);
            CheckStairsUp(grid, errors);
            CheckStairsDown(grid, errors);
            CheckPartitions(grid, errors);
            CheckHalfCells(grid, errors);
            CheckChasms(grid, errors);
            CheckBridges(grid, errors);
            CheckFramesAndShafts(grid, errors);
            CheckPaths(grid, errors);
            CheckWater(grid, errors);

            // The steps of a walk need the rules above, and what breaks one often traps a walker too.
            if (errors.Count == 0)
            {
                CheckWaysOut(grid, errors);
            }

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
            foreach (var opening in Openings)
            {
                if (opening != null)
                {
                    CheckTransition(manifest, "the opening '" + opening.mark + "'", opening.transition, errors);
                }
            }

            foreach (var drop in Drops)
            {
                if (drop != null)
                {
                    CheckTransition(manifest, "the drop '" + drop.mark + "'", drop.transition, errors);
                }
            }

            return errors;
        }

        // The cells of a map whose file passes the first checks of Validate().
        internal UndergroundRoomGrid CreateGrid()
        {
            UndergroundRoomKit.TryFind(document.kit, out var kit);
            var rows = document.rows;
            var columns = rows[0].Length;
            var kinds = new UndergroundRoomCellKind[columns, rows.Length];
            var levels = new int[columns, rows.Length];
            var directions = new UndergroundRoomDirection[columns, rows.Length];
            var northHalves = new UndergroundRoomHalf[columns, rows.Length];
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
                        levels[column, row] = ParseLevel(document.levels[row][column]);
                    }

                    if (Given(document.partitions))
                    {
                        ReadPartition(document.partitions[row][column], out westMarks[column, row], out southMarks[column, row]);
                    }

                    switch (character)
                    {
                        case '#':
                            kinds[column, row] = UndergroundRoomCellKind.Rock;
                            continue;
                        case '.':
                            kinds[column, row] = UndergroundRoomCellKind.Floor;
                            continue;
                        case '/':
                            kinds[column, row] = UndergroundRoomCellKind.Half;
                            northHalves[column, row] = UndergroundRoomHalf.NorthWest;
                            continue;
                        case '\\':
                            kinds[column, row] = UndergroundRoomCellKind.Half;
                            northHalves[column, row] = UndergroundRoomHalf.NorthEast;
                            continue;
                        case '~':
                            kinds[column, row] = UndergroundRoomCellKind.Chasm;
                            continue;
                        case '=':
                            kinds[column, row] = UndergroundRoomCellKind.Bridge;
                            directions[column, row] = UndergroundRoomDirection.East;
                            continue;
                        case '|':
                            kinds[column, row] = UndergroundRoomCellKind.Bridge;
                            directions[column, row] = UndergroundRoomDirection.North;
                            continue;
                    }

                    if (UndergroundRoomDirections.TryParseStair(character, out var direction))
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Stair;
                        directions[column, row] = direction;
                        continue;
                    }

                    var piece = IndexOfMark(pieces, character);
                    if (piece >= 0)
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Prop;
                        declarations[column, row] = piece;
                        continue;
                    }

                    // A drop's mark stands on a cell of floor without a piece.
                    if (IndexOfMark(Drops, character) >= 0)
                    {
                        kinds[column, row] = UndergroundRoomCellKind.Floor;
                        continue;
                    }

                    var opening = IndexOfMark(openingDocuments, character);
                    UndergroundRoomOpeningKinds.TryParse(openingDocuments[opening].piece, out var openingKind);
                    kinds[column, row] = openingKind == UndergroundRoomOpeningKind.StairUp
                        ? UndergroundRoomCellKind.StairUp
                        : openingKind == UndergroundRoomOpeningKind.StairDown
                            ? UndergroundRoomCellKind.StairDown
                            : UndergroundRoomCellKind.Niche;
                    declarations[column, row] = opening;
                    openingCells[opening] = openingCells[opening] ?? new List<Vector2Int>();
                    openingCells[opening].Add(cell);
                }
            }

            var openings = new UndergroundRoomOpening[openingDocuments.Length];
            for (var index = 0; index < openingDocuments.Length; index++)
            {
                var opening = openingDocuments[index];
                UndergroundRoomDirections.TryParse(opening.toward, out var toward);
                UndergroundRoomOpeningKinds.TryParse(opening.piece, out var kind);
                var cells = openingCells[index];
                var first = cells.Count == 1 || cells[0] + UndergroundRoomDirections.Step(toward) == cells[1] ? cells[0] : cells[1];
                openings[index] = new UndergroundRoomOpening(opening.mark, kind, toward, opening.transition, first);
            }

            var waterBodies = CreateWaterBodies();
            var water = WaterCells(waterBodies);
            var grid = new UndergroundRoomGrid(
                kit, kinds, levels, directions, northHalves, declarations, westMarks, southMarks, openings, water, waterBodies, CreateWaterWalls(water));
            if (document.roundCorners && kit == UndergroundRoomKit.Cave)
            {
                grid.RoundCaveCorners(rows);
            }

            return grid;
        }

        public static string CellName(Vector2Int cell)
        {
            return "column " + cell.x.ToString(CultureInfo.InvariantCulture)
                + ", row " + cell.y.ToString(CultureInfo.InvariantCulture);
        }

        // The checks of the file itself, rule 1, rule 8, and water rule 1, and that every opening
        // stands in its cells. Returns whether the grid can be read.
        private bool CheckFile(List<string> errors)
        {
            if (!string.IsNullOrEmpty(document.atmosphere) && document.atmosphere != Atmosphere.ToString())
            {
                errors.Add(Error("atmosphere must be Default or Mineral."));
            }

            if (document.formatVersion != FormatVersion)
            {
                errors.Add(Error("formatVersion is " + document.formatVersion.ToString(CultureInfo.InvariantCulture)
                    + "; the format is " + FormatVersion.ToString(CultureInfo.InvariantCulture)
                    + ", which adds origin, an opening's surface and way, and drops."));
            }

            var ready = true;
            UndergroundRoomKit kit = null;
            if (string.IsNullOrWhiteSpace(document.kit))
            {
                errors.Add(Error("kit names no kit."));
                ready = false;
            }
            else if (!UndergroundRoomKit.TryFind(document.kit, out kit))
            {
                errors.Add(Error("kit names the unknown kit '" + document.kit + "'; the known kits are "
                    + UndergroundRoomKit.KnownNames + "."));
                ready = false;
            }

            if (document.roundCorners && kit != UndergroundRoomKit.Cave)
            {
                errors.Add(Error("roundCorners is only available for the Cave kit."));
            }

            ready &= CheckShape(errors);
            var declared = CheckDeclarations(kit, errors, ref ready);
            var marks = new Dictionary<char, List<Vector2Int>>();
            foreach (var mark in CheckCharacters(kit, errors, ref ready))
            {
                marks.Add(mark.Key, mark.Value);
                if (!declared.Contains(mark.Key))
                {
                    errors.Add(Error("the mark '" + mark.Key + "' at " + CellName(mark.Value[0])
                        + " is declared in none of pieces, openings, and drops."));
                    ready = false;
                }
                else if (IndexOfMark(Drops, mark.Key) >= 0 && mark.Value.Count != 1)
                {
                    errors.Add(Error("the drop '" + mark.Key + "' at " + CellName(mark.Value[0])
                        + " must stand in exactly one cell."));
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

            ready &= CheckWaterDeclarations(kit, errors);
            if (!ready)
            {
                return false;
            }

            foreach (var opening in document.openings ?? Array.Empty<UndergroundRoomOpeningDocument>())
            {
                UndergroundRoomDirections.TryParse(opening.toward, out var toward);
                UndergroundRoomOpeningKinds.TryParse(opening.piece, out var kind);
                var cells = marks[opening.mark[0]];
                if (UndergroundRoomOpeningKinds.CellCount(kind) == 1)
                {
                    if (cells.Count != 1)
                    {
                        errors.Add(Error("the opening '" + opening.mark + "' at " + CellName(cells[0])
                            + " must stand in exactly one cell."));
                        ready = false;
                    }

                    continue;
                }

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

        // Rule 1: the rows, and the levels, partitions, and water when given, have one shape.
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
            ready &= CheckLayerShape("water", document.water, rows.Length, width, errors);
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

        // Rule 1 for the marks of pieces and openings, with the openings the kit allows, and rule
        // 8. Returns the valid marks.
        private HashSet<char> CheckDeclarations(UndergroundRoomKit kit, List<string> errors, ref bool ready)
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
                if (!UndergroundRoomOpeningKinds.TryParse(opening.piece, out var kind))
                {
                    errors.Add(Error(name + " names the piece '" + opening.piece + "'; an opening is a "
                        + StairUpPiece + ", a " + StairDownPiece + ", a " + FramePiece + ", or a " + ShaftPiece + "."));
                    ready = false;
                }
                else if (kit != null && !kit.Allows(kind))
                {
                    errors.Add(Error(name + " names the piece '" + opening.piece + "', which the kit " + kit.Name
                        + " does not allow; its openings are " + OpeningNames(kit) + "."));
                    ready = false;
                }

                if (!UndergroundRoomDirections.TryParse(opening.toward, out _))
                {
                    errors.Add(Error(name + " leads toward '" + opening.toward
                        + "'; toward is north, east, south, or west."));
                    ready = false;
                }

                CheckOpeningWays(opening, name, kind, errors);
            }

            var drops = document.drops ?? Array.Empty<UndergroundRoomDropDocument>();
            for (var index = 0; index < drops.Length; index++)
            {
                var drop = drops[index];
                if (drop == null)
                {
                    errors.Add(Error("drops[" + index.ToString(CultureInfo.InvariantCulture) + "] is empty."));
                    ready = false;
                    continue;
                }

                if (!Declare(drop.mark, "drops", index, declared, errors))
                {
                    ready = false;
                    continue;
                }

                var name = "the drop '" + drop.mark + "'";
                if (!UndergroundRoomDirections.TryParse(drop.facing, out _))
                {
                    errors.Add(Error(name + " faces '" + drop.facing + "'; facing is north, east, south, or west."));
                }

                CheckTransitionId(drop.transition, name, errors);
                if (drop.surface == null)
                {
                    errors.Add(Error(name + " has no surface; a drop needs the entrance on the surface that leads into it, "
                        + UndergroundRoomEntrance.DropEntranceNames + "."));
                }
                else if (CheckSurface(drop.surface, name, errors, out var entrance) && !entrance.PairsWithDrop)
                {
                    errors.Add(Error(name + " has the entrance " + entrance.Name + ", which does not pair with a drop; a drop's entrance is "
                        + UndergroundRoomEntrance.DropEntranceNames + "."));
                }
            }

            CheckTransitionsOnce(errors);
            return declared;
        }

        // An opening's transition, its way, and its surface: the entrance is known and pairs with
        // the opening's piece, and an opening that leads only out has an entrance with a closed
        // look.
        private void CheckOpeningWays(UndergroundRoomOpeningDocument opening, string name, UndergroundRoomOpeningKind kind, List<string> errors)
        {
            CheckTransitionId(opening.transition, name, errors);
            var way = string.IsNullOrEmpty(opening.way) ? WayBoth : opening.way;
            if (!string.Equals(way, WayBoth, StringComparison.Ordinal) && !string.Equals(way, WayOut, StringComparison.Ordinal))
            {
                errors.Add(Error(name + " has the way '" + opening.way + "'; way is " + WayBoth + " or " + WayOut + "."));
            }

            var known = UndergroundRoomOpeningKinds.TryParse(opening.piece, out _);
            UndergroundRoomEntrance entrance = null;
            if (opening.surface != null && CheckSurface(opening.surface, name, errors, out entrance)
                && known && !entrance.PairsWith(kind))
            {
                errors.Add(Error(name + ", a " + opening.piece + ", has the entrance " + entrance.Name + ", which "
                    + entrance.PairingText + "; a " + opening.piece + "'s entrance is "
                    + UndergroundRoomEntrance.EntranceNamesFor(kind) + "."));
            }

            if (!LeadsOnlyOut(opening))
            {
                return;
            }

            if (opening.surface == null)
            {
                errors.Add(Error(name + " leads only out but has no surface; an opening whose way is " + WayOut
                    + " needs an entrance with a closed look on the surface, " + UndergroundRoomEntrance.ClosedEntranceNames + "."));
            }
            else if (entrance != null && !entrance.HasClosedLook)
            {
                errors.Add(Error(name + " leads only out, but its entrance " + entrance.Name + " has no closed look; an opening whose way is "
                    + WayOut + " needs " + UndergroundRoomEntrance.ClosedEntranceNames + "."));
            }
        }

        // The entrance of a surface is known and its facing is a direction. Returns whether the
        // entrance is known.
        private bool CheckSurface(UndergroundRoomSurfaceDocument surface, string name, List<string> errors, out UndergroundRoomEntrance entrance)
        {
            if (!UndergroundRoomEntrance.TryFind(surface.entrance, out entrance))
            {
                errors.Add(Error(name + " names the unknown entrance '" + surface.entrance + "'; the entrances are "
                    + UndergroundRoomEntrance.KnownNames + "."));
                return false;
            }

            if (!entrance.IsCustom && !UndergroundRoomDirections.TryParse(surface.facing, out _))
            {
                errors.Add(Error(name + " has an entrance that faces '" + surface.facing + "'; facing is north, east, south, or west."));
            }

            return true;
        }

        private void CheckTransitionId(string transitionId, string name, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(transitionId))
            {
                errors.Add(Error(name + " names no transition."));
            }
        }

        // No two openings or drops of the room name one transition.
        private void CheckTransitionsOnce(List<string> errors)
        {
            var named = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (mark, transition) in TransitionMarks())
            {
                if (string.IsNullOrWhiteSpace(transition))
                {
                    continue;
                }

                if (named.TryGetValue(transition, out var first))
                {
                    errors.Add(Error("the mark '" + mark + "' names the transition '" + transition + "', which the mark '"
                        + first + "' names already; a transition has one end in a room."));
                    continue;
                }

                named.Add(transition, mark);
            }
        }

        // The mark and the transition of every opening and every drop.
        private IEnumerable<(string Mark, string Transition)> TransitionMarks()
        {
            foreach (var opening in Openings)
            {
                if (opening != null)
                {
                    yield return (opening.mark, opening.transition);
                }
            }

            foreach (var drop in Drops)
            {
                if (drop != null)
                {
                    yield return (drop.mark, drop.transition);
                }
            }
        }

        // A drop stands on free floor that the room's openings reach: not on the entry cell of an
        // opening, where a character arriving would block the way through it.
        private void CheckDrops(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var drop in Drops)
            {
                var cell = DropCell(drop);
                foreach (var opening in grid.Openings)
                {
                    if (opening.Entry == cell)
                    {
                        errors.Add(Error("the drop '" + drop.mark + "' at " + CellName(cell) + " is not on free floor: it stands on the entry cell of the opening '"
                            + opening.Mark + "'."));
                    }
                }
            }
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

        // Rule 1 for the characters of every layer, and those the kit allows. Returns the cells of
        // every mark in rows, the marks in the order they first stand.
        private List<KeyValuePair<char, List<Vector2Int>>> CheckCharacters(UndergroundRoomKit kit, List<string> errors, ref bool ready)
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

                    if (CellCharacters.IndexOf(character) >= 0)
                    {
                        if (kit != null && !kit.AllowsCharacter(character))
                        {
                            errors.Add(NotAllowed("rows", character, cell, kit));
                            ready = false;
                        }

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

            var minimumLevel = kit == UndergroundRoomKit.Cave ? LowestCaveLevel : 0;
            ready &= CheckLayerCharacters("levels", document.levels, character => ParseLevel(character) >= minimumLevel, null, errors);
            ready &= CheckLayerCharacters(
                "partitions",
                document.partitions,
                character => PartitionCharacters.IndexOf(character) >= 0,
                kit == null || kit.AllowsPartitions ? null : kit,
                errors);
            return marks;
        }

        // A layer's characters are known, and when a kit is given, which allows no mark of the
        // layer, every character is '.'.
        private bool CheckLayerCharacters(string field, string[] lines, Func<char, bool> known, UndergroundRoomKit forbiddingKit, List<string> errors)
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
                    var cell = new Vector2Int(column, row);
                    if (!known(line[column]))
                    {
                        errors.Add(UnknownCharacter(field, line[column], cell));
                        ready = false;
                    }
                    else if (forbiddingKit != null && line[column] != '.')
                    {
                        errors.Add(NotAllowed(field, line[column], cell, forbiddingKit));
                        ready = false;
                    }
                }
            }

            return ready;
        }

        // Rule 2: the outer ring is rock or the cell of an opening in the wall.
        private void CheckRing(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    var ring = row == 0 || column == 0 || row == grid.Rows - 1 || column == grid.Columns - 1;
                    if (ring && !grid.IsSolid(cell))
                    {
                        errors.Add(Error(CellName(cell) + " lies on the map's outer ring and must be rock (#) or a cell of "
                            + WallOpeningNames(grid.Kit) + "."));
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

        // Rule 4: a slope cell leads from a flat cell at its level, or a slope cell of its
        // direction below it, to a flat cell or a slope cell of its direction 0.5 m or 1 m higher.
        // Where the kit's slopes are ramps, no floor crosses a ramp's sides.
        private void CheckStairs(UndergroundRoomGrid grid, List<string> errors)
        {
            var noun = grid.Kit.HasRamps ? "ramp cell" : "stair cell";
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.Kind(cell) != UndergroundRoomCellKind.Stair)
                    {
                        continue;
                    }

                    var direction = grid.StairDirection(cell);
                    var step = UndergroundRoomDirections.Step(direction);
                    var low = cell - step;
                    var high = cell + step;
                    var level = grid.Level(cell);
                    var name = "the " + noun + " at " + CellName(cell);
                    var lowSlope = IsSlope(grid, low, direction) && (level - grid.Level(low) == 1 || level - grid.Level(low) == 2);
                    if (!lowSlope && (!grid.IsFlat(low) || grid.Level(low) != level))
                    {
                        errors.Add(Error(name + " needs a flat cell at its own level behind its low end, at "
                            + CellName(low) + ", or there a " + noun + " of the same direction 0.5 m or 1 m lower."));
                    }

                    if (!grid.IsFlat(high) && !IsSlope(grid, high, direction))
                    {
                        errors.Add(Error(name + " needs a flat cell at its high end, at " + CellName(high) + ", or there a "
                            + noun + " of the same direction."));
                        continue;
                    }

                    var rise = grid.Level(high) - level;
                    if (rise != 1 && rise != 2)
                    {
                        errors.Add(Error(name + " rises " + Meters(rise * LevelHeight) + " to " + CellName(high)
                            + "; a " + noun + " rises 0.5 m or 1 m."));
                        continue;
                    }

                    if (!grid.Kit.HasRamps)
                    {
                        continue;
                    }

                    foreach (var across in UndergroundRoomDirections.Across(direction))
                    {
                        var side = cell + UndergroundRoomDirections.Step(across);
                        if (grid.IsSolid(side)
                            || IsSlope(grid, side, direction) && grid.Level(side) == level && grid.Rise(side) == rise
                            || grid.IsFlat(side) && (grid.Level(side) <= level || grid.Level(side) >= level + rise))
                        {
                            continue;
                        }

                        errors.Add(Error(CellName(side) + " beside " + name + " must be rock, a ramp cell of its direction, "
                            + "level, and rise, or a flat cell no higher than its low end or no lower than its high end."));
                    }
                }
            }
        }

        private static bool IsSlope(UndergroundRoomGrid grid, Vector2Int cell, UndergroundRoomDirection direction)
        {
            return grid.Kind(cell) == UndergroundRoomCellKind.Stair && grid.StairDirection(cell) == direction;
        }

        // Rule 5: a StairUp opens to a flat entry cell, with rock beside both its cells.
        private void CheckStairsUp(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var opening in grid.Openings)
            {
                if (opening.Kind != UndergroundRoomOpeningKind.StairUp)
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
                if (opening.Kind != UndergroundRoomOpeningKind.StairDown)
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

        // Rule 10: exactly one half of a half cell is open, and across the edges of the other lies
        // solid rock.
        private void CheckHalfCells(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.Kind(cell) != UndergroundRoomCellKind.Half)
                    {
                        continue;
                    }

                    var halves = grid.Halves(cell);
                    var firstOpen = grid.IsHalfOpen(cell, halves[0]);
                    var secondOpen = grid.IsHalfOpen(cell, halves[1]);
                    var valid = firstOpen != secondOpen;
                    if (valid)
                    {
                        foreach (var edge in UndergroundRoomHalves.Edges(firstOpen ? halves[1] : halves[0]))
                        {
                            valid &= grid.IsSolid(cell + UndergroundRoomDirections.Step(edge));
                        }
                    }

                    if (!valid)
                    {
                        errors.Add(Error("the half cell at " + CellName(cell) + " needs flat cells at its level across both"
                            + " edges of one half and solid cells across both edges of the other."));
                    }
                }
            }
        }

        // Rule 11: a chasm cell borders only solid cells, chasm cells, bridges across it, and flat
        // cells, the open ones at its level.
        private void CheckChasms(UndergroundRoomGrid grid, List<string> errors)
        {
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.Kind(cell) != UndergroundRoomCellKind.Chasm)
                    {
                        continue;
                    }

                    var name = "the chasm cell at " + CellName(cell);
                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        var neighbor = cell + UndergroundRoomDirections.Step(direction);
                        var kind = grid.Kind(neighbor);
                        if (grid.IsSolid(neighbor))
                        {
                            continue;
                        }

                        if (kind != UndergroundRoomCellKind.Chasm && !grid.IsFlat(neighbor)
                            && !(kind == UndergroundRoomCellKind.Bridge
                                && !UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(neighbor))))
                        {
                            errors.Add(Error(CellName(neighbor) + " beside " + name
                                + " must be rock, a chasm cell, a bridge cell across the chasm, or a flat cell."));
                            continue;
                        }

                        if (grid.Level(neighbor) != grid.Level(cell))
                        {
                            errors.Add(Error(CellName(neighbor) + " beside " + name + " must have the chasm cell's level."));
                        }
                    }
                }
            }
        }

        // Rule 12: a bridge cell leads from a flat cell without water or a bridge cell of its
        // direction at its level to another. A bridge over a chasm has a chasm cell on each side.
        // A bridge over water is a cell of the water itself, with a flat cell of that water on
        // each side, both at one level, its bed, and the cells of one bridge over water share
        // their bed. No water lies at a bridge's end, where a waterfall into the water below the
        // bridge would pass through the bridge's end, since water rule 5 leaves a waterfall's
        // edges open; water at an end where no water may lie at all, such as a drop's cell, is
        // water rule 2's to report.
        private void CheckBridges(UndergroundRoomGrid grid, List<string> errors)
        {
            var overWater = new List<Vector2Int>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.Kind(cell) != UndergroundRoomCellKind.Bridge)
                    {
                        continue;
                    }

                    var name = "the bridge cell at " + CellName(cell);
                    var along = grid.BridgeDirection(cell);
                    foreach (var direction in new[] { along, UndergroundRoomDirections.Opposite(along) })
                    {
                        var end = cell + UndergroundRoomDirections.Step(direction);
                        var bridge = grid.Kind(end) == UndergroundRoomCellKind.Bridge && grid.BridgeDirection(end) == along;
                        if (!(grid.IsFlat(end) || bridge) || grid.Level(end) != grid.Level(cell))
                        {
                            errors.Add(Error(name + " needs a flat cell or a bridge cell of its direction at its level at its "
                                + UndergroundRoomDirections.Name(direction) + " end, at " + CellName(end) + "."));
                        }
                        else if (!bridge && grid.IsWater(end) && ForbiddenGround(grid, end) == null)
                        {
                            errors.Add(Error(name + " has " + WaterName(grid, end) + " at its " + UndergroundRoomDirections.Name(direction)
                                + " end; a bridge ends on a flat cell without water or on a bridge cell of its direction, so move the water off that cell."));
                        }
                    }

                    var sides = BridgeSides(grid, cell);
                    // Water on a chasm cell is rule 2's to report.
                    var chasmSide = Array.FindIndex(sides, side => grid.Kind(side) == UndergroundRoomCellKind.Chasm);
                    var waterSide = Array.FindIndex(sides, side => grid.IsWater(side) && grid.Kind(side) != UndergroundRoomCellKind.Chasm);
                    if (chasmSide >= 0 && waterSide >= 0)
                    {
                        errors.Add(Error(name + " has the chasm cell at " + CellName(sides[chasmSide]) + " on one side and "
                            + WaterName(grid, sides[waterSide]) + " on the other; a bridge crosses either a chasm, with a chasm cell on each side, "
                            + "or water, with a flat cell of that water on each side."));
                        continue;
                    }

                    if (!grid.IsWater(cell))
                    {
                        foreach (var side in sides)
                        {
                            if (grid.Kind(side) == UndergroundRoomCellKind.Chasm)
                            {
                                continue;
                            }

                            var hint = grid.IsWater(side)
                                ? "; a bridge over water is a cell of that water too, so mark " + name + " with '"
                                    + grid.WaterBodies[grid.WaterBody(side)].Mark + "' in the water layer"
                                : string.Empty;
                            errors.Add(Error(CellName(side) + " beside " + name + " must be a chasm cell (~)" + hint + "."));
                        }

                        continue;
                    }

                    var wrong = Array.FindAll(sides, side => !grid.IsFlat(side) || grid.WaterBody(side) != grid.WaterBody(cell));
                    if (wrong.Length > 0)
                    {
                        var cells = Array.ConvertAll(wrong, CellName);
                        errors.Add(Error(WaterName(grid, cell) + " lies below a bridge, so "
                            + (cells.Length == 1 ? "the cell beside it at " + cells[0] + " must be a flat cell" : "the cells beside it at " + cells[0] + " and " + cells[1] + " must be flat cells")
                            + " of that water."));
                        continue;
                    }

                    if (grid.Level(sides[0]) != grid.Level(sides[1]))
                    {
                        errors.Add(Error("the cells at " + CellName(sides[0]) + " and " + CellName(sides[1]) + " beside " + name + " lie at "
                            + LevelName(grid.Level(sides[0])) + " and " + LevelName(grid.Level(sides[1])) + "; the bed below a bridge over water, "
                            + "between them, lies at one level."));
                        continue;
                    }

                    overWater.Add(cell);
                }
            }

            foreach (var cell in overWater)
            {
                var next = cell + UndergroundRoomDirections.Step(grid.BridgeDirection(cell));
                if (overWater.Contains(next) && grid.BridgeDirection(next) == grid.BridgeDirection(cell) && grid.BedLevel(next) != grid.BedLevel(cell))
                {
                    errors.Add(Error("the bridge cells at " + CellName(cell) + " and " + CellName(next) + " have their beds at "
                        + LevelName(grid.BedLevel(cell)) + " and " + LevelName(grid.BedLevel(next)) + "; the cells of one bridge over water share their bed."));
                }
            }
        }

        // The cells on the two sides of a bridge cell, across the way it is crossed.
        private static Vector2Int[] BridgeSides(UndergroundRoomGrid grid, Vector2Int bridge)
        {
            return Array.ConvertAll(
                UndergroundRoomDirections.Across(grid.BridgeDirection(bridge)),
                direction => bridge + UndergroundRoomDirections.Step(direction));
        }

        // Whether both sides of a bridge cell over water are flat cells of its water at one level,
        // as rule 12 asks.
        private static bool HasWaterSides(UndergroundRoomGrid grid, Vector2Int bridge)
        {
            var sides = BridgeSides(grid, bridge);
            return Array.TrueForAll(sides, side => grid.IsFlat(side) && grid.WaterBody(side) == grid.WaterBody(bridge))
                && grid.Level(sides[0]) == grid.Level(sides[1]);
        }

        // Rule 13: a Frame or a Shaft opens to a flat entry cell, with rock around its cell.
        private void CheckFramesAndShafts(UndergroundRoomGrid grid, List<string> errors)
        {
            foreach (var opening in grid.Openings)
            {
                if (opening.Kind != UndergroundRoomOpeningKind.Frame && opening.Kind != UndergroundRoomOpeningKind.Shaft)
                {
                    continue;
                }

                var name = "the " + UndergroundRoomOpeningKinds.Piece(opening.Kind) + " '" + opening.Mark + "'";
                if (!grid.IsFlat(opening.Entry))
                {
                    errors.Add(Error("the entry cell of " + name + " at " + CellName(opening.Entry)
                        + " must be a flat cell."));
                }

                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = opening.First + UndergroundRoomDirections.Step(direction);
                    if (neighbor != opening.Entry && grid.Kind(neighbor) != UndergroundRoomCellKind.Rock)
                    {
                        errors.Add(Error(CellName(neighbor) + " beside " + name + " must be rock (#)."));
                    }
                }
            }
        }

        // Rule 9: the room has an opening, and every entry cell is reached from every other, by
        // the steps of Reach.
        private void CheckPaths(UndergroundRoomGrid grid, List<string> errors)
        {
            if (grid.Openings.Count == 0)
            {
                errors.Add(Error("the room needs at least one opening, " + OpeningNames(grid.Kit) + "."));
                return;
            }

            var entries = Entries(grid);
            if (entries.Count == 0 || entries.Count < 2 && Drops.Count == 0)
            {
                return;
            }

            var reached = Reach(grid, entries, new[] { entries[0].Entry });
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

            foreach (var drop in Drops)
            {
                var cell = DropCell(drop);
                if (!reached[cell.x, cell.y])
                {
                    errors.Add(Error("the drop '" + drop.mark + "' at " + CellName(cell)
                        + " cannot be reached from the entry cell of the opening '" + entries[0].Mark + "' at "
                        + CellName(entries[0].Entry) + "."));
                }
            }
        }

        // The openings whose entry cell is flat, and for a StairDown at the stair's level; any
        // other entry cell is the error of its opening.
        private static List<UndergroundRoomOpening> Entries(UndergroundRoomGrid grid)
        {
            var entries = new List<UndergroundRoomOpening>();
            foreach (var opening in grid.Openings)
            {
                if (grid.IsFlat(opening.Entry)
                    && (opening.Kind != UndergroundRoomOpeningKind.StairDown || grid.Level(opening.Entry) == grid.Level(opening.First)))
                {
                    entries.Add(opening);
                }
            }

            return entries;
        }

        // Every cell that a walker reaches from the start cells, on dry floor, by the steps of
        // ReachStates.
        private static bool[,] Reach(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries, IEnumerable<Vector2Int> starts)
        {
            var states = ReachStates(grid, entries, starts);
            var reached = new bool[grid.Columns, grid.Rows];
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    for (var state = 0; state < WalkStates; state++)
                    {
                        reached[column, row] |= states[column, row, state];
                    }
                }
            }

            return reached;
        }

        // Every state of a walker that it reaches from the start cells, on dry floor, by the steps
        // of TryEnter and CanStep that the deep water lets through, as CanWade says. A walker's
        // state is its cell, whether it walks on the bed below a bridge over water rather than on
        // the bridge's deck, and whether it stands where the water is deep, at WalkState.
        private static bool[,,] ReachStates(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries, IEnumerable<Vector2Int> starts)
        {
            var states = new bool[grid.Columns, grid.Rows, WalkStates];
            var queue = new Queue<(Vector2Int Cell, bool Bed, bool Deep)>();
            foreach (var start in starts)
            {
                states[start.x, start.y, WalkState(false, false)] = true;
                queue.Enqueue((start, false, false));
            }

            while (queue.Count > 0)
            {
                var (cell, bed, deep) = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    // Dry cells have only one state. Wet cells may have a bed or another depth.
                    var next = cell + UndergroundRoomDirections.Step(direction);
                    if (!grid.Contains(next) || (!grid.IsWater(next) && states[next.x, next.y, WalkState(false, false)]))
                    {
                        continue;
                    }

                    if (!TryEnter(grid, entries, cell, bed, direction, out var to, out var toBed)
                        || !CanStep(grid, cell, bed, to, toBed, direction)
                        || !CanWade(grid, cell, bed, deep, direction, toBed, out var arrivesDeep)
                        || states[to.x, to.y, WalkState(toBed, arrivesDeep)])
                    {
                        continue;
                    }

                    states[to.x, to.y, WalkState(toBed, arrivesDeep)] = true;
                    queue.Enqueue((to, toBed, arrivesDeep));
                }
            }

            return states;
        }

        // A walker's states in a cell, and the index of one: on a bridge's bed or not, deep or not.
        private const int WalkStates = 4;

        private static int WalkState(bool bed, bool deep)
        {
            return (bed ? 2 : 0) + (deep ? 1 : 0);
        }

        // Whether a step from the cell, on the bed below a bridge over water when bed is set,
        // crosses the cell's edge in the direction into its walkable neighbor, and onto which of
        // the neighbor's floors: into a bridge cell over water along the bridge onto its deck, or
        // onto its bed from the bed of the bridge cell before it, and across the bridge onto its
        // bed, which a walker reaches only below a bridge that leaves a walker's height above it,
        // as UndergroundRoomWater.IsBedOpen says.
        private static bool TryEnter(
            UndergroundRoomGrid grid,
            List<UndergroundRoomOpening> entries,
            Vector2Int cell,
            bool bed,
            UndergroundRoomDirection direction,
            out Vector2Int to,
            out bool toBed)
        {
            to = cell + UndergroundRoomDirections.Step(direction);
            toBed = EntersBed(grid, to, bed, direction);
            return IsWalkable(grid, entries, to)
                && (!toBed || UndergroundRoomWater.IsBedOpen(grid, to))
                && CanCross(grid, cell, bed, direction)
                && CanCross(grid, to, toBed, UndergroundRoomDirections.Opposite(direction));
        }

        // Whether a step in the direction into the cell comes onto the bed below a bridge over water
        // rather than onto its deck: across the bridge, and along it from the bed before it.
        private static bool EntersBed(UndergroundRoomGrid grid, Vector2Int to, bool bed, UndergroundRoomDirection direction)
        {
            return grid.IsWaterBridge(to) && (bed || !UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(to)));
        }

        // The level of the floor that a walker in the cell walks on: below a bridge over water,
        // on its bed when bed is set.
        private static int FloorLevel(UndergroundRoomGrid grid, Vector2Int cell, bool bed)
        {
            return bed ? grid.BedLevel(cell) : grid.Level(cell);
        }

        // The levels of that floor along the cell's edge in the direction, as EdgeLevels gives them.
        private static void FloorEdgeLevels(UndergroundRoomGrid grid, Vector2Int cell, bool bed, UndergroundRoomDirection direction, out int start, out int end)
        {
            if (bed)
            {
                start = end = grid.BedLevel(cell);
                return;
            }

            grid.EdgeLevels(cell, direction, out start, out end);
        }

        // A cell of floor without a piece, a slope cell, a half cell, a bridge cell, or an entry
        // cell.
        private static bool IsWalkable(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries, Vector2Int cell)
        {
            if (!grid.Contains(cell))
            {
                return false;
            }

            var kind = grid.Kind(cell);
            if (kind == UndergroundRoomCellKind.Floor || kind == UndergroundRoomCellKind.Stair
                || kind == UndergroundRoomCellKind.Half || kind == UndergroundRoomCellKind.Bridge)
            {
                return true;
            }

            foreach (var opening in entries)
            {
                if (opening.Entry == cell)
                {
                    return true;
                }
            }

            return false;
        }

        // A step that TryEnter lets across the edge between two walkable neighbors: through a
        // slope cell between its two ends, or between the floors of two cells at the same level
        // without a partition between them, onto and off a half cell across the edges of its open
        // half, onto and off a bridge's deck along it, and onto and off the bed below a bridge
        // over water.
        private static bool CanStep(UndergroundRoomGrid grid, Vector2Int from, bool fromBed, Vector2Int to, bool toBed, UndergroundRoomDirection direction)
        {
            if (grid.Kind(from) == UndergroundRoomCellKind.Stair || grid.Kind(to) == UndergroundRoomCellKind.Stair)
            {
                return true;
            }

            return FloorLevel(grid, from, fromBed) == FloorLevel(grid, to, toBed)
                && grid.EdgeMark(from, direction) != UndergroundRoomEdgeMark.Partition;
        }

        // Whether a step leaves or enters the cell across its edge in the direction, on the bed
        // below a bridge over water when bed is set: the bed is crossed across the bridge, and
        // along it only to and from the bed of the next bridge cell, since below a bridge's ends
        // the rock closes it.
        private static bool CanCross(UndergroundRoomGrid grid, Vector2Int cell, bool bed, UndergroundRoomDirection direction)
        {
            if (!bed)
            {
                return CanCross(grid, cell, direction);
            }

            return !UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(cell))
                || grid.IsWaterBridge(cell + UndergroundRoomDirections.Step(direction));
        }

        // Whether a step leaves or enters the cell across its edge in the direction.
        private static bool CanCross(UndergroundRoomGrid grid, Vector2Int cell, UndergroundRoomDirection direction)
        {
            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Stair:
                    return UndergroundRoomDirections.SameAxis(direction, grid.StairDirection(cell));
                case UndergroundRoomCellKind.Bridge:
                    return UndergroundRoomDirections.SameAxis(direction, grid.BridgeDirection(cell));
                case UndergroundRoomCellKind.Half:
                    foreach (var half in grid.Halves(cell))
                    {
                        if (UndergroundRoomHalves.HasEdge(half, direction) && grid.IsHalfOpen(cell, half))
                        {
                            return true;
                        }
                    }

                    return false;
                default:
                    return true;
            }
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
                errors.Add(Error("World '" + manifest.worldId + "' has no place '" + PlaceId + "', which the file names; "
                    + UndergroundRoomSync.RunTheSync + "."));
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

            var origin = Origin;
            var size = Size;
            var bounds = place.bounds;
            if (Mathf.Abs(bounds.minimumX - origin.x) > BoundsTolerance
                || Mathf.Abs(bounds.minimumZ - origin.y) > BoundsTolerance
                || Mathf.Abs(bounds.maximumX - (origin.x + size.x)) > BoundsTolerance
                || Mathf.Abs(bounds.maximumZ - (origin.y + size.y)) > BoundsTolerance)
            {
                errors.Add(Error("the place '" + PlaceId + "' lies at x " + Meters(bounds.minimumX) + " to " + Meters(bounds.maximumX)
                    + " and z " + Meters(bounds.minimumZ) + " to " + Meters(bounds.maximumZ) + "; the map's origin and size give x "
                    + Meters(origin.x) + " to " + Meters(origin.x + size.x) + " and z " + Meters(origin.y) + " to "
                    + Meters(origin.y + size.y) + "; " + UndergroundRoomSync.RunTheSync + "."));
            }
        }

        private void CheckTransition(WorldManifestDocument manifest, string owner, string transitionId, List<string> errors)
        {
            foreach (var transition in manifest.transitions ?? Array.Empty<WorldTransitionDocument>())
            {
                if (transition == null || !string.Equals(transition.id, transitionId, StringComparison.Ordinal))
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

                errors.Add(Error(owner + " names the transition '" + transitionId + "', which has no end in the place '"
                    + PlaceId + "'; " + UndergroundRoomSync.RunTheSync + "."));
                return;
            }

            errors.Add(Error(owner + " names the transition '" + transitionId + "', which World '" + manifest.worldId
                + "' does not have; " + UndergroundRoomSync.RunTheSync + "."));
        }

        // The kit's openings for messages: "a StairUp or a StairDown".
        private static string OpeningNames(UndergroundRoomKit kit)
        {
            var names = new List<string>();
            foreach (var kind in kit.Openings)
            {
                names.Add("a " + UndergroundRoomOpeningKinds.Piece(kind));
            }

            return UndergroundRoomText.List(names, "or");
        }

        // The kit's openings in the wall for messages: "a StairUp".
        private static string WallOpeningNames(UndergroundRoomKit kit)
        {
            var names = new List<string>();
            foreach (var kind in kit.Openings)
            {
                if (UndergroundRoomOpeningKinds.InWall(kind))
                {
                    names.Add("a " + UndergroundRoomOpeningKinds.Piece(kind));
                }
            }

            return UndergroundRoomText.List(names, "or");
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

        private static int IndexOfMark(IReadOnlyList<UndergroundRoomDropDocument> drops, char mark)
        {
            for (var index = 0; index < drops.Count; index++)
            {
                if (drops[index] != null && !string.IsNullOrEmpty(drops[index].mark) && drops[index].mark[0] == mark)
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

        // A level as the levels layer writes it, with its height: "level 5 at 2.5 m". A level that
        // the layer cannot hold has its height only.
        private static string LevelName(int level)
        {
            var height = Meters(level * LevelHeight);
            return level < LowestCaveLevel || level > HighestLevel ? height : "level " + LevelMark(level) + " at " + height;
        }

        private string UnknownCharacter(string field, char character, Vector2Int cell)
        {
            return Error(field + " has the unknown character '" + character + "' at " + CellName(cell) + ".");
        }

        private string NotAllowed(string field, char character, Vector2Int cell, UndergroundRoomKit kit)
        {
            return Error(field + " has the character '" + character + "' at " + CellName(cell) + ", which the kit "
                + kit.Name + " does not allow.");
        }

        private string Error(string sentence)
        {
            return FilePath + ": " + sentence;
        }
    }
}
