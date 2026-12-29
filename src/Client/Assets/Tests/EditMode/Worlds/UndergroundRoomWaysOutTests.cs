using System;
using Mmorpg.Client.Editor;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // Rule 14 of a room's map on dry floor: from every floor a walk that keeps level, follows a
    // slope, or goes down reaches an opening. UndergroundRoomWaterTests holds it in the water.
    public sealed class UndergroundRoomWaysOutTests
    {
        private const string Trapped = " traps a walker: no walk from there that keeps level, follows a slope, or goes down reaches an opening.";

        [Test]
        public void ASunkFloorNeedsARamp()
        {
            Assert.That(CharacterCollisionSettings.Default.StepHeight, Is.LessThan(UndergroundRoomMap.LevelHeight));
            var document = Cavern();
            Sink(document, '1', (3, 2), (4, 2), (3, 3), (4, 3));
            AssertError(Map(document), "the floor at column 3, row 2 (level 1 at 0.5 m) with 3 more trapped beside it" + Trapped,
                "such as a ramp.");

            SetCell(document.rows, 4, 3, 'e');
            AssertValid(Map(document));
        }

        // A drop is a way out as good as a slope, so a plateau that nothing leads up to is fine.
        [Test]
        public void ARaisedFloorIsLeftOverItsEdge()
        {
            var document = Cavern();
            Sink(document, '7', (3, 2), (4, 2));
            AssertValid(Map(document));
        }

        // The deepest floor is where every fall in the trap ends, so the error names that one.
        [Test]
        public void ATrapIsOneErrorAtItsLowestFloor()
        {
            var document = Cavern();
            Sink(document, '2', (3, 2), (4, 2));
            Sink(document, 'A', (4, 3));
            Sink(document, '2', (6, 5));
            var errors = Map(document).Validate();
            Assert.That(errors, Has.Count.EqualTo(2), string.Join(Environment.NewLine, errors));
            Assert.That(errors[0], Does.Contain("the floor at column 4, row 3 (level A at -0.5 m) with 2 more trapped beside it" + Trapped));
            Assert.That(errors[1], Does.Contain("the floor at column 6, row 5 (level 2 at 1 m)" + Trapped));
        }

        // The place of the two traps that shipped: level with floor that it touches at a corner
        // only, past which no walker fits.
        [Test]
        public void ACornerIsNoWayOut()
        {
            var document = Cavern();
            Sink(document, '6', (1, 4), (2, 5));
            AssertError(Map(document), "the floor at column 1, row 5 (level 3 at 1.5 m)" + Trapped);
        }

        [Test]
        public void FloorBehindRockHasNoWayOut()
        {
            var document = Cavern();
            for (var row = 1; row <= 5; row++)
            {
                SetCell(document.rows, 5, row, '#');
                SetCell(document.levels, 5, row, '0');
            }

            AssertError(Map(document), "the floor at column 6, row 1 (level 3 at 1.5 m) with 4 more trapped beside it" + Trapped);
        }

        // An alcove at the height of a ramp's top beside it: a walker drops onto the ramp's side.
        [Test]
        public void TheSideOfARampIsAWayOut()
        {
            var document = CaveDocument(
                new[] { "######", "##.###", "F.e..#", "######" },
                new[] { "000000", "005000", "033550", "000000" },
                Frame());
            AssertValid(Map(document));
        }

        // A piece blocks a walk both ways, so floor behind one is no trap, but it saves nobody
        // from a sunk floor either.
        [Test]
        public void APieceNeitherTrapsNorFrees()
        {
            var document = CaveDocument(
                new[] { "#######", "F..T..#", "#######" },
                new[] { "0000000", "0000000", "0000000" },
                Frame());
            document.pieces = new[] { Piece("T", "Torch") };
            AssertValid(Map(document));

            document.levels[1] = "0222111";
            document.rows[1] = "F...TT#";
            AssertError(Map(document), "the floor at column 4, row 1 (level 1 at 0.5 m) with 1 more trapped beside it" + Trapped);
        }

        [Test]
        public void APartitionClosesAWayAndAGatewayOpensIt()
        {
            var document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "...|..", "...|..", "...|..", "......" };
            AssertError(Map(document), "the floor at column 3, row 2 (level 0 at 0 m) with 5 more trapped beside it" + Trapped);

            document.partitions[3] = "...G..";
            AssertValid(Map(document));
        }

        // Eight by seven cells of the Cave kit, all of its floor at level 3, with a Frame 'F' that
        // opens west at column 0, row 1.
        private static UndergroundRoomDocument Cavern()
        {
            return CaveDocument(
                new[] { "########", "F......#", "#......#", "#......#", "#......#", "#......#", "########" },
                new[] { "00000000", "03333330", "03333330", "03333330", "03333330", "03333330", "00000000" },
                Frame());
        }

        // Sets the level of the cells, given by column and row.
        private static void Sink(UndergroundRoomDocument document, char level, params (int Column, int Row)[] cells)
        {
            foreach (var (column, row) in cells)
            {
                SetCell(document.levels, column, row, level);
            }
        }
    }
}
