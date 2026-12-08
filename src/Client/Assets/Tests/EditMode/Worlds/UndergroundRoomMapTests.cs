using System;
using Mmorpg.Client.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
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
        public void ThePlaceIsTheFileName()
        {
            Assert.That(Map(WithStairUp(Rows())).PlaceId, Is.EqualTo(PlaceId));
        }

        [Test]
        public void TheFormatVersionIsOne()
        {
            var document = WithStairUp(Rows());
            document.formatVersion = 2;
            AssertError(Map(document), "formatVersion is 2");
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
            document.levels = new[] { "000000", "000000", "000000", "000x00", "000000", "000000" };
            AssertError(Map(document), "levels has the unknown character 'x' at column 3, row 3");

            document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "......", "......", "..+...", "......" };
            AssertError(Map(document), "partitions has the unknown character '+' at column 2, row 4");
        }

        [Test]
        public void EveryMarkIsDeclared()
        {
            var rows = Rows();
            rows[3] = "#..Q.#";
            AssertError(Map(WithStairUp(rows)), "the mark 'Q' at column 3, row 3 is declared in neither");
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
            AssertError(Map(PieceRoom(Piece("b", "Barrel", east: 0.9f))), "the piece 'b' stands too far from its cell's center");
            AssertError(Map(PieceRoom(Piece("b", "Barrel", north: -0.81f))), "the piece 'b' stands too far from its cell's center");
            AssertValid(Map(PieceRoom(Piece("b", "Barrel", east: 0.8f, north: -0.8f))));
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
        public void ThePlaceIsAsLargeAsTheMap()
        {
            var manifest = Manifest();
            manifest.places[1].bounds.maximumZ -= 2f;
            AssertError(Map(StairDownRoom()).Validate(manifest), "the place 'test-room' is 12 m by 10 m; the map is 12 m by 12 m");
        }

        [Test]
        public void EveryOpeningNamesATransitionOfThePlace()
        {
            var manifest = Manifest();
            manifest.transitions[1].id = "other";
            AssertError(Map(StairDownRoom()).Validate(manifest), "the opening 'D' names the transition 'test-down', which World 'test-world' does not have");

            manifest = Manifest();
            manifest.transitions[0].ends[1].placeId = "surface";
            AssertError(Map(StairDownRoom()).Validate(manifest), "the opening 'A' names the transition 'test-entry', which has no end in the place 'test-room'");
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
