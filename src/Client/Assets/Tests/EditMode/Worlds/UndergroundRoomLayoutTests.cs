using System;
using System.Collections.Generic;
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
            document.formatVersion = 2;
            var exception = Assert.Throws<InvalidOperationException>(() => Layout(document));
            Assert.That(exception.Message, Does.Contain("formatVersion is 2"));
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
            var layout = UndergroundRoomLayout.Create(UndergroundRoomMap.Load(CellarPath("keep-cellar-upper")));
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
            var layout = UndergroundRoomLayout.Create(UndergroundRoomMap.Load(CellarPath("keep-cellar-lower")));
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
            Assert.That(layout.Foundations.All(face => face.Bottom == 0f && face.Top == 1f));
        }

        private static string CellarPath(string placeId)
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
            Assert.That(Vector2.Distance(face.Start, start), Is.LessThan(Tolerance), "start " + face.Start);
            Assert.That(Vector2.Distance(face.End, end), Is.LessThan(Tolerance), "end " + face.End);
            Assert.That(face.Normal, Is.EqualTo(normal));
            Assert.That(face.Bottom, Is.EqualTo(bottom).Within(Tolerance));
            Assert.That(face.Top, Is.EqualTo(top).Within(Tolerance));
        }

        private static bool Near(Vector3 first, Vector3 second)
        {
            return Vector3.Distance(first, second) < Tolerance;
        }
    }
}
