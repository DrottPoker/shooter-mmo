using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The pieces, floor, faces, and footprint that a room map builds, on small maps checked by
    // hand, and on every room map of the content.
    public sealed class UndergroundRoomLayoutTests
    {
        private const float Tolerance = 0.0001f;

        [Test]
        public void AnInvalidMapHasNoLayout()
        {
            var document = WithStairUp(Rows());
            document.formatVersion = 1;
            var exception = Assert.Throws<InvalidOperationException>(() => Layout(document));
            Assert.That(exception.Message, Does.Contain("formatVersion is 1; the format is 2"));
        }

        [Test]
        public void ARoomOfOneCellHasWallsAndAPostAtEveryCorner()
        {
            // One cell at column 1, row 2, x 2 to 4 and z 2 to 4, with the StairUp in its north edge.
            var layout = Layout(WithStairUp("#A#", "#A#", "#.#", "###"));
            var pieces = layout.Pieces;
            Assert.That(pieces, Has.Count.EqualTo(8));
            AssertPiece(pieces[0], "Wall", UndergroundRoomPieceKind.Wall, new Vector3(2f, 0f, 3f), 90);
            AssertPiece(pieces[1], "WallB", UndergroundRoomPieceKind.Wall, new Vector3(4f, 0f, 3f), 270);
            AssertPiece(pieces[2], "StairUp", UndergroundRoomPieceKind.StairUp, new Vector3(3f, 0f, 4f), 180);
            Assert.That(pieces[2].TransitionId, Is.EqualTo(Transition));
            Assert.That(pieces[2].Cell, Is.EqualTo(new Vector2Int(1, 1)));
            AssertPiece(pieces[3], "WallB", UndergroundRoomPieceKind.Wall, new Vector3(3f, 0f, 2f), 0);

            // Each post sits on the middle of the walls that meet at it, 0.2 m out of the room.
            AssertPiece(pieces[4], "Post", UndergroundRoomPieceKind.Post, new Vector3(1.8f, 0f, 4.2f), 0);
            Assert.That(pieces[4].Joins, Is.EqualTo(new[] { 2, 0 }));
            AssertPiece(pieces[5], "Post", UndergroundRoomPieceKind.Post, new Vector3(4.2f, 0f, 4.2f), 0);
            Assert.That(pieces[5].Joins, Is.EqualTo(new[] { 1, 2 }));
            AssertPiece(pieces[6], "Post", UndergroundRoomPieceKind.Post, new Vector3(1.8f, 0f, 1.8f), 0);
            Assert.That(pieces[6].Joins, Is.EqualTo(new[] { 0, 3 }));
            AssertPiece(pieces[7], "Post", UndergroundRoomPieceKind.Post, new Vector3(4.2f, 0f, 1.8f), 0);
            Assert.That(pieces[7].Joins, Is.EqualTo(new[] { 1, 3 }));

            foreach (var piece in pieces.Take(4))
            {
                Assert.That(piece.Joins, Is.Empty);
            }

            Assert.That(layout.Floor, Has.Count.EqualTo(1));
            Assert.That(layout.Floor[0].Cell, Is.EqualTo(new Vector2Int(1, 2)));
            Assert.That(layout.Ledges, Is.Empty);
            Assert.That(layout.Foundations, Is.Empty);
        }

        [Test]
        public void AStraightRunOfWallsHasNoPost()
        {
            // Three cells in a row, x 2 to 8 and z 2 to 4: posts only at the four corners and at
            // the east end of the StairUp.
            var layout = Layout(WithStairUp("#A###", "#A###", "#...#", "#####"));
            var posts = Positions(layout, UndergroundRoomPieceKind.Post);
            Assert.That(posts, Has.Count.EqualTo(5));
            AssertHolds(posts, new Vector3(1.8f, 0f, 4.2f));
            AssertHolds(posts, new Vector3(4f, 0f, 4.2f));
            AssertHolds(posts, new Vector3(8.2f, 0f, 4.2f));
            AssertHolds(posts, new Vector3(1.8f, 0f, 1.8f));
            AssertHolds(posts, new Vector3(8.2f, 0f, 1.8f));
            Assert.That(Count(layout, UndergroundRoomPieceKind.Wall), Is.EqualTo(7));
        }

        [Test]
        public void WallVariantsAlternateAlongARun()
        {
            var layout = Layout(WithStairUp("#A###", "#A###", "#...#", "#####"));
            var south = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.YawDegrees == 0)
                .OrderBy(piece => piece.Position.x).Select(piece => piece.Name);
            Assert.That(south, Is.EqualTo(new[] { "WallB", "Wall", "WallB" }));
            var north = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.YawDegrees == 180)
                .OrderBy(piece => piece.Position.x).Select(piece => piece.Name);
            Assert.That(north, Is.EqualTo(new[] { "WallB", "Wall" }));

            // The same map always gives the same pieces.
            var again = Layout(WithStairUp("#A###", "#A###", "#...#", "#####"));
            Assert.That(again.Pieces.Select(piece => piece.Name), Is.EqualTo(layout.Pieces.Select(piece => piece.Name)));
        }

        [Test]
        public void ALevelChangeAlongAWallGivesAPost()
        {
            // Column 1 at level 0 and column 2 at level 1, both in row 2, z 2 to 4.
            var document = WithStairUp("#A##", "#A##", "#..#", "####");
            document.levels = new[] { "0000", "0000", "0010", "0000" };
            var layout = Layout(document);
            var post = layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.Post && Near(piece.Position, new Vector3(4f, 0f, 1.8f)));
            Assert.That(post.Joins, Has.Count.EqualTo(2));
            var joined = post.Joins.Select(index => layout.Pieces[index]).ToArray();
            Assert.That(joined.All(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.YawDegrees == 0));
            Assert.That(joined.Select(piece => piece.Position.y), Is.EquivalentTo(new[] { 0f, 0.5f }));

            // The ledge between the two cells faces the lower cell, west.
            Assert.That(layout.Ledges, Has.Count.EqualTo(1));
            AssertFace(layout.Ledges[0], new Vector2(4f, 2f), new Vector2(4f, 4f), Vector2.left, 0f, 0.5f);

            // The three walls of the raised cell stand on foundations down to the lowest floor.
            Assert.That(layout.Foundations, Has.Count.EqualTo(3));
            var southFoundation = layout.Foundations.Single(face => face.Normal == Vector2.down);
            AssertFace(southFoundation, new Vector2(4f, 2f), new Vector2(6f, 2f), Vector2.down, 0f, 0.5f);
            Assert.That(layout.Foundations.Select(face => face.Normal), Is.EquivalentTo(new[] { Vector2.up, Vector2.right, Vector2.down }));
        }

        [Test]
        public void AConcaveCornerHasAPostInTheRock()
        {
            // The rock at column 3, row 2 makes a concave corner at x 6, z 4.
            var layout = Layout(WithStairUp("#A####", "#A####", "#..###", "#...##", "######"));
            var post = layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.Post && Near(piece.Position, new Vector3(6.2f, 0f, 4.2f)));
            var joined = post.Joins.Select(index => layout.Pieces[index]).ToArray();
            Assert.That(joined, Has.Length.EqualTo(2));
            AssertPiece(joined[0], joined[0].Name, UndergroundRoomPieceKind.Wall, new Vector3(6f, 0f, 5f), 270);
            AssertPiece(joined[1], joined[1].Name, UndergroundRoomPieceKind.Wall, new Vector3(7f, 0f, 4f), 180);
        }

        [Test]
        public void AGatewayHasAnArchTwoLeavesAndPostsAtItsJambs()
        {
            // The partition on the west edge of column 3, x 6, with the gateway in row 3, z 4 to 6.
            var document = WithStairUp(Rows());
            document.partitions = new[] { "......", "......", "...|..", "...G..", "...|..", "......" };
            var layout = Layout(document);
            var pieces = layout.Pieces;
            var arch = Index(layout, UndergroundRoomPieceKind.Arch);
            AssertPiece(pieces[arch], "Arch", UndergroundRoomPieceKind.Arch, new Vector3(6f, 0f, 5f), 90);
            Assert.That(pieces[arch].Cell, Is.EqualTo(new Vector2Int(3, 3)));

            var leaves = Positions(layout, UndergroundRoomPieceKind.GateLeaf);
            Assert.That(leaves, Has.Count.EqualTo(2));
            AssertHolds(leaves, new Vector3(6.23f, 0f, 5.77f));
            AssertHolds(leaves, new Vector3(6.23f, 0f, 4.28f));
            Assert.That(pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.GateLeaf).All(piece => piece.YawDegrees == 90));

            var north = IndexAt(layout, UndergroundRoomPieceKind.Partition, new Vector3(6f, 0f, 7f));
            var south = IndexAt(layout, UndergroundRoomPieceKind.Partition, new Vector3(6f, 0f, 3f));
            Assert.That(pieces[north].YawDegrees, Is.EqualTo(90));
            Assert.That(pieces[arch].Joins, Is.EqualTo(new[] { north, south }));
            Assert.That(pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(6f, 0f, 6f))].Joins, Is.EqualTo(new[] { north, arch }));
            Assert.That(pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(6f, 0f, 4f))].Joins, Is.EqualTo(new[] { arch, south }));

            // Where the partition meets the outer wall, a post on the wall's middle.
            Assert.That(pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(6f, 0f, 8.2f))].Joins, Has.Count.EqualTo(3));
            Assert.That(pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(6f, 0f, 1.8f))].Joins, Has.Count.EqualTo(3));
            // Four on the partition's line and five at the room's corners and the StairUp.
            Assert.That(Count(layout, UndergroundRoomPieceKind.Post), Is.EqualTo(9));
        }

        [Test]
        public void StairCellsRiseHalfAMeterOrOneMeter()
        {
            // Two stair cells at column 2 that rise east, to level 1 in row 2 and to level 2 in row 3.
            var document = WithStairUp("#A###", "#A###", "#.e.#", "#.e.#", "#####");
            document.levels = new[] { "00000", "00000", "00010", "00020", "00000" };
            var layout = Layout(document);
            var stairs = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Stair).ToArray();
            Assert.That(stairs, Has.Length.EqualTo(2));
            AssertPiece(stairs[0], "Stair05", UndergroundRoomPieceKind.Stair, new Vector3(5f, 0f, 5f), 90);
            AssertPiece(stairs[1], "Stair10", UndergroundRoomPieceKind.Stair, new Vector3(5f, 0f, 3f), 90);

            // The only ledge is between the two high cells; none at a stair's high end.
            Assert.That(layout.Ledges, Has.Count.EqualTo(1));
            AssertFace(layout.Ledges[0], new Vector2(6f, 4f), new Vector2(8f, 4f), Vector2.up, 0.5f, 1f);
            Assert.That(layout.Floor.Select(cell => cell.Cell), Has.None.EqualTo(new Vector2Int(2, 2)));
        }

        [Test]
        public void AStairDownStandsAtItsEntryEdge()
        {
            var rows = Rows();
            rows[3] = "#..D.#";
            rows[4] = "#..D.#";
            var layout = Layout(Document(rows, StairUp(), StairDown()));
            var stair = layout.Pieces[Index(layout, UndergroundRoomPieceKind.StairDown)];
            AssertPiece(stair, "StairDown", UndergroundRoomPieceKind.StairDown, new Vector3(7f, 0f, 6f), 0);
            Assert.That(stair.TransitionId, Is.EqualTo(DownTransition));
            Assert.That(stair.Cell, Is.EqualTo(new Vector2Int(3, 3)));
            Assert.That(layout.Floor, Has.Count.EqualTo(10));
            Assert.That(Count(layout, UndergroundRoomPieceKind.Wall), Is.EqualTo(13));
        }

        [Test]
        public void APieceStandsAtItsCellsCenterWithItsOffsetAndTurn()
        {
            var rows = Rows();
            rows[3] = "#.b..#";
            var document = WithStairUp(rows);
            document.levels = new[] { "000000", "000000", "000000", "001000", "000000", "000000" };
            document.pieces = new[] { Piece("b", "Barrel", 90, 0.3f, -0.2f) };
            var layout = Layout(document);
            var prop = layout.Pieces[Index(layout, UndergroundRoomPieceKind.Prop)];
            AssertPiece(prop, "Barrel", UndergroundRoomPieceKind.Prop, new Vector3(5.3f, 0.5f, 4.8f), 90);
            Assert.That(layout.Floor.Single(cell => cell.Cell == new Vector2Int(2, 3)).Level, Is.EqualTo(1));
        }

        [Test]
        public void TheFootprintCoversTheRoomAndTheStairUp()
        {
            // The cell x 2 to 4, z 2 to 4, and the StairUp x 2 to 4, z 4 to 8.
            var footprint = Layout(WithStairUp("#A#", "#A#", "#.#", "###")).Footprint;
            Assert.That(footprint.Length % 3, Is.EqualTo(0));
            Assert.That(Covers(footprint, new Vector2(3f, 3f)));
            Assert.That(Covers(footprint, new Vector2(1.7f, 1.7f)), "the wall's thickness around the cell");
            Assert.That(Covers(footprint, new Vector2(4.3f, 3f)));
            Assert.That(Covers(footprint, new Vector2(1.5f, 3f)), Is.False);
            Assert.That(Covers(footprint, new Vector2(3f, 1.5f)), Is.False);
            Assert.That(Covers(footprint, new Vector2(3f, 7.9f)), "the StairUp's flight");
            Assert.That(Covers(footprint, new Vector2(1.7f, 7f)), "the StairUp's west wall");
            Assert.That(Covers(footprint, new Vector2(4.3f, 7f)), "the StairUp's east wall");
            Assert.That(Covers(footprint, new Vector2(1.5f, 7f)), Is.False);
            Assert.That(Covers(footprint, new Vector2(3f, 8.1f)), Is.False);
        }

        [Test]
        public void EveryRoomMapOfTheContentIsValidAndHasALayout()
        {
            var worlds = ContentLayout.WorldsDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()));
            var files = new List<(string World, string File)>();
            foreach (var world in ContentLayout.ListWorldIds(worlds))
            {
                var rooms = UndergroundRoomMap.Directory(Path.Combine(worlds, world));
                if (Directory.Exists(rooms))
                {
                    files.AddRange(Directory.GetFiles(rooms, "*.json").Select(file => (world, file)));
                }
            }

            Assert.That(files.Select(entry => Path.GetFileName(entry.File)), Does.Contain("keep-cellar-upper.json").And.Contain("keep-cellar-lower.json"));
            foreach (var (world, file) in files)
            {
                var map = UndergroundRoomMap.Load(file);
                var errors = map.Validate(DevelopmentWorldBuilder.LoadManifest(world));
                Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
                Assert.That(UndergroundRoomLayout.Create(map).Pieces, Is.Not.Empty, file);
            }
        }

        [Test]
        public void TheUpperKeepCellarHasItsPieces()
        {
            // 11 by 9 cells, the room columns 1 to 9 and rows 2 to 7, all at level 0.
            // Walls: 9 north less the StairUp's edge, 9 south, 6 west, 6 east = 29.
            // Partitions: the west edge of column 7 in rows 2, 3, 5, 6, 7 = 5; the gateway in row 4
            // gives 1 arch and 2 leaves.
            // Posts: the four corners, the StairUp's east end, the partition's two ends on the walls,
            // and the two jambs of the arch = 9.
            // Props: b B B, T T, T, c, C H, c C S b = 13.
            // Floor: 54 open cells less the 2 of the StairDown = 52.
            var layout = UndergroundRoomLayout.Create(UndergroundRoomMap.Load(MapPath("keep-cellar-upper")));
            AssertCounts(layout, new Dictionary<UndergroundRoomPieceKind, int>
            {
                { UndergroundRoomPieceKind.Wall, 29 },
                { UndergroundRoomPieceKind.Partition, 5 },
                { UndergroundRoomPieceKind.Post, 9 },
                { UndergroundRoomPieceKind.Arch, 1 },
                { UndergroundRoomPieceKind.GateLeaf, 2 },
                { UndergroundRoomPieceKind.Stair, 0 },
                { UndergroundRoomPieceKind.Prop, 13 },
                { UndergroundRoomPieceKind.StairUp, 1 },
                { UndergroundRoomPieceKind.StairDown, 1 }
            });
            Assert.That(layout.Pieces, Has.Count.EqualTo(61));
            Assert.That(layout.Floor, Has.Count.EqualTo(52));
            Assert.That(layout.Ledges, Is.Empty);
            Assert.That(layout.Foundations, Is.Empty);
            Assert.That(layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.StairUp).TransitionId, Is.EqualTo("keep-cellar-entry"));
            Assert.That(layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.StairDown).TransitionId, Is.EqualTo("keep-cellar-stair"));
        }

        [Test]
        public void TheLowerKeepCellarHasItsPieces()
        {
            // 12 by 8 cells, the room columns 1 to 10 and rows 2 to 6; columns 8 to 10 at level 2.
            // Walls: 10 north less the StairUp's edge, 10 south, 5 west, 5 east = 29.
            // Stairs: the three stair cells of column 7 rise 1 m = 3 Stair10.
            // Posts: the four corners, the StairUp's east end, and where the north and the south
            // walls step up at x 16 = 7.
            // Props: t T t, P, T L, P, u u T = 10.
            // Floor: 50 open cells less the 3 stair cells = 47.
            // Ledges: between columns 7 and 8 in rows 2 and 6, beside the stair = 2.
            // Foundations: the raised walls, 3 north, 3 south, 5 east = 11.
            var layout = UndergroundRoomLayout.Create(UndergroundRoomMap.Load(MapPath("keep-cellar-lower")));
            AssertCounts(layout, new Dictionary<UndergroundRoomPieceKind, int>
            {
                { UndergroundRoomPieceKind.Wall, 29 },
                { UndergroundRoomPieceKind.Partition, 0 },
                { UndergroundRoomPieceKind.Post, 7 },
                { UndergroundRoomPieceKind.Arch, 0 },
                { UndergroundRoomPieceKind.GateLeaf, 0 },
                { UndergroundRoomPieceKind.Stair, 3 },
                { UndergroundRoomPieceKind.Prop, 10 },
                { UndergroundRoomPieceKind.StairUp, 1 },
                { UndergroundRoomPieceKind.StairDown, 0 }
            });
            Assert.That(layout.Pieces, Has.Count.EqualTo(50));
            Assert.That(layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Stair).Select(piece => piece.Name), Is.All.EqualTo("Stair10"));
            Assert.That(layout.Floor, Has.Count.EqualTo(47));
            Assert.That(layout.Ledges, Has.Count.EqualTo(2));
            Assert.That(layout.Foundations, Has.Count.EqualTo(11));
            Assert.That(layout.Foundations.All(face => face.StartBottom == 0f && face.StartTop == 1f && face.EndBottom == 0f && face.EndTop == 1f));
        }

        [Test]
        public void TheKeepCellarsKeepTheirLayouts()
        {
            AssertPinned("keep-cellar-upper", UndergroundRoomPinnedLayouts.UpperCellarPieces,
                UndergroundRoomPinnedLayouts.UpperCellarLedges, UndergroundRoomPinnedLayouts.UpperCellarFoundations);
            AssertPinned("keep-cellar-lower", UndergroundRoomPinnedLayouts.LowerCellarPieces,
                UndergroundRoomPinnedLayouts.LowerCellarLedges, UndergroundRoomPinnedLayouts.LowerCellarFoundations);
        }

        [Test]
        public void TheQuarryMineIsValidAndHasItsPieces()
        {
            var map = UndergroundRoomMap.Load(MapPath("quarry-mine"));
            var errors = map.Validate(DevelopmentWorldBuilder.LoadManifest("development-world-2"));
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
            var layout = UndergroundRoomLayout.Create(map);
            Assert.That(Count(layout, UndergroundRoomPieceKind.Frame) + Count(layout, UndergroundRoomPieceKind.Shaft), Is.EqualTo(2));
            Assert.That(layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.Frame).TransitionId, Is.EqualTo("quarry-mine-mouth"));
            Assert.That(layout.Pieces.Single(piece => piece.Kind == UndergroundRoomPieceKind.Shaft).TransitionId, Is.EqualTo("quarry-mine-shaft"));
            Assert.That(layout.Pieces.Count(piece => piece.Name == "Pillar"), Is.EqualTo(4));
            Assert.That(layout.Pieces.Count(piece => piece.Name == "Torch"), Is.EqualTo(5));
            Assert.That(layout.Pieces.Count(piece => piece.Name == "TimberSet"), Is.EqualTo(15));
            Assert.That(Count(layout, UndergroundRoomPieceKind.Curb), Is.EqualTo(2));
            Assert.That(Count(layout, UndergroundRoomPieceKind.Bridge), Is.EqualTo(3));
            Assert.That(Count(layout, UndergroundRoomPieceKind.Stair), Is.Zero);
            Assert.That(Count(layout, UndergroundRoomPieceKind.Post), Is.EqualTo(92));
            Assert.That(layout.Slopes, Is.Not.Empty);
            Assert.That(layout.HalfFloors, Has.Count.EqualTo(45));
        }

        [Test]
        public void TheRiftKeepsTheRockBetweenTheUpperAndLowerGalleries()
        {
            var map = UndergroundRoomMap.Load(MapPath("meadow-rift"));
            var grid = map.CreateGrid();
            Assert.That(grid.Level(new Vector2Int(9, 8)), Is.EqualTo(8));
            Assert.That(grid.Level(new Vector2Int(9, 12)), Is.EqualTo(4));
            Assert.That(grid.Kind(new Vector2Int(9, 9)), Is.EqualTo(UndergroundRoomCellKind.Rock));
        }

        [Test]
        public void CaveWallsTakeTurnsOfThreeAlongARun()
        {
            // Five cells in a row, x 2 to 12 and z 2 to 4.
            var layout = Layout(CaveDocument(new[] { "#######", "F.....#", "#######" }, null, Frame()));
            var south = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.YawDegrees == 0)
                .OrderBy(piece => piece.Position.x).Select(piece => piece.Name);
            Assert.That(south, Is.EqualTo(new[] { "WallB", "WallC", "Wall", "WallB", "WallC" }));
            var north = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.YawDegrees == 180)
                .OrderBy(piece => piece.Position.x).Select(piece => piece.Name);
            Assert.That(north, Is.EqualTo(new[] { "WallB", "Wall", "WallC", "WallB", "Wall" }));
        }

        [Test]
        public void AFrameStandsOnItsEntryEdgeAndItsNicheIsInTheFootprint()
        {
            // The Frame's niche is the cell x 0 to 2, z 2 to 4; its entry edge lies at x 2.
            var layout = Layout(CaveDocument(new[] { "#######", "F.....#", "#######" }, null, Frame()));
            var frame = layout.Pieces[Index(layout, UndergroundRoomPieceKind.Frame)];
            AssertPiece(frame, "Frame", UndergroundRoomPieceKind.Frame, new Vector3(2f, 0f, 3f), 90);
            Assert.That(frame.TransitionId, Is.EqualTo(Transition));
            Assert.That(frame.Cell, Is.EqualTo(new Vector2Int(0, 1)));

            // The post where the Frame meets the north wall sits on the middle of both, 0.3 m out.
            IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(1.7f, 0f, 4.3f));

            Assert.That(Covers(layout.Footprint, new Vector2(1f, 3f)), "the niche");
            Assert.That(Covers(layout.Footprint, new Vector2(0.1f, 2.1f)), "the niche's corner");
            Assert.That(Covers(layout.Footprint, new Vector2(1.5f, 1.5f)), "the floor's cells grown by 0.6 m");
            Assert.That(Covers(layout.Footprint, new Vector2(1f, 1.9f)), Is.False, "the niche is not grown");
            Assert.That(Covers(layout.Footprint, new Vector2(-0.1f, 3f)), Is.False);
        }

        [Test]
        public void AFrameInAStraightWallHasNoPostAtItsEnds()
        {
            // A room of three by two cells, x 2 to 8 and z 2 to 6, with a Frame in its south wall
            // on the edge x 4 to 6. The Frame ends with a wall's seam, so it joins the walls beside
            // it in line, and posts stand only at the room's four corners.
            var layout = Layout(CaveDocument(new[] { "#####", "#...#", "#...#", "##F##" }, null, Frame(toward: "south")));
            AssertPiece(layout.Pieces[Index(layout, UndergroundRoomPieceKind.Frame)], "Frame", UndergroundRoomPieceKind.Frame, new Vector3(5f, 0f, 2f), 0);
            var posts = Positions(layout, UndergroundRoomPieceKind.Post);
            Assert.That(posts.Where(post => Vector2.Distance(new Vector2(post.x, post.z), new Vector2(4f, 2f)) < 1f), Is.Empty, "a post at the Frame's west end");
            Assert.That(posts.Where(post => Vector2.Distance(new Vector2(post.x, post.z), new Vector2(6f, 2f)) < 1f), Is.Empty, "a post at the Frame's east end");
            Assert.That(posts, Has.Count.EqualTo(4));
            AssertHolds(posts, new Vector3(1.7f, 0f, 1.7f));
            AssertHolds(posts, new Vector3(8.3f, 0f, 1.7f));
            AssertHolds(posts, new Vector3(1.7f, 0f, 6.3f));
            AssertHolds(posts, new Vector3(8.3f, 0f, 6.3f));
        }

        [Test]
        public void TheFloorReachesInUnderEveryWallAndBesideAFramesOpening()
        {
            var layout = Layout(CaveDocument(new[] { "#######", "F.....#", "#######" }, null, Frame()));

            // Eleven walls, and the two ends of the Frame's edge beside its opening of 1.4 m.
            Assert.That(layout.Margins, Has.Count.EqualTo(13));
            AssertFace(Margin(layout, new Vector2(2f, 2f), Vector2.left), new Vector2(2f, 2f), new Vector2(2f, 2.3f), Vector2.left, 0f, 0f);
            AssertFace(Margin(layout, new Vector2(2f, 3.7f)), new Vector2(2f, 3.7f), new Vector2(2f, 4f), Vector2.left, 0f, 0f);
            AssertFace(Margin(layout, new Vector2(2f, 2f), Vector2.down), new Vector2(2f, 2f), new Vector2(4f, 2f), Vector2.down, 0f, 0f);

            // A Masonry room has none.
            Assert.That(Layout(WithStairUp("#A###", "#A###", "#...#", "#####")).Margins, Is.Empty);
        }

        // A corridor one cell wide with a ramp of two cells, rising one level each, between a
        // passage at level 0 and one at level 2, and a Frame at its high end; for a ramp rising
        // north, east, south, and west.
        [TestCase("north", new[] { "#F#", "#.#", "#.#", "#n#", "#n#", "#.#", "#.#", "###" }, new[] { "020", "020", "020", "010", "000", "000", "000", "000" })]
        [TestCase("east", new[] { "########", "#..ee..F", "########" }, new[] { "00000000", "00001222", "00000000" })]
        [TestCase("south", new[] { "###", "#.#", "#.#", "#s#", "#s#", "#.#", "#.#", "#F#" }, new[] { "000", "000", "000", "000", "010", "020", "020", "020" })]
        [TestCase("west", new[] { "########", "F..ww..#", "########" }, new[] { "00000000", "22210000", "00000000" })]
        public void AWallBesideARampFollowsIt(string rises, string[] rows, string[] levels)
        {
            var map = Map(CaveDocument(rows, levels, Frame(toward: rises)));
            AssertValid(map);
            var layout = UndergroundRoomLayout.Create(map);
            var grid = map.CreateGrid();
            var direction = new Dictionary<string, Vector3>
            {
                { "north", Vector3.forward }, { "east", Vector3.right }, { "south", Vector3.back }, { "west", Vector3.left }
            }[rises];

            // Each wall beside a ramp cell stands at the middle of its edge's two heights and
            // leans by the cell's rise of 0.5 m: up toward its local +X where that points up the
            // ramp, down where it points down it, so the two sides lean opposite ways.
            var slopes = new List<float>();
            foreach (var piece in layout.Pieces)
            {
                if (piece.Kind != UndergroundRoomPieceKind.Wall || grid.Kind(piece.Cell) != UndergroundRoomCellKind.Stair)
                {
                    Assert.That(piece.Slope, Is.Zero, piece.Name + " at " + piece.Position);
                    continue;
                }

                var alongX = UndergroundRoomLayout.Turn(Vector3.right, piece.YawDegrees);
                var level = grid.Level(piece.Cell);
                Assert.That(piece.Position.y, Is.EqualTo(UndergroundRoomLayout.Height(level) + 0.25f).Within(Tolerance), piece.Name + " at " + piece.Position);
                Assert.That(piece.Slope, Is.EqualTo(0.5f * Vector3.Dot(alongX, direction)).Within(Tolerance), piece.Name + " at " + piece.Position);
                slopes.Add(piece.Slope);
            }

            Assert.That(slopes, Has.Count.EqualTo(4));
            Assert.That(slopes.Count(slope => slope > 0f), Is.EqualTo(2));

            // The side walls run straight from the low passage over the ramp to the high one, so
            // posts stand only at the corridor's four corners: two at its low end and two where
            // the Frame meets them.
            Assert.That(Count(layout, UndergroundRoomPieceKind.Post), Is.EqualTo(4));

            // The black under each wall beside the ramp follows its foot.
            Assert.That(layout.Foundations.Count(face => Mathf.Abs(face.EndTop - face.StartTop) > Tolerance), Is.EqualTo(4));
        }

        [Test]
        public void AMasonryWallBesideAStairCellStaysLevel()
        {
            var map = Map(MasonryStairCorridor());
            AssertValid(map);
            var layout = UndergroundRoomLayout.Create(map);
            Assert.That(layout.Pieces.Select(piece => piece.Slope), Is.All.EqualTo(0f));
            Assert.That(layout.Foundations.Select(face => face.EndTop - face.StartTop), Is.All.EqualTo(0f));
        }

        // A Masonry corridor with two stair cells rising north and a StairUp at its high end.
        private static UndergroundRoomDocument MasonryStairCorridor()
        {
            var document = WithStairUp("#A#", "#A#", "#.#", "#n#", "#n#", "#.#", "###");
            document.levels = new[] { "000", "000", "020", "010", "000", "000", "000" };
            return document;
        }

        [Test]
        public void AHalfCellHasADiagonalWallTowardItsOpenHalf()
        {
            // A room of five by three cells, x 2 to 12 and z 2 to 8, with a half cell in each corner.
            var layout = Layout(CaveDocument(new[] { "#######", "#/...\\#", "F.....#", "#\\.../#", "#######" }, null, Frame()));
            var diagonals = layout.Pieces.Where(piece => piece.Name == "WallDiagonal").ToArray();
            Assert.That(diagonals, Has.Length.EqualTo(4));
            AssertPiece(diagonals[0], "WallDiagonal", UndergroundRoomPieceKind.Wall, new Vector3(3f, 0f, 7f), 135);
            AssertPiece(diagonals[1], "WallDiagonal", UndergroundRoomPieceKind.Wall, new Vector3(11f, 0f, 7f), 225);
            AssertPiece(diagonals[2], "WallDiagonal", UndergroundRoomPieceKind.Wall, new Vector3(3f, 0f, 3f), 45);
            AssertPiece(diagonals[3], "WallDiagonal", UndergroundRoomPieceKind.Wall, new Vector3(11f, 0f, 3f), 315);
            Assert.That(layout.HalfFloors.Select(cell => cell.OpenHalf), Is.EqualTo(new[]
            {
                UndergroundRoomHalf.SouthEast, UndergroundRoomHalf.SouthWest, UndergroundRoomHalf.NorthEast, UndergroundRoomHalf.NorthWest
            }));

            // The edges of a half cell have no wall: three north, one east, and three south.
            Assert.That(layout.Pieces.Count(piece => piece.Kind == UndergroundRoomPieceKind.Wall && piece.Name != "WallDiagonal"), Is.EqualTo(7));

            // The floor reaches in under the diagonal from its south-west end to its north-east end.
            var diagonal = new Vector2(-1f, 1f).normalized;
            AssertFace(Margin(layout, new Vector2(2f, 6f), diagonal), new Vector2(2f, 6f), new Vector2(4f, 8f), diagonal, 0f, 0f);
        }

        [Test]
        public void APostJoinsADiagonalWallAndAStraightOneOnTheirMiddleLines()
        {
            var layout = Layout(CaveDocument(new[] { "#######", "#/...\\#", "F.....#", "#\\.../#", "#######" }, null, Frame()));

            // The diagonal of column 1, row 1 meets the north wall at x 4, z 8, and the Frame at
            // x 2, z 6: each post stands where the middle lines, 0.3 m behind the faces, cross.
            var offset = 0.3f * Mathf.Sqrt(0.5f) / (1f + Mathf.Sqrt(0.5f));
            var north = layout.Pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(4f - offset, 0f, 8.3f))];
            Assert.That(north.Joins, Has.Count.EqualTo(2));
            Assert.That(north.Joins.Select(index => layout.Pieces[index].Kind), Is.All.EqualTo(UndergroundRoomPieceKind.Wall));
            Assert.That(north.Joins.Select(index => layout.Pieces[index].Name), Has.Exactly(1).EqualTo("WallDiagonal"));
            var west = layout.Pieces[IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(1.7f, 0f, 6f + offset))];
            Assert.That(west.Joins.Select(index => layout.Pieces[index].Name), Is.EquivalentTo(new[] { "Frame", "WallDiagonal" }));
        }

        [Test]
        public void TwoDiagonalWallsInLineHaveNoPost()
        {
            // The diagonals of column 3, row 1 and column 4, row 2 meet at x 8, z 6.
            var layout = Layout(CaveDocument(new[] { "#######", "F..\\###", "#...\\##", "#.....#", "#######" }, null, Frame()));
            Assert.That(Positions(layout, UndergroundRoomPieceKind.Post).Where(post => Vector2.Distance(new Vector2(post.x, post.z), new Vector2(8f, 6f)) < 1f), Is.Empty);

            // Where the first meets the north wall at x 6, z 8, a post.
            var offset = 0.3f * Mathf.Sqrt(0.5f) / (1f + Mathf.Sqrt(0.5f));
            IndexAt(layout, UndergroundRoomPieceKind.Post, new Vector3(6f + offset, 0f, 8.3f));
        }

        [Test]
        public void APostStandsWhereTheMiddleLinesOfItsWallsMeet()
        {
            var corner = new Vector2(4f, 6f);
            var half = Mathf.Sqrt(0.5f);
            AssertNear(UndergroundRoomLayout.PostPlace(corner, Array.Empty<Vector2>(), 0.6f), corner);
            AssertNear(UndergroundRoomLayout.PostPlace(corner, new[] { Vector2.up, Vector2.up }, 0.6f), new Vector2(4f, 6.3f));
            AssertNear(UndergroundRoomLayout.PostPlace(corner, new[] { Vector2.up, Vector2.left }, 0.4f), new Vector2(3.8f, 6.2f));

            // Two diagonal walls at a right angle, their rock toward north-east and north-west.
            AssertNear(UndergroundRoomLayout.PostPlace(corner, new[] { new Vector2(half, half), new Vector2(-half, half) }, 0.6f),
                new Vector2(4f, 6f + (0.6f * half)));

            Assert.Throws<InvalidOperationException>(() => UndergroundRoomLayout.PostPlace(corner, new[] { Vector2.up, Vector2.down }, 0.6f));
            Assert.Throws<InvalidOperationException>(() => UndergroundRoomLayout.PostPlace(corner, new[] { Vector2.up, Vector2.left, Vector2.right }, 0.6f));
        }

        [Test]
        public void AChasmHasCurbsABridgeAndLinings()
        {
            // The chasm in row 4, z 8 to 10, at level 1: chasm cells at x 6 to 8 and 10 to 12, the
            // bridge between them.
            var layout = Layout(CaveRoom());
            var curbs = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Curb).ToArray();
            Assert.That(curbs, Has.Length.EqualTo(4));
            AssertPiece(curbs[0], "Curb", UndergroundRoomPieceKind.Curb, new Vector3(7f, 0.5f, 10f), 0);
            AssertPiece(curbs[1], "Curb", UndergroundRoomPieceKind.Curb, new Vector3(11f, 0.5f, 10f), 0);
            AssertPiece(curbs[2], "Curb", UndergroundRoomPieceKind.Curb, new Vector3(7f, 0.5f, 8f), 180);
            AssertPiece(curbs[3], "Curb", UndergroundRoomPieceKind.Curb, new Vector3(11f, 0.5f, 8f), 180);
            AssertPiece(layout.Pieces[Index(layout, UndergroundRoomPieceKind.Bridge)], "Bridge", UndergroundRoomPieceKind.Bridge, new Vector3(9f, 0.5f, 9f), 0);

            // The walls at the chasm's ends and the posts that join them have linings 2.3 m lower,
            // each linked to its lined wall, whose cut hides it too: a post's lining to the lined
            // wall that the post joins, whose lining it ends.
            var linings = layout.Pieces.Where(piece => piece.Kind == UndergroundRoomPieceKind.Lining).ToArray();
            Assert.That(linings, Has.Length.EqualTo(4));
            foreach (var (position, yaw) in new[] { (new Vector3(6f, 0.5f, 9f), 90), (new Vector3(12f, 0.5f, 9f), 270) })
            {
                var wallIndex = IndexAt(layout, UndergroundRoomPieceKind.Wall, position);
                var wall = layout.Pieces[wallIndex];
                var lining = layout.Pieces[IndexAt(layout, UndergroundRoomPieceKind.Lining, position + (Vector3.down * 2.3f))];
                AssertPiece(lining, wall.Name, UndergroundRoomPieceKind.Lining, position + (Vector3.down * 2.3f), yaw);
                Assert.That(lining.LinedPiece, Is.EqualTo(wallIndex));
                Assert.That(wall.LinedPiece, Is.EqualTo(-1));
            }

            foreach (var position in new[] { new Vector3(5.7f, 0.5f, 9.7f), new Vector3(12.3f, 0.5f, 9.7f) })
            {
                var postIndex = IndexAt(layout, UndergroundRoomPieceKind.Post, position);
                var lining = layout.Pieces[IndexAt(layout, UndergroundRoomPieceKind.Lining, position + (Vector3.down * 2.3f))];
                AssertPiece(lining, "Post", UndergroundRoomPieceKind.Lining, position + (Vector3.down * 2.3f), 0);
                Assert.That(layout.Pieces[postIndex].Joins, Has.Member(lining.LinedPiece));
                Assert.That(layout.Pieces[lining.LinedPiece].Kind, Is.EqualTo(UndergroundRoomPieceKind.Wall));
                Assert.That(layout.Pieces.Any(piece => piece.Kind == UndergroundRoomPieceKind.Lining && piece.Name != "Post"
                    && Vector3.Distance(piece.Position, layout.Pieces[lining.LinedPiece].Position + (Vector3.down * 2.3f)) < Tolerance), Is.True);
            }

            // The chasm's walls stand above the lowest floor, but their linings' feet, 1.8 m
            // below it, do not: they have neither foundation nor margin; the wall south of them
            // has a foundation.
            Assert.That(layout.Foundations.Concat(layout.Margins).Where(face => Near(face, new Vector2(6f, 9f)) || Near(face, new Vector2(12f, 9f))), Is.Empty);
            Assert.That(layout.Foundations.Count(face => Near(face, new Vector2(6f, 7f))), Is.EqualTo(1));
            Assert.That(layout.Chasms.Select(cell => cell.Cell), Is.EqualTo(new[] { new Vector2Int(3, 4), new Vector2Int(4, 4), new Vector2Int(5, 4) }));
            Assert.That(layout.Chasms.All(cell => cell.Level == 1));
            Assert.That(layout.Floor.Select(cell => cell.Cell), Has.None.EqualTo(new Vector2Int(4, 4)));
        }

        [Test]
        public void TheRockAroundABridgesEndsIsClosedByFaces()
        {
            // The bridge at column 4, row 4, x 8 to 10 and z 8 to 10, at level 1: a face under
            // each floor's edge toward it from 0.5 m down to the chasm's bottom 2 m lower, both
            // facing the bridge.
            var bottom = 0.5f - UndergroundRoomBuilder.ChasmDepth;
            var layout = Layout(CaveRoom());
            AssertFace(layout.Ledges.Single(face => Near(face, new Vector2(9f, 10f))),
                new Vector2(8f, 10f), new Vector2(10f, 10f), Vector2.down, bottom, 0.5f);
            AssertFace(layout.Ledges.Single(face => Near(face, new Vector2(9f, 8f))),
                new Vector2(8f, 8f), new Vector2(10f, 8f), Vector2.up, bottom, 0.5f);

            // Each of the four curbs ends at the bridge on one side: a face from the curb's end
            // on the floor's edge out to its rock face, the curb's depth into the chasm, on the
            // line between the chasm and the bridge, facing the bridge. Their other ends meet the
            // walls at x 6 and 12 and get none.
            var depth = UndergroundRoomBuilder.CurbDepth;
            foreach (var (start, outward, normal) in new[]
                     {
                         (new Vector2(8f, 10f), Vector2.down, Vector2.right),
                         (new Vector2(10f, 10f), Vector2.down, Vector2.left),
                         (new Vector2(8f, 8f), Vector2.up, Vector2.right),
                         (new Vector2(10f, 8f), Vector2.up, Vector2.left)
                     })
            {
                var end = start + (outward * depth);
                AssertFace(layout.Ledges.Single(face => Near(face, (start + end) * 0.5f)), start, end, normal, bottom, 0.5f);
            }

            // Nothing else faces the chasm or the bridge: no face between the bridge and a chasm
            // cell, and none at the curbs' ends at the walls.
            Assert.That(layout.Ledges.Count(face => face.StartBottom < 0f), Is.EqualTo(6));
        }

        [Test]
        public void ACurbThatEndsAtAnotherCurbGetsNoBridgeFace()
        {
            // The chasm reaches one cell further west, to column 2, with rock south of it: the
            // curb at column 2 ends at the wall at x 4 and at the curb of column 3, which in turn
            // ends at the bridge.
            var document = CaveRoom();
            document.rows[4] = "##~~|~####";
            document.levels[4] = "0011110000";
            var layout = Layout(document);
            var bridgeFaces = layout.Ledges.Where(face => face.StartBottom < 0f).ToArray();
            Assert.That(bridgeFaces, Has.Length.EqualTo(6));
            Assert.That(bridgeFaces.Where(face => face.Start.x < 7.9f || face.End.x < 7.9f), Is.Empty);
        }

        [Test]
        public void ABridgeOfTwoCellsGetsFacesAtItsEndsOnly()
        {
            // The chasm two rows deep, rows 4 and 5, z 6 to 10, with the bridge across both and
            // the floor of row 6 south of it; the rooms south of that are rock.
            var document = CaveRoom();
            document.rows[5] = "###~|~####";
            document.rows[6] = "###...####";
            document.rows[7] = "##########";
            document.rows[8] = "##########";
            document.levels[6] = "0001110000";
            document.openings = new[] { Frame() };
            var layout = Layout(document);
            var bottom = 0.5f - UndergroundRoomBuilder.ChasmDepth;
            var bridgeFaces = layout.Ledges.Where(face => face.StartBottom < 0f).ToArray();
            Assert.That(bridgeFaces, Has.Length.EqualTo(6));
            AssertFace(bridgeFaces.Single(face => Near(face, new Vector2(9f, 10f))),
                new Vector2(8f, 10f), new Vector2(10f, 10f), Vector2.down, bottom, 0.5f);
            AssertFace(bridgeFaces.Single(face => Near(face, new Vector2(9f, 6f))),
                new Vector2(8f, 6f), new Vector2(10f, 6f), Vector2.up, bottom, 0.5f);

            // The curbs' faces lie at the chasm's two rims; nothing stands between the bridge's
            // two cells or between them and the chasm.
            Assert.That(bridgeFaces.Count(face => Mathf.Abs(face.Start.y - 10f) < Tolerance && Mathf.Abs(face.End.y - 9.6f) < Tolerance), Is.EqualTo(2));
            Assert.That(bridgeFaces.Count(face => Mathf.Abs(face.Start.y - 6f) < Tolerance && Mathf.Abs(face.End.y - 6.4f) < Tolerance), Is.EqualTo(2));
            Assert.That(bridgeFaces.Where(face => face.Start.y > 6.5f && face.Start.y < 9.5f), Is.Empty);
        }

        [Test]
        public void AWallOnAHighChasmsEdgeHasAFoundationUpToItsLiningsFoot()
        {
            // The Cave room with its north part at level 6, 3 m up, a drop down to the south room
            // for the ramp, and rock for the Frame, so the south room at level 0 is the lowest base:
            // the chasm's walls stand at 3 m, their linings' feet at 0.7 m.
            var document = CaveRoom();
            SetCell(document.rows, 4, 6, '.');
            SetCell(document.rows, 0, 2, '#');
            document.openings = new[] { Shaft() };
            for (var row = 1; row <= 5; row++)
            {
                document.levels[row] = document.levels[row].Replace('1', '6');
            }

            var layout = Layout(document);
            foreach (var (middle, normal) in new[] { (new Vector2(6f, 9f), Vector2.left), (new Vector2(12f, 9f), Vector2.right) })
            {
                var foundation = layout.Foundations.Single(face => Near(face, middle));
                AssertFace(foundation, middle + new Vector2(0f, -1f), middle + new Vector2(0f, 1f), normal, 0f, 3f - 2.3f);
            }

            // Their margins stay away, and the walls of the raised floor stand on foundations up
            // to their feet as before.
            Assert.That(layout.Margins.Where(face => Near(face, new Vector2(6f, 9f)) || Near(face, new Vector2(12f, 9f))), Is.Empty);
            AssertFace(layout.Foundations.Single(face => Near(face, new Vector2(6f, 7f))),
                new Vector2(6f, 6f), new Vector2(6f, 8f), Vector2.left, 0f, 3f);
        }

        [Test]
        public void ARampSlopesWithoutAPieceAndItsSidesFollowIt()
        {
            // Two ramp cells at column 2, rows 2 and 3, z 4 to 8, rise from level 0 to level 2
            // north. West of them column 1 is at level 2; east of them lies rock.
            var document = CaveDocument(
                new[] { "#####", "F...#", "#.n##", "#.n##", "#...#", "#####" },
                new[] { "00000", "02220", "02100", "02000", "00000", "00000" },
                Frame());
            var layout = Layout(document);
            Assert.That(Count(layout, UndergroundRoomPieceKind.Stair), Is.Zero);
            Assert.That(layout.Slopes.Select(slope => (slope.Cell, slope.Level, slope.Rise, slope.Direction)), Is.EqualTo(new[]
            {
                (new Vector2Int(2, 2), 1, 1, UndergroundRoomDirection.North),
                (new Vector2Int(2, 3), 0, 1, UndergroundRoomDirection.North)
            }));
            Assert.That(layout.Floor.Select(cell => cell.Cell), Has.None.EqualTo(new Vector2Int(2, 2)));

            // The ledge beside the lower ramp cell, x 4, faces east from the floor at 1 m down to
            // the ramp, which rises from 0 m at its south end to 0.5 m at its north end.
            var ledge = layout.Ledges.Single(face => Near(face, new Vector2(4f, 5f)));
            AssertLine(ledge, new Vector2(4f, 4f), new Vector2(4f, 6f), Vector2.right);
            AssertHeights(ledge, 0f, 1f, 0.5f, 1f);

            // The wall east of the upper ramp cell follows the ramp from 0.5 m to 1 m: it stands at
            // 0.75 m and its local +X, north, ends 0.5 m higher. The floor under it follows too.
            var wall = layout.Pieces[IndexAt(layout, UndergroundRoomPieceKind.Wall, new Vector3(6f, 0.75f, 7f))];
            Assert.That(wall.YawDegrees, Is.EqualTo(270));
            Assert.That(wall.Slope, Is.EqualTo(0.5f).Within(Tolerance));
            var margin = Margin(layout, new Vector2(6f, 6f), Vector2.right);
            Assert.That(margin.End, Is.EqualTo(new Vector2(6f, 8f)));
            AssertHeights(margin, 0.5f, 0.5f, 1f, 1f);
        }

        // A room of four by two cells, x 2 to 10 and z 2 to 6: the west half at level 0 and the
        // east half at level 2, 1 m up, with the Frame on the high floor and a ramp up to it. The
        // rock around the room is closed for walking up to the high floor's walls' top, 3.5 m: a
        // barrier from 2.5 m up to 3.5 m stands above each of the five walls of the low floor, and
        // none above the wall that leans beside the ramp, the high floor's walls, or its Frame.
        [Test]
        public void ABarrierClosesTheRockAboveEveryWallOfALowerFloor()
        {
            var layout = Layout(CaveDocument(TwoFloors("#....#", "#.e..F"), TwoFloorLevels('2'), Frame(toward: "east")));

            Assert.That(layout.ContainmentHeight, Is.EqualTo(3.5f).Within(Tolerance));
            AssertBarriers(
                layout,
                2.5f,
                new Vector3(3f, 0f, 6f),
                new Vector3(5f, 0f, 6f),
                new Vector3(3f, 0f, 2f),
                new Vector3(2f, 0f, 5f),
                new Vector3(2f, 0f, 3f));
        }

        // The same room with a half cell in the low floor's north-west corner: its diagonal wall,
        // which crosses the cell from corner to corner, gets a barrier as long as it is.
        [Test]
        public void ABarrierClosesTheRockAboveADiagonalWallOfALowerFloor()
        {
            var layout = Layout(CaveDocument(TwoFloors("#/...#", "#.e..F"), TwoFloorLevels('2'), Frame(toward: "east")));

            var diagonal = layout.Pieces.Single(piece => piece.Name == "WallDiagonal");
            Assert.That(diagonal.YawDegrees, Is.EqualTo(135));
            AssertBarriers(
                layout,
                2.5f,
                diagonal.Position,
                new Vector3(5f, 0f, 6f),
                new Vector3(3f, 0f, 2f),
                new Vector3(2f, 0f, 3f));
            var barrier = layout.Barriers.Single(candidate => layout.Pieces[candidate.Piece].Name == "WallDiagonal");
            Assert.That(barrier.Size.x, Is.EqualTo(UndergroundRoomMap.CellSize * Mathf.Sqrt(2f)).Within(Tolerance));
        }

        // The same room with the high floor 2 m up, a ledge without a ramp, and the Frame in the
        // low floor's west wall: the rock above its lintel is closed like that above a wall.
        [Test]
        public void ABarrierClosesTheRockAboveAFrameOfALowerFloor()
        {
            var layout = Layout(CaveDocument(TwoFloors("#....#", "F....#"), TwoFloorLevels('4'), Frame()));

            var frame = layout.Pieces[Index(layout, UndergroundRoomPieceKind.Frame)];
            Assert.That(frame.Position, Is.EqualTo(new Vector3(2f, 0f, 3f)));
            AssertBarriers(
                layout,
                2.5f,
                new Vector3(3f, 0f, 6f),
                new Vector3(5f, 0f, 6f),
                new Vector3(3f, 0f, 2f),
                new Vector3(5f, 0f, 2f),
                new Vector3(2f, 0f, 5f),
                frame.Position);
        }

        // A corridor with a ramp from level 0 to level 2: the containment height is the high
        // passage's walls' top, 3.5 m. A wall beside the ramp leans to its high end's top, so the
        // wall beside the upper ramp cell reaches it, and the one beside the lower cell gets a
        // barrier from 3 m up; the low passage's walls get one from 2.5 m up.
        [Test]
        public void ABarrierAboveALeaningWallStandsOnItsHighEndsTop()
        {
            var layout = Layout(CaveDocument(
                new[] { "#F#", "#.#", "#.#", "#n#", "#n#", "#.#", "#.#", "###" },
                new[] { "020", "020", "020", "010", "000", "000", "000", "000" },
                Frame(toward: "north")));

            Assert.That(layout.ContainmentHeight, Is.EqualTo(3.5f).Within(Tolerance));
            var leaning = layout.Barriers.Where(barrier => layout.Pieces[barrier.Piece].Slope != 0f).ToArray();
            Assert.That(leaning, Has.Length.EqualTo(2));
            foreach (var barrier in leaning)
            {
                var piece = layout.Pieces[barrier.Piece];
                Assert.That(piece.Position.y, Is.EqualTo(0.25f).Within(Tolerance), piece.Name);
                AssertBarrier(layout, barrier, 3f);
            }

            var level = layout.Barriers.Where(barrier => layout.Pieces[barrier.Piece].Slope == 0f).ToArray();
            Assert.That(level, Has.Length.EqualTo(5));
            foreach (var barrier in level)
            {
                AssertBarrier(layout, barrier, 2.5f);
            }
        }

        // A room whose floor is all at one level has walls that all reach the containment height,
        // the kit's wall height above that floor, so it has no barrier.
        [Test]
        public void AFlatRoomHasNoBarrier()
        {
            var cave = Layout(CaveDocument(new[] { "#######", "#/...\\#", "F.....#", "#\\.../#", "#######" }, null, Frame()));
            Assert.That(cave.ContainmentHeight, Is.EqualTo(UndergroundRoomKit.Cave.WallHeight).Within(Tolerance));
            Assert.That(cave.Barriers, Is.Empty);

            var masonry = Layout(WithStairUp(Rows()));
            Assert.That(masonry.ContainmentHeight, Is.EqualTo(UndergroundRoomKit.Masonry.WallHeight).Within(Tolerance));
            Assert.That(masonry.Barriers, Is.Empty);
        }

        // Four rows of a room of four by two cells: rock, the two rows given, rock.
        private static string[] TwoFloors(string north, string south)
        {
            return new[] { "######", north, south, "######" };
        }

        // The west half of a two-floor room at level 0 and its east half at the given level.
        private static string[] TwoFloorLevels(char east)
        {
            var row = "000" + east + east + "0";
            return new[] { "000000", row, row, "000000" };
        }

        // The layout's barriers stand exactly above the pieces at the positions, each from the
        // bottom up to the containment height.
        private static void AssertBarriers(UndergroundRoomLayout layout, float bottom, params Vector3[] positions)
        {
            var expected = positions.Select(position => layout.Pieces.Single(piece => Near(piece.Position, position)
                && (piece.Kind == UndergroundRoomPieceKind.Wall || piece.Kind == UndergroundRoomPieceKind.Frame))).ToArray();
            Assert.That(layout.Barriers.Select(barrier => layout.Pieces[barrier.Piece]), Is.EquivalentTo(expected));
            foreach (var barrier in layout.Barriers)
            {
                AssertBarrier(layout, barrier, bottom);
            }
        }

        // A barrier along its piece and as deep as the kit's wall behind the piece's line, from the
        // bottom up to the containment height.
        private static void AssertBarrier(UndergroundRoomLayout layout, UndergroundRoomBarrier barrier, float bottom)
        {
            var piece = layout.Pieces[barrier.Piece];
            var name = piece.Name + " at " + piece.Position;
            var thickness = UndergroundRoomKit.Cave.WallThickness;
            var length = piece.YawDegrees % 90 == 0 ? UndergroundRoomMap.CellSize : UndergroundRoomMap.CellSize * Mathf.Sqrt(2f);
            Assert.That(barrier.YawDegrees, Is.EqualTo(piece.YawDegrees), name);
            Assert.That(barrier.Size.x, Is.EqualTo(length).Within(Tolerance), name);
            Assert.That(barrier.Size.y, Is.EqualTo(layout.ContainmentHeight - bottom).Within(Tolerance), name);
            Assert.That(barrier.Size.z, Is.EqualTo(thickness).Within(Tolerance), name);
            var behind = Quaternion.Euler(0f, piece.YawDegrees, 0f) * Vector3.back * (thickness * 0.5f);
            var center = new Vector3(piece.Position.x + behind.x, (bottom + layout.ContainmentHeight) * 0.5f, piece.Position.z + behind.z);
            Assert.That(Vector3.Distance(barrier.Center, center), Is.LessThan(Tolerance), name + ": " + barrier.Center);
        }

        private static void AssertPinned(string placeId, string[] pieces, string[] ledges, string[] foundations)
        {
            var layout = UndergroundRoomLayout.Create(UndergroundRoomMap.Load(MapPath(placeId)));
            Assert.That(layout.Pieces.Select(piece => Describe(piece)), Is.EqualTo(pieces), placeId);
            Assert.That(layout.Ledges.Select(face => Describe(face)), Is.EqualTo(ledges), placeId);
            Assert.That(layout.Foundations.Select(face => Describe(face)), Is.EqualTo(foundations), placeId);
        }

        private static string Describe(UndergroundRoomPiece piece)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} {1} {2:0.###} {3:0.###} {4:0.###} {5} [{6}] {7}",
                piece.Name, piece.Kind, piece.Position.x, piece.Position.y, piece.Position.z, piece.YawDegrees,
                string.Join(",", piece.Joins), piece.TransitionId).TrimEnd();
        }

        private static string Describe(UndergroundRoomFace face)
        {
            Assert.That(face.EndBottom, Is.EqualTo(face.StartBottom));
            Assert.That(face.EndTop, Is.EqualTo(face.StartTop));
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.###} {1:0.###} {2:0.###} {3:0.###} {4:0.###} {5:0.###} {6:0.###} {7:0.###}",
                face.Start.x, face.Start.y, face.End.x, face.End.y, face.Normal.x, face.Normal.y, face.StartBottom, face.StartTop);
        }

        // The margin that starts at the point, with the normal when given.
        private static UndergroundRoomFace Margin(UndergroundRoomLayout layout, Vector2 start, Vector2? normal = null)
        {
            var found = layout.Margins.Where(face => Vector2.Distance(face.Start, start) < Tolerance
                && (normal == null || Vector2.Distance(face.Normal, normal.Value) < Tolerance)).ToArray();
            Assert.That(found, Has.Length.EqualTo(1), "margins from " + start);
            return found[0];
        }

        // Whether the face's middle lies at the point.
        private static bool Near(UndergroundRoomFace face, Vector2 middle)
        {
            return Vector2.Distance((face.Start + face.End) * 0.5f, middle) < Tolerance;
        }

        private static void AssertNear(Vector2 actual, Vector2 expected)
        {
            Assert.That(Vector2.Distance(actual, expected), Is.LessThan(Tolerance), actual.ToString("F4") + ", not " + expected.ToString("F4"));
        }

        private static string MapPath(string placeId)
        {
            var world = ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), "development-world-2");
            return Path.Combine(UndergroundRoomMap.Directory(world), placeId + ".json");
        }

        private static void AssertCounts(UndergroundRoomLayout layout, Dictionary<UndergroundRoomPieceKind, int> counts)
        {
            foreach (var count in counts)
            {
                Assert.That(Count(layout, count.Key), Is.EqualTo(count.Value), count.Key.ToString());
            }
        }

        private static int Count(UndergroundRoomLayout layout, UndergroundRoomPieceKind kind)
        {
            return layout.Pieces.Count(piece => piece.Kind == kind);
        }

        private static List<Vector3> Positions(UndergroundRoomLayout layout, UndergroundRoomPieceKind kind)
        {
            return layout.Pieces.Where(piece => piece.Kind == kind).Select(piece => piece.Position).ToList();
        }

        private static int Index(UndergroundRoomLayout layout, UndergroundRoomPieceKind kind)
        {
            var indices = Enumerable.Range(0, layout.Pieces.Count).Where(index => layout.Pieces[index].Kind == kind).ToArray();
            Assert.That(indices, Has.Length.EqualTo(1), kind.ToString());
            return indices[0];
        }

        private static int IndexAt(UndergroundRoomLayout layout, UndergroundRoomPieceKind kind, Vector3 position)
        {
            var indices = Enumerable.Range(0, layout.Pieces.Count)
                .Where(index => layout.Pieces[index].Kind == kind && Near(layout.Pieces[index].Position, position))
                .ToArray();
            Assert.That(indices, Has.Length.EqualTo(1), kind + " at " + position);
            return indices[0];
        }

        private static void AssertPiece(UndergroundRoomPiece piece, string name, UndergroundRoomPieceKind kind, Vector3 position, int yawDegrees)
        {
            Assert.That(piece.Name, Is.EqualTo(name));
            Assert.That(piece.Kind, Is.EqualTo(kind));
            Assert.That(Near(piece.Position, position), piece.Name + " at " + piece.Position.ToString("F3") + ", not " + position.ToString("F3"));
            Assert.That(piece.YawDegrees, Is.EqualTo(yawDegrees), piece.Name);
        }

        private static void AssertHolds(List<Vector3> positions, Vector3 position)
        {
            Assert.That(positions.Any(candidate => Near(candidate, position)), "no piece at " + position.ToString("F3"));
        }

        private static void AssertFace(UndergroundRoomFace face, Vector2 start, Vector2 end, Vector2 normal, float bottom, float top)
        {
            AssertLine(face, start, end, normal);
            AssertHeights(face, bottom, top, bottom, top);
        }

        private static void AssertLine(UndergroundRoomFace face, Vector2 start, Vector2 end, Vector2 normal)
        {
            Assert.That(Vector2.Distance(face.Start, start), Is.LessThan(Tolerance), "start " + face.Start);
            Assert.That(Vector2.Distance(face.End, end), Is.LessThan(Tolerance), "end " + face.End);
            Assert.That(Vector2.Distance(face.Normal, normal), Is.LessThan(Tolerance), "normal " + face.Normal);
        }

        private static void AssertHeights(UndergroundRoomFace face, float startBottom, float startTop, float endBottom, float endTop)
        {
            Assert.That(face.StartBottom, Is.EqualTo(startBottom).Within(Tolerance), "start bottom");
            Assert.That(face.StartTop, Is.EqualTo(startTop).Within(Tolerance), "start top");
            Assert.That(face.EndBottom, Is.EqualTo(endBottom).Within(Tolerance), "end bottom");
            Assert.That(face.EndTop, Is.EqualTo(endTop).Within(Tolerance), "end top");
        }

        private static bool Near(Vector3 first, Vector3 second)
        {
            return Vector3.Distance(first, second) < Tolerance;
        }
    }
}
