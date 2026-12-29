using System;
using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The rules of an underground room's map: each test breaks one rule on a small map and finds
    // exactly one error, which names the file and, where it applies, the cell.
    public sealed class UndergroundRoomMapTests
    {
        [Test]
        public void ASmallRoomIsValid()
        {
            AssertValid(Map(WithStairUp(Rows())));
        }

        [Test]
        public void AtmosphereIsOptionalAndMustNameAPreset()
        {
            var document = WithStairUp(Rows());
            Assert.That(Map(document).Atmosphere, Is.EqualTo(UndergroundAtmosphere.Default));
            document.atmosphere = "Mineral";
            AssertValid(Map(document));
            Assert.That(Map(document).Atmosphere, Is.EqualTo(UndergroundAtmosphere.Mineral));
            document.atmosphere = "Mist";
            AssertError(Map(document), "atmosphere must be Default or Mineral");
        }

        [Test]
        public void RoundingIsOptInAndLeavesTheEditableRowsAlone()
        {
            var rows = new[] { "#########", "#.......#", "#.......#", "F.......#", "#.......#", "#.......#", "#########" };
            var document = CaveDocument(rows.ToArray(), null, Frame());
            Assert.That(Layout(document).HalfFloors, Is.Empty);
            document.roundCorners = true;
            var map = Map(document);
            AssertValid(map);
            var grid = map.CreateGrid();
            Assert.That(grid.OpenHalf(new Vector2Int(1, 1)), Is.EqualTo(UndergroundRoomHalf.SouthEast));
            Assert.That(grid.OpenHalf(new Vector2Int(7, 1)), Is.EqualTo(UndergroundRoomHalf.SouthWest));
            Assert.That(grid.OpenHalf(new Vector2Int(1, 5)), Is.EqualTo(UndergroundRoomHalf.NorthEast));
            Assert.That(grid.OpenHalf(new Vector2Int(7, 5)), Is.EqualTo(UndergroundRoomHalf.NorthWest));
            Assert.That(Layout(document).HalfFloors, Has.Count.EqualTo(4));
            Assert.That(document.rows, Is.EqualTo(rows));
            document.roundCorners = false;
            Assert.That(Layout(document).HalfFloors, Is.Empty);
            var masonry = WithStairUp(Rows());
            masonry.roundCorners = true;
            AssertError(Map(masonry), "roundCorners is only available for the Cave kit");
        }

        [Test]
        public void AThickRockBendTakesTheAdjoiningFloorHeight()
        {
            var document = CaveDocument(
                new[] { "#########", "#####...#", "#####...#", "F.......#", "#.......#", "#.......#", "#########" },
                new[] { "000000000", "000004440", "000004440", "444444440", "044444440", "044444440", "000000000" }, Frame());
            document.roundCorners = true;
            AssertValid(Map(document));
            var corner = new Vector2Int(4, 2);
            var grid = Map(document).CreateGrid();
            Assert.That(grid.Kind(corner), Is.EqualTo(UndergroundRoomCellKind.Half));
            Assert.That(grid.OpenHalf(corner), Is.EqualTo(UndergroundRoomHalf.SouthEast));
            Assert.That(grid.Level(corner), Is.EqualTo(4));
            Assert.That(document.levels[2][4], Is.EqualTo('0'));
            document.levels[2] = "000003440";
            Assert.That(Map(document).CreateGrid().Kind(corner), Is.EqualTo(UndergroundRoomCellKind.Rock));
        }

        [Test]
        public void RoundingLeavesThinDividersTightPassagesAndAuthoredDiagonalsAlone()
        {
            var document = CaveDocument(new[] { "#########", "#...#...#", "F...#...#", "#.......#", "#########" }, null, Frame());
            document.roundCorners = true;
            var grid = Map(document).CreateGrid();
            AssertValid(Map(document));
            var authored = CaveRoom();
            authored.roundCorners = true;
            AssertValid(Map(authored));
            Assert.That(Map(authored).CreateGrid().Kind(new Vector2Int(1, 1)), Is.EqualTo(UndergroundRoomCellKind.Half));
            Assert.That(grid.Kind(new Vector2Int(4, 2)), Is.EqualTo(UndergroundRoomCellKind.Rock));
            Assert.That(grid.Kind(new Vector2Int(2, 2)), Is.EqualTo(UndergroundRoomCellKind.Floor));
            var passage = CaveDocument(new[] { "#######", "F.....#", "#.....#", "#######" }, null, Frame());
            passage.roundCorners = true;
            Assert.That(Layout(passage).HalfFloors, Is.Empty);
        }

        [Test]
        public void ThePlaceIsTheFileName()
        {
            Assert.That(Map(WithStairUp(Rows())).PlaceId, Is.EqualTo(PlaceId));
        }

        [Test]
        public void TheFormatVersionIsTwo()
        {
            var document = WithStairUp(Rows());
            document.formatVersion = 1;
            AssertError(Map(document), "formatVersion is 1; the format is 2, which adds origin, an opening's surface and way, and drops");
        }

        [Test]
        public void TheKitIsNamed()
        {
            var document = WithStairUp(Rows());
            document.kit = " ";
            AssertError(Map(document), "kit names no kit");
        }

        [Test]
        public void TheRowsAreNotEmpty()
        {
            AssertError(Map(Document(Array.Empty<string>())), "rows holds no row");
        }

        [Test]
        public void EveryRowHasTheSameLength()
        {
            var rows = Rows();
            rows[3] = "#...#";
            AssertError(Map(WithStairUp(rows)), "row 3 has 5 cells");
        }

        [Test]
        public void LevelsAndPartitionsHaveTheShapeOfTheRows()
        {
            var document = WithStairUp(Rows());
            document.levels = new[] { "000000", "000000", "000000", "000000", "000000" };
            AssertError(Map(document), "levels has 5 rows");

            document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", ".....", "......", "......", "......" };
            AssertError(Map(document), "partitions row 2 has 5 characters");
        }

        [Test]
        public void EveryCharacterIsKnown()
        {
            var rows = Rows();
            rows[3] = "#.?..#";
            AssertError(Map(WithStairUp(rows)), "rows has the unknown character '?' at column 2, row 3");

            var document = WithStairUp(Rows());
            document.levels = new[] { "000000", "000000", "000000", "000X00", "000000", "000000" };
            AssertError(Map(document), "levels has the unknown character 'X' at column 3, row 3");

            document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "......", "......", "..+...", "......" };
            AssertError(Map(document), "partitions has the unknown character '+' at column 2, row 4");
        }

        [Test]
        public void EveryMarkIsDeclared()
        {
            var rows = Rows();
            rows[3] = "#..Q.#";
            AssertError(Map(WithStairUp(rows)), "the mark 'Q' at column 3, row 3 is declared in none of pieces, openings, and drops");
        }

        [Test]
        public void EveryDeclaredMarkIsUsed()
        {
            var document = WithStairUp(Rows());
            document.pieces = new[] { Piece("b", "Barrel") };
            AssertError(Map(document), "the mark 'b' is declared but stands in no cell");
        }

        [Test]
        public void AMarkIsDeclaredOnce()
        {
            var rows = Rows();
            rows[3] = "#.b..#";
            var document = WithStairUp(rows);
            document.pieces = new[] { Piece("b", "Barrel"), Piece("b", "Crate") };
            AssertError(Map(document), "the mark 'b' is declared more than once");
        }

        [Test]
        public void AMarkIsOneLetterOtherThanTheStairs()
        {
            foreach (var mark in new[] { "n", "bb", "1" })
            {
                var document = WithStairUp(Rows());
                document.pieces = new[] { Piece(mark, "Barrel") };
                AssertError(Map(document), "the mark '" + mark + "' of pieces[0] must be one ASCII letter");
            }
        }

        [Test]
        public void TheOuterRingIsRockOrAStairUp()
        {
            var rows = Rows();
            rows[3] = "#.....";
            AssertError(Map(WithStairUp(rows)), "column 5, row 3 lies on the map's outer ring");
        }

        [Test]
        public void OpenCellsNeverTouchOnlyAtACorner()
        {
            AssertError(
                Map(WithStairUp("#A####", "#A####", "#...##", "#...##", "####.#", "######")),
                "the open cells at column 3, row 3 and column 4, row 4 touch only at a corner");
        }

        [Test]
        public void AStairCellRisesHalfAMeterOrOneMeter()
        {
            var document = StairRoom("000300");
            AssertError(Map(document), "the stair cell at column 2, row 3 rises 1.5 m", "a stair cell rises 0.5 m or 1 m");

            AssertValid(Map(StairRoom("000100")));
            AssertValid(Map(StairRoom("000200")));
        }

        [Test]
        public void AStairCellStartsOnAFlatCellAtItsLevel()
        {
            AssertError(Map(StairRoom("010100")), "the stair cell at column 2, row 3 needs a flat cell at its own level", "column 1, row 3");
        }

        [Test]
        public void AStairCellEndsOnAFlatCell()
        {
            var document = StairRoom("000100");
            document.rows[3] = "#.e#.#";
            AssertError(Map(document), "the stair cell at column 2, row 3 needs a flat cell at its high end, at column 3, row 3");
        }

        [Test]
        public void AnOpeningStandsInTwoCellsInLine()
        {
            var document = Document(Rows(), StairUp(toward: "east"));
            AssertError(Map(document), "the opening 'A' at column 1, row 0 must stand in exactly two cells");
        }

        [Test]
        public void AStairUpOpensToAFlatCell()
        {
            var rows = Rows();
            rows[2] = "##...#";
            AssertError(Map(WithStairUp(rows)), "the entry cell of the StairUp 'A' at column 1, row 2 must be a flat cell");
        }

        [Test]
        public void AStairUpHasRockBesideIt()
        {
            var rows = Rows();
            rows[1] = "#A.###";
            AssertError(Map(WithStairUp(rows)), "column 2, row 1 beside the StairUp 'A' must be rock");
        }

        [Test]
        public void AStairDownIsValidInAFloorOfItsLevel()
        {
            AssertValid(Map(StairDownRoom()));
        }

        [Test]
        public void TheCellsOfAStairDownHaveOneLevel()
        {
            var document = StairDownRoom();
            document.levels = new[] { "000000", "000000", "000000", "000000", "000100", "000000" };
            AssertError(Map(document), "the two cells of the StairDown 'D' at column 3, row 3 and column 3, row 4 must have the same level");
        }

        [Test]
        public void AStairDownOpensToAFlatCellAtItsLevel()
        {
            var document = StairDownRoom();
            document.levels = new[] { "000000", "000000", "000100", "000000", "000000", "000000" };
            AssertError(Map(document), "the entry cell of the StairDown 'D' at column 3, row 2");
        }

        [Test]
        public void AStairDownHasRockOrFloorOfItsLevelBesideIt()
        {
            var document = StairDownRoom();
            document.levels = new[] { "000000", "000000", "000000", "001000", "000000", "000000" };
            AssertError(Map(document), "column 2, row 3 beside the StairDown 'D' must be rock (#) or a flat cell at the stair's level");
        }

        [Test]
        public void NoPartitionLiesOnTheEdgeOfAStairDown()
        {
            var document = StairDownRoom();
            document.partitions = new[] { "......", "......", "......", "...|..", "......", "......" };
            AssertError(Map(document), "a partition or a gateway lies on the west edge of the StairDown 'D' at column 3, row 3");
        }

        [Test]
        public void APartitionLiesBetweenFlatCellsOfOneLevel()
        {
            var document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "...|..", "......", "......", "......" };
            AssertValid(Map(document));

            document.levels = new[] { "000000", "000000", "001000", "000000", "000000", "000000" };
            AssertError(Map(document), "the partition on the west edge of column 3, row 2 must lie between two flat cells of the same level");

            document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "......", ".G....", "......", "......" };
            AssertError(Map(document), "the gateway on the west edge of column 1, row 3");

            document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "......", "......", ".._...", "......" };
            AssertError(Map(document), "the partition on the south edge of column 2, row 4");
        }

        [Test]
        public void APieceTurnsInQuarters()
        {
            AssertError(Map(PieceRoom(Piece("b", "Barrel", turnDegrees: 45))), "the piece 'b' turns 45 degrees");
        }

        [Test]
        public void APieceStandsNearItsCellsCenter()
        {
            AssertError(Map(PieceRoom(Piece("b", "Barrel", east: 1.1f))), "the piece 'b' stands too far from its cell's center");
            AssertError(Map(PieceRoom(Piece("b", "Barrel", north: -1.01f))), "the piece 'b' stands too far from its cell's center");
            AssertValid(Map(PieceRoom(Piece("b", "Barrel", east: 1f, north: -1f))));
        }

        [Test]
        public void APieceNamesNoPieceTheLayoutPlaces()
        {
            foreach (var name in UndergroundRoomMap.LayoutPieces)
            {
                AssertError(Map(PieceRoom(Piece("b", name))), "the piece 'b' names '" + name + "', which the layout places itself");
            }
        }

        [Test]
        public void AnOpeningIsAStairUpOrAStairDownWithAWay()
        {
            var opening = StairUp();
            opening.piece = "Ladder";
            AssertError(Map(Document(Rows(), opening)), "the opening 'A' names the piece 'Ladder'");

            AssertError(Map(Document(Rows(), StairUp(toward: "up"))), "the opening 'A' leads toward 'up'");
        }

        [Test]
        public void ARoomHasAnOpening()
        {
            AssertError(Map(Document(new[] { "######", "#....#", "#....#", "######" })), "the room needs at least one opening");
        }

        [Test]
        public void EveryEntryCellIsReachedFromEveryOther()
        {
            var document = TwoEntryRoom("...|...");
            AssertError(
                Map(document),
                "the entry cell of the opening 'D' at column 5, row 2 cannot be reached from the entry cell of the opening 'A' at column 1, row 2");
        }

        [Test]
        public void AGatewayLetsThePathThrough()
        {
            var document = TwoEntryRoom("...|...");
            document.partitions[3] = "...G...";
            AssertValid(Map(document));
        }

        [Test]
        public void CellsWithAPieceBlockThePath()
        {
            var document = TwoEntryRoom(".......");
            for (var row = 2; row <= 4; row++)
            {
                document.rows[row] = document.rows[row].Substring(0, 3) + "b" + document.rows[row].Substring(4);
            }

            document.pieces = new[] { Piece("b", "Barrel") };
            AssertError(Map(document), "the entry cell of the opening 'D' at column 5, row 2 cannot be reached");
        }

        [Test]
        public void StairCellsJoinLevelsOnThePath()
        {
            var document = TwoEntryRoom(".......");
            document.levels = new[] { "0000000", "0000000", "0000110", "0000110", "0000110", "0000000" };
            AssertError(Map(document), "cannot be reached");

            document.rows[2] = "#..e..#";
            document.rows[3] = "#..e.D#";
            document.rows[4] = "#..e.D#";
            AssertValid(Map(document));
        }

        [Test]
        public void AFittingManifestAddsNoError()
        {
            var map = Map(StairDownRoom());
            var errors = map.Validate(Manifest());
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
        }

        [Test]
        public void ThePlaceExistsAndIsUnderground()
        {
            var manifest = Manifest();
            manifest.places[1].id = "elsewhere";
            AssertError(Map(StairDownRoom()).Validate(manifest), "World 'test-world' has no place 'test-room'");

            manifest = Manifest();
            manifest.places[1].kind = WorldPlaceKinds.Surface;
            AssertError(Map(StairDownRoom()).Validate(manifest), "the place 'test-room' is of kind 'surface'");
        }

        [Test]
        public void ThePlaceIsTheMapsOriginAndSize()
        {
            var manifest = Manifest();
            manifest.places[1].bounds.maximumZ -= 2f;
            AssertError(Map(StairDownRoom()).Validate(manifest),
                "the place 'test-room' lies at x 0 m to 12 m and z 1000 m to 1010 m; the map's origin and size give x 0 m to 12 m and z 1000 m to 1012 m",
                UndergroundRoomSync.MenuPath);

            var moved = StairDownRoom();
            moved.origin.x = 2f;
            AssertError(Map(moved).Validate(Manifest()), "the map's origin and size give x 2 m to 14 m");
        }

        [Test]
        public void EveryOpeningNamesATransitionOfThePlace()
        {
            var manifest = Manifest();
            manifest.transitions[1].id = "other";
            AssertError(Map(StairDownRoom()).Validate(manifest),
                "the opening 'D' names the transition 'test-down', which World 'test-world' does not have", UndergroundRoomSync.MenuPath);

            manifest = Manifest();
            manifest.transitions[0].ends[1].placeId = "surface";
            AssertError(Map(StairDownRoom()).Validate(manifest), "the opening 'A' names the transition 'test-entry', which has no end in the place 'test-room'");

            manifest = Manifest();
            var withDrop = StairDownRoom();
            withDrop.rows[2] = "#...P#";
            withDrop.drops = new[] { Drop() };
            AssertError(Map(withDrop).Validate(manifest), "the drop 'P' names the transition 'test-pit', which World 'test-world' does not have");
        }

        [Test]
        public void AnOpeningsSurfaceNamesAnEntranceThatPairsWithIt()
        {
            var opening = Shaft();
            opening.surface = Surface("Trapdoor");
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L' names the unknown entrance 'Trapdoor'; the entrances are Hatch, Mouth, Pit, and Custom");

            opening = Shaft();
            opening.surface = Surface("Mouth");
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L', a Shaft, has the entrance Mouth, which pairs with a Frame; a Shaft's entrance is Hatch or Custom");

            opening = Frame();
            opening.surface = Surface("Pit");
            AssertError(Map(CaveRoomWith(frame: opening)), "the opening 'F', a Frame, has the entrance Pit, which pairs with a drop; a Frame's entrance is Mouth or Custom");

            opening = Shaft();
            opening.surface = Surface("Hatch", facing: "up");
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L' has an entrance that faces 'up'");

            opening = Shaft();
            opening.surface = Surface("Hatch");
            AssertValid(Map(CaveRoomWith(shaft: opening)));
            opening.surface = new UndergroundRoomSurfaceDocument { entrance = "Custom" };
            AssertValid(Map(CaveRoomWith(shaft: opening)));
        }

        [Test]
        public void AnOpeningThatLeadsOnlyOutHasAClosedEntrance()
        {
            var opening = Shaft();
            opening.way = "in";
            opening.surface = Surface("Hatch");
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L' has the way 'in'; way is both or out");

            opening = Shaft();
            opening.way = UndergroundRoomMap.WayOut;
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L' leads only out but has no surface", "Hatch or Mouth");

            opening.surface = new UndergroundRoomSurfaceDocument { entrance = "Custom" };
            AssertError(Map(CaveRoomWith(shaft: opening)), "the opening 'L' leads only out, but its entrance Custom has no closed look");

            opening.surface = Surface("Hatch");
            AssertValid(Map(CaveRoomWith(shaft: opening)));
        }

        [Test]
        public void ADropStandsOnFreeFloorWithAPitAbove()
        {
            AssertValid(Map(CaveRoomWith(drop: Drop())));

            var drop = Drop();
            drop.surface = Surface("Hatch");
            AssertError(Map(CaveRoomWith(drop: drop)), "the drop 'P' has the entrance Hatch, which does not pair with a drop; a drop's entrance is Pit");

            drop = Drop();
            drop.surface = null;
            AssertError(Map(CaveRoomWith(drop: drop)), "the drop 'P' has no surface");

            drop = Drop();
            drop.facing = "down";
            AssertError(Map(CaveRoomWith(drop: drop)), "the drop 'P' faces 'down'");

            drop = Drop();
            drop.transition = " ";
            AssertError(Map(CaveRoomWith(drop: drop)), "the drop 'P' names no transition");

            // On the entry cell of the Frame, at column 1, row 2.
            var document = CaveRoomWith(drop: Drop());
            SetCell(document.rows, 4, 5, '.');
            SetCell(document.rows, 1, 2, 'P');
            AssertError(Map(document), "the drop 'P' at column 1, row 2 is not on free floor: it stands on the entry cell of the opening 'F'");

            document = CaveRoomWith(drop: Drop());
            SetCell(document.rows, 5, 5, 'P');
            AssertError(Map(document), "the drop 'P' at column 4, row 5 must stand in exactly one cell");
        }

        [Test]
        public void ATransitionHasOneEndInARoom()
        {
            var drop = Drop(transition: UndergroundRoomTestMaps.Transition);
            AssertError(Map(CaveRoomWith(drop: drop)), "the mark 'P' names the transition 'test-entry', which the mark 'F' names already");
        }

        [Test]
        public void TheLoaderFindsEveryUnknownAndMissingKey()
        {
            const string valid = "{ \"formatVersion\": 2, \"kit\": \"Cave\", \"origin\": { \"x\": 0, \"z\": 1000 },"
                + " \"rows\": [ \"#####\", \"#...#\", \"#P..#\", \"##L##\" ],"
                + " \"pieces\": [],"
                + " \"openings\": [ { \"mark\": \"L\", \"piece\": \"Shaft\", \"toward\": \"south\", \"transition\": \"test-down\", \"way\": \"both\","
                + " \"surface\": { \"entrance\": \"Hatch\", \"x\": 20, \"z\": 20, \"facing\": \"north\" } } ],"
                + " \"drops\": [ { \"mark\": \"P\", \"facing\": \"south\", \"transition\": \"test-pit\","
                + " \"surface\": { \"entrance\": \"Pit\", \"x\": 40, \"z\": 20, \"facing\": \"north\" } } ] }";
            var map = LoadText(valid);
            AssertValid(map);
            AssertHasError(LoadText(valid.Insert(1, "\"atmosphere\":\"\",")), "atmosphere must be Default or Mineral");
            AssertHasError(LoadText(valid.Insert(1, "\"atmosphere\":null,")), "atmosphere must be Default or Mineral");
            AssertValid(LoadText(valid.Insert(1, "\"roundCorners\":true,")));
            AssertHasError(LoadText(valid.Insert(1, "\"roundCorners\":1,")), "roundCorners must be true or false");
            Assert.That(map.Origin, Is.EqualTo(new Vector2(0f, 1000f)));
            Assert.That(map.Openings[0].surface.entrance, Is.EqualTo("Hatch"));
            Assert.That(map.Drops[0].surface.x, Is.EqualTo(40f));

            foreach (var (from, to, key, noun) in new[]
                     {
                         ("\"kit\"", "\"kitt\": \"Cave\", \"kit\"", "kitt", "a room map"),
                         ("\"x\": 0, \"z\": 1000", "\"x\": 0, \"y\": 0, \"z\": 1000", "origin.y", "origin"),
                         ("\"pieces\": []", "\"pieces\": [ { \"mark\": \"b\", \"piece\": \"Barrel\", \"turn\": 90 } ]", "pieces[0].turn", "a piece"),
                         ("\"way\": \"both\"", "\"way\": \"both\", \"surfce\": {}", "openings[0].surfce", "an opening"),
                         ("\"x\": 20,", "\"x\": 20, \"height\": 1,", "openings[0].surface.height", "a surface"),
                         ("\"facing\": \"south\", \"transition\": \"test-pit\"", "\"facing\": \"south\", \"cell\": 1, \"transition\": \"test-pit\"", "drops[0].cell", "a drop"),
                         ("\"x\": 40,", "\"x\": 40, \"depth\": 3,", "drops[0].surface.depth", "a surface")
                     })
            {
                Assert.That(valid, Does.Contain(from));
                var errors = LoadText(valid.Replace(from, to)).Validate();
                Assert.That(errors, Has.Some.Contains("the key '" + key + "' is no part of the format; the keys of " + noun + " are"), key);
            }

            AssertHasError(LoadText(valid.Replace("\"origin\": { \"x\": 0, \"z\": 1000 },", string.Empty)), "origin is missing");
            AssertHasError(LoadText(valid.Replace("\"x\": 0, \"z\": 1000", "\"x\": 0")), "origin.z is missing");
            AssertHasError(LoadText(valid.Replace("\"x\": 20, \"z\": 20, ", "\"x\": 20, ")), "openings[0].surface.z is missing");
            AssertHasError(LoadText(valid.Replace("\"entrance\": \"Hatch\", \"x\": 20, \"z\": 20, \"facing\": \"north\"", "\"entrance\": \"Custom\", \"x\": 20")),
                "openings[0].surface.x is given, but the entrance Custom takes only its name");

            // Without a surface, the opening's surface is none, not an empty one.
            var rooms = LoadText(valid.Replace(", \"way\": \"both\", \"surface\": { \"entrance\": \"Hatch\", \"x\": 20, \"z\": 20, \"facing\": \"north\" }", string.Empty));
            Assert.That(rooms.Openings[0].surface, Is.Null);
        }

        [Test]
        public void TheLoaderTakesNoRoomListForAMap()
        {
            var directory = Path.Combine(Path.GetTempPath(), "room-maps-" + Guid.NewGuid().ToString("N"));
            try
            {
                var rooms = UndergroundRoomMap.Directory(directory);
                Directory.CreateDirectory(rooms);
                File.WriteAllText(Path.Combine(rooms, UndergroundRoomSync.RoomListName), "# Rooms");
                Assert.That(UndergroundRoomSync.LoadMaps(directory), Is.Empty);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void ACaveRoomIsValid()
        {
            AssertValid(Map(CaveRoom()));
        }

        [Test]
        public void TheKitIsKnown()
        {
            var document = WithStairUp(Rows());
            document.kit = "Granite";
            AssertError(Map(document), "kit names the unknown kit 'Granite'; the known kits are Masonry and Cave");
        }

        [Test]
        public void AMasonryMapHasNoCaveCharacter()
        {
            foreach (var character in new[] { '/', '\\', '~', '=', '|' })
            {
                var rows = Rows();
                SetCell(rows, 2, 3, character);
                AssertError(Map(WithStairUp(rows)), "rows has the character '" + character + "' at column 2, row 3, which the kit Masonry does not allow");
            }
        }

        [Test]
        public void ACaveMapHasNoMasonryOpening()
        {
            var document = CaveRoom();
            document.openings[0] = StairUp("F");
            AssertError(Map(document), "the opening 'F' names the piece 'StairUp', which the kit Cave does not allow");
        }

        [Test]
        public void AMasonryMapHasNoFrame()
        {
            var rows = Rows();
            rows[0] = "#F####";
            rows[1] = "######";
            AssertError(Map(Document(rows, Frame(toward: "north"))), "the opening 'F' names the piece 'Frame', which the kit Masonry does not allow");
        }

        [Test]
        public void ACaveMapHasNoPartition()
        {
            var document = CaveRoom();
            document.partitions = new[] { "..........", "..........", "...|......", "..........", "..........", "..........", "..........", "..........", ".........." };
            AssertError(Map(document), "partitions has the character '|' at column 3, row 2, which the kit Cave does not allow");
        }

        [Test]
        public void LevelsRunFromZeroToZ()
        {
            Assert.That(UndergroundRoomMap.ParseLevel('9'), Is.EqualTo(9));
            Assert.That(UndergroundRoomMap.ParseLevel('a'), Is.EqualTo(10));
            Assert.That(UndergroundRoomMap.ParseLevel('z'), Is.EqualTo(35));
            Assert.That(UndergroundRoomMap.ParseLevel('A'), Is.EqualTo(-1));

            // The cave room 5 m higher, levels 0 and 1 as a and b.
            var document = CaveRoom();
            for (var row = 0; row < document.levels.Length; row++)
            {
                document.levels[row] = document.levels[row].Replace('1', 'b').Replace('0', 'a');
            }

            AssertValid(Map(document));
            var layout = UndergroundRoomLayout.Create(Map(document));
            Assert.That(layout.Floor.Single(cell => cell.Cell == new UnityEngine.Vector2Int(1, 2)).Level, Is.EqualTo(11));
        }

        [Test]
        public void AFrameOrAShaftStandsInOneCell()
        {
            var document = CaveRoom();
            SetCell(document.rows, 0, 3, 'F');
            AssertError(Map(document), "the opening 'F' at column 0, row 2 must stand in exactly one cell");
        }

        [Test]
        public void TheOuterRingOfACaveMapIsRockOrAFrameOrAShaft()
        {
            var document = CaveRoom();
            SetCell(document.rows, 9, 3, '.');
            AssertError(Map(document), "column 9, row 3 lies on the map's outer ring and must be rock (#) or a cell of a Frame or a Shaft");
        }

        [Test]
        public void StairCellsMayFollowEachOther()
        {
            var document = StairRoom("000120");
            document.rows[3] = "#.ee.#";
            AssertValid(Map(document));
        }

        [Test]
        public void AStairCellStartsOnAStairCellOfItsDirection()
        {
            // The stair cell at column 2 rises north, so the one at column 3, which rises east,
            // has no low end.
            var document = StairRoom("000010");
            document.rows[3] = "#.ne.#";
            document.levels[2] = "001000";
            AssertError(
                Map(document),
                "the stair cell at column 3, row 3 needs a flat cell at its own level behind its low end, at column 2, row 3, or there a stair cell of the same direction 0.5 m or 1 m lower");
        }

        [Test]
        public void AStairCellEndsOnAStairCellOfItsDirection()
        {
            // The stair cell at column 3 rises north, so the one at column 2, which rises east,
            // has no high end.
            var document = StairRoom("000000");
            document.rows[3] = "#.en.#";
            document.levels[2] = "000100";
            AssertError(
                Map(document),
                "the stair cell at column 2, row 3 needs a flat cell at its high end, at column 3, row 3, or there a stair cell of the same direction");
        }

        [Test]
        public void NoFloorCrossesARampsSide()
        {
            AssertValid(Map(RampRoom('0')));
            AssertValid(Map(RampRoom('2')));
            AssertError(
                Map(RampRoom('1')),
                "column 3, row 2 beside the ramp cell at column 2, row 2 must be rock, a ramp cell of its direction, level, and rise, or a flat cell no higher than its low end or no lower than its high end");

            // Ramp cells side by side of one direction, level, and rise.
            var document = RampRoom('2');
            SetCell(document.rows, 3, 2, 'n');
            SetCell(document.levels, 3, 2, '0');
            AssertValid(Map(document));
        }

        [Test]
        public void TheSidesOfAStairCellAreNotChecked()
        {
            // The stair cell rises 1 m, and the floor beside it lies 0.5 m up; the rest of the floor
            // lies at the stair's top or drops off to it.
            var document = StairRoom("000220");
            document.levels[2] = "001220";
            document.levels[4] = "001220";
            AssertValid(Map(document));
        }

        [Test]
        public void AHalfCellHasOneOpenHalfAndOneOfRock()
        {
            // Neither half is open.
            var document = CaveRoom();
            SetCell(document.levels, 2, 1, '0');
            AssertError(Map(document), "the half cell at column 1, row 1 needs flat cells at its level across both edges of one half and solid cells across both edges of the other");

            // The half of rock borders an open cell.
            document = CaveRoom();
            SetCell(document.rows, 7, 1, '.');
            SetCell(document.levels, 7, 1, '1');
            AssertError(Map(document), "the half cell at column 6, row 1 needs flat cells");
        }

        [Test]
        public void AChasmBordersCellsOfItsLevel()
        {
            var document = CaveRoom();
            SetCell(document.levels, 3, 3, '2');
            AssertError(Map(document), "column 3, row 3 beside the chasm cell at column 3, row 4 must have the chasm cell's level");
        }

        [Test]
        public void AChasmBordersNoBridgesEnd()
        {
            var document = CaveRoom();
            SetCell(document.rows, 4, 3, '~');
            AssertHasError(Map(document), "column 4, row 4 beside the chasm cell at column 4, row 3 must be rock, a chasm cell, a bridge cell across the chasm, or a flat cell");
        }

        [Test]
        public void ABridgeLeadsAcrossAChasmAtItsLevel()
        {
            var document = CaveRoom();
            SetCell(document.levels, 4, 3, '2');
            // The raised cell also cuts the path to the Shaft.
            AssertHasError(Map(document), "the bridge cell at column 4, row 4 needs a flat cell or a bridge cell of its direction at its level at its north end, at column 4, row 3");

            document = CaveRoom();
            SetCell(document.rows, 5, 4, '#');
            AssertError(Map(document), "column 5, row 4 beside the bridge cell at column 4, row 4 must be a chasm cell (~)");
        }

        [Test]
        public void AFrameOpensToAFlatCell()
        {
            var document = CaveDocument(new[] { "#####", "F/..#", "#...#", "#####" }, null, Frame());
            AssertError(Map(document), "the entry cell of the Frame 'F' at column 1, row 1 must be a flat cell");
        }

        [Test]
        public void AFrameHasRockAroundIt()
        {
            var rows = new[] { "######", "##F###", "#....#", "#....#", "######" };
            AssertValid(Map(CaveDocument(rows, null, Frame(toward: "north"))));
            rows[1] = "##F.##";
            AssertError(Map(CaveDocument(rows, null, Frame(toward: "north"))), "column 3, row 1 beside the Frame 'F' must be rock (#)");
        }

        [Test]
        public void ACaveRoomNeedsAFrameOrAShaft()
        {
            AssertError(
                Map(CaveDocument(new[] { "######", "#....#", "######" }, null)),
                "the room needs at least one opening, a Frame or a Shaft");
        }

        [Test]
        public void ThePathCrossesABridgeAndNeverAChasm()
        {
            var document = CaveRoom();
            SetCell(document.rows, 4, 4, '~');
            AssertError(
                Map(document),
                "the entry cell of the opening 'L' at column 4, row 7 cannot be reached from the entry cell of the opening 'F' at column 1, row 2");
        }

        [Test]
        public void ThePathTurnsThroughAHalfCell()
        {
            var rows = new[] { "######", "F...\\#", "####.#", "####L#", "######" };
            AssertValid(Map(CaveDocument(rows, null, Frame(), Shaft())));
        }

        // A Cave room of six by six cells with a Frame 'F' that opens west at column 1, row 1, all
        // at level 2 in row 1 and 0 from row 3 on, and a ramp at column 2, row 2 that rises 1 m
        // north. Beside it, column 1 is at level 2 and column 3 at the given level.
        private static UndergroundRoomDocument RampRoom(char sideLevel)
        {
            return CaveDocument(
                new[] { "######", "F....#", "#.n..#", "#....#", "#....#", "######" },
                new[] { "000000", "022220", "020" + sideLevel + "00", "000000", "000000", "000000" },
                Frame());
        }

        // The base room with a stair cell at column 2, row 3 that rises east, and the given levels
        // in row 3.
        private static UndergroundRoomDocument StairRoom(string row3Levels)
        {
            var rows = Rows();
            rows[3] = "#.e..#";
            var document = WithStairUp(rows);
            document.levels = new[] { "000000", "000000", "000000", row3Levels, "000000", "000000" };
            return document;
        }

        // The base room with a StairDown 'D' at column 3, rows 3 and 4, that leads south.
        private static UndergroundRoomDocument StairDownRoom()
        {
            var rows = Rows();
            rows[3] = "#..D.#";
            rows[4] = "#..D.#";
            return Document(rows, StairUp(), StairDown());
        }

        // The base room with the piece 'b' at column 2, row 3.
        private static UndergroundRoomDocument PieceRoom(UndergroundRoomPieceDocument piece)
        {
            var rows = Rows();
            rows[3] = "#.b..#";
            var document = WithStairUp(rows);
            document.pieces = new[] { piece };
            return document;
        }

        // Seven by six cells: a StairUp 'A' that opens at column 1, row 2, a StairDown 'D' at
        // column 5 whose entry is column 5, row 2, and the given partitions in rows 2 to 4.
        private static UndergroundRoomDocument TwoEntryRoom(string partitions)
        {
            var document = Document(
                new[] { "#A#####", "#A#####", "#.....#", "#....D#", "#....D#", "#######" },
                StairUp(),
                StairDown());
            document.partitions = new[] { ".......", ".......", partitions, partitions, partitions, "......." };
            return document;
        }

        // A World whose place 'test-room' is 12 m by 12 m, with both transitions of the test maps.
        private static WorldManifestDocument Manifest()
        {
            return new WorldManifestDocument
            {
                worldId = "test-world",
                places = new[]
                {
                    new WorldPlaceDocument { id = "surface", kind = WorldPlaceKinds.Surface, bounds = Bounds(-50f, 50f, -50f, 50f) },
                    new WorldPlaceDocument { id = PlaceId, kind = WorldPlaceKinds.Underground, bounds = Bounds(0f, 12f, 1000f, 1012f) },
                    new WorldPlaceDocument { id = "below", kind = WorldPlaceKinds.Underground, bounds = Bounds(0f, 12f, 1300f, 1312f) }
                },
                transitions = new[]
                {
                    TransitionBetween(UndergroundRoomTestMaps.Transition, "surface", PlaceId),
                    TransitionBetween(DownTransition, PlaceId, "below")
                }
            };
        }

        private static WorldTransitionDocument TransitionBetween(string id, string firstPlace, string secondPlace)
        {
            return new WorldTransitionDocument
            {
                id = id,
                ends = new[]
                {
                    new WorldTransitionEndDocument { placeId = firstPlace },
                    new WorldTransitionEndDocument { placeId = secondPlace }
                }
            };
        }

        private static WorldBoundsDocument Bounds(float minimumX, float maximumX, float minimumZ, float maximumZ)
        {
            return new WorldBoundsDocument { minimumX = minimumX, maximumX = maximumX, minimumZ = minimumZ, maximumZ = maximumZ };
        }
    }
}
