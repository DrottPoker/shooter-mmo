using System;
using System.Linq;
using Mmorpg.Client.Editor;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The water walls of a room map: a Spout that pours water into a body from high in a rock
    // wall and an Outlet that lets it out at the wall's foot, each drawn as a mark of the water
    // layer on a rock cell. Their rules, each with its error, the pieces the layout sets on their
    // edges, a Spout's fall, and the flow toward an Outlet, checked by hand.
    public sealed partial class UndergroundRoomWaterTests
    {
        // The kit's measures of its water walls mirror cave_kit.py; the masonry kit has none. An
        // Outlet's mouth reaches into the water for every surface, since the wall's foot stands at
        // the bank level, less than 0.3 m and a level above the surface.
        [Test]
        public void TheCaveKitHasASpoutAndAnOutletAndTheMasonryKitNeither()
        {
            var cave = UndergroundRoomKit.Cave;
            Assert.That(cave.Has(UndergroundRoomWaterWallKind.Spout), Is.True);
            Assert.That(cave.Has(UndergroundRoomWaterWallKind.Outlet), Is.True);
            Assert.That(cave.Spout.Width, Is.EqualTo(0.6f));
            Assert.That(cave.Spout.Sill, Is.EqualTo(1.9f));
            Assert.That(cave.Spout.Reach, Is.EqualTo(0.25f));
            Assert.That(cave.Outlet.Width, Is.EqualTo(1.4f));
            Assert.That(cave.Outlet.Below, Is.EqualTo(0.9f));
            Assert.That(cave.Outlet.Above, Is.EqualTo(0.85f));
            Assert.That(cave.Outlet.Below, Is.GreaterThan(UndergroundRoomWater.BankHeightAboveSurface + UndergroundRoomMap.LevelHeight));

            var masonry = UndergroundRoomKit.Masonry;
            Assert.That(masonry.Has(UndergroundRoomWaterWallKind.Spout), Is.False);
            Assert.That(masonry.Has(UndergroundRoomWaterWallKind.Outlet), Is.False);
            Assert.That(masonry.Spout, Is.Null);
            Assert.That(masonry.Outlet, Is.Null);
        }

        // Water rule 1 for water walls: each is declared once with a mark of one ASCII letter that
        // no body and no other water wall has, a piece of the kit, and a declared body, and its
        // mark stands in exactly one cell of the water layer. A mark that nothing declares stays
        // the error it is without water walls.
        [Test]
        public void EveryWaterWallIsDeclaredOnceWithAPieceOfTheKitAndABody()
        {
            var map = Map(WallRoom());
            AssertValid(map);
            var grid = map.CreateGrid();
            Assert.That(grid.WaterWalls.Select(wall => wall.Mark), Is.EqualTo(new[] { 'o', 'u' }));
            Assert.That(grid.WaterWalls.Select(wall => wall.Kind), Is.EqualTo(new[] { UndergroundRoomWaterWallKind.Spout, UndergroundRoomWaterWallKind.Outlet }));
            Assert.That(grid.WaterWalls.Select(wall => wall.Body), Is.EqualTo(new[] { 0, 0 }));
            Assert.That(grid.WaterWalls.Select(wall => wall.Cell), Is.EqualTo(new[] { new Vector2Int(1, 0), new Vector2Int(0, 1) }));
            Assert.That(grid.WaterWalls.Select(wall => wall.Toward), Is.EqualTo(new[] { UndergroundRoomDirection.South, UndergroundRoomDirection.East }));
            Assert.That(grid.WaterWalls.Select(wall => wall.Water), Is.EqualTo(new[] { new Vector2Int(1, 1), new Vector2Int(1, 1) }));
            Assert.That(grid.WaterBody(new Vector2Int(1, 0)), Is.EqualTo(-1), "a water wall's cell holds no water");
            Assert.That(grid.WaterBodies[0].Outlet, Is.EqualTo(-1), "only a river ends in its Outlet");

            var document = WallRoom();
            document.waterWalls[0].mark = "oo";
            AssertHasError(Map(document), "the mark 'oo' of waterWalls[0] must be one ASCII letter.");

            document = WallRoom();
            document.waterWalls[0].mark = "l";
            SetCell(document.water, 1, 0, '.');
            AssertError(Map(document), "the water mark 'l' is declared more than once.");

            document = WallRoom();
            document.waterWalls[1].mark = "o";
            AssertHasError(Map(document), "the water mark 'o' is declared more than once.");

            document = WallRoom();
            document.waterWalls[1] = null;
            AssertHasError(Map(document), "waterWalls[1] is empty.");

            document = WallRoom();
            document.waterWalls[0].piece = "Pipe";
            AssertError(Map(document), "the water wall 'o' has the piece 'Pipe'; the piece of a water wall is Spout or Outlet.");

            document = WallRoom();
            document.kit = UndergroundRoomKit.Masonry.Name;
            AssertHasError(Map(document), "the Spout 'o' needs the kit's Spout, which the kit Masonry does not have.");
            AssertHasError(Map(document), "the Outlet 'u' needs the kit's Outlet, which the kit Masonry does not have.");

            document = WallRoom();
            document.waterWalls[0].body = "x";
            AssertError(Map(document), "the Spout 'o' names the body 'x', which is the mark of no water body; body is the mark of the body whose water comes through it.");

            document = WallRoom();
            SetCell(document.water, 1, 0, '.');
            AssertError(Map(document), "the Spout 'o' is declared but stands in no cell of water; a water wall's mark stands in water on one rock cell.");

            document = WallRoom();
            SetCell(document.water, 2, 0, 'o');
            AssertError(Map(document), "the Spout 'o' at column 1, row 0 stands in 2 cells, also at column 2, row 0; a water wall's mark stands in exactly one cell.");

            document = WallRoom();
            SetCell(document.water, 2, 0, 'x');
            AssertError(Map(document), "the water mark 'x' at column 2, row 0 is declared in none of waterBodies and waterWalls.");
        }

        // Water rule 9: a water wall's mark stands on a rock cell, no opening's, that shares an
        // edge with exactly one cell of its body, a flat cell; no piece stands on that cell, as
        // water rule 2 already says; and no partition or opening can share the edge, since a
        // partition lies between two open cells and an opening's cells are no rock.
        [Test]
        public void AWaterWallStandsOnRockBesideOneFlatCellOfItsBody()
        {
            AssertError(Map(WithWall(BankRoom(), "o", "Spout", "l", 4, 1)),
                "the Spout 'o' at column 4, row 1 stands on an open cell; a water wall's mark stands in the water layer on a rock cell beside its body.");
            AssertError(Map(WithWall(BankRoom(), "o", "Spout", "l", 0, 2)),
                "the Spout 'o' at column 0, row 2 stands on a cell of the opening 'F';");
            AssertError(Map(WithWall(BankRoom(), "o", "Spout", "l", 5, 0)),
                "the Spout 'o' at column 5, row 0 shares an edge with no cell of the water 'l'; a water wall shares an edge with exactly one cell of its body, "
                + "the edge it stands on.");
            AssertError(Map(WithWall(BankRoom(), "o", "Outlet", "l", 2, 0)),
                "the Outlet 'o' at column 2, row 0 stands beside the water 'l' at column 2, row 1, which is a ramp cell; a water wall stands beside a flat "
                + "cell of its body.");

            // A rock cell in the lake's north-east corner, with the lake west and south of it.
            var document = WaterRoom();
            SetCell(document.rows, 9, 3, '#');
            SetCell(document.levels, 9, 3, '0');
            AssertHasError(Map(WithWall(document, "o", "Spout", "l", 9, 3)), "the Spout 'o' at column 9, row 3 shares an edge with 2 cells of the water 'l';");

            document = WallRoom();
            SetCell(document.rows, 1, 1, 'P');
            document.pieces = new[] { Piece("P", "Pillar") };
            AssertError(Map(document), "the water 'l' at column 1, row 1 lies on the cell of the piece 'P'; water lies on a flat cell without a piece or on a ramp cell, "
                + "or below a bridge.");
        }

        // Water rule 9: a body has at most one Outlet, and a River that flows into a body has none;
        // a River ends in an Outlet when its to names it instead, and then only in an Outlet of its
        // own, never in a Spout.
        [Test]
        public void ABodyHasOneOutletAtMostAndARiverEndsOnlyInItsOwn()
        {
            AssertError(Map(WithWall(WallRoom(), "w", "Outlet", "l", 1, 0, replace: 'o')),
                "the water 'l' has two Outlets, 'u' at column 0, row 1 and 'w' at column 1, row 0; a body has at most one Outlet.");

            AssertError(Map(WithWall(WaterRoom(), "u", "Outlet", "v", 10, 1)),
                "the River 'v' flows into 'l' and has the Outlet 'u' at column 10, row 1 too; a River that flows into a body has no Outlet. "
                + "End it in the Outlet instead, with to 'u'.");

            var document = WithWall(WaterRoom(), "u", "Outlet", "l", 10, 3);
            document.waterBodies[1].to = "u";
            AssertError(Map(document), "the River 'r' ends in the Outlet 'u', whose body is 'l'; a River ends only in an Outlet whose body is the River itself.");

            document = SpillRoom();
            document.waterWalls[0].piece = "Spout";
            AssertError(Map(document), "the River 'r' flows into 'u', which is the Spout 'u'; a River flows into a body or ends in an Outlet of its own.");

            document = SpillRoom();
            document.waterBodies[0].to = "x";
            AssertError(Map(document), "the River 'r' flows into 'x', which is the mark of no water body. to is the mark of the body it flows into "
                + "or of the Outlet it ends in.");

            var map = Map(SpillRoom());
            AssertValid(map);
            var river = map.CreateGrid().WaterBodies[0];
            Assert.That(river.To, Is.EqualTo(-1));
            Assert.That(river.Outlet, Is.EqualTo(0));
        }

        // The layout sets the kit's Spout and Outlet on their edges in place of a wall variant, at
        // the lake's bank level, level 4, 2 m, facing the lake, each lined down to the bed by the
        // variant that would stand there, and closed above by a barrier up to the containment
        // height of 5 m, the top of a wall on the room's highest floor at level 5.
        [Test]
        public void TheLayoutSetsTheSpoutAndTheOutletOnTheirEdgesAtTheBankLevel()
        {
            var plain = Layout(BankRoom());
            var layout = Layout(WallRoom());
            Assert.That(layout.ContainmentHeight, Is.EqualTo(5f).Within(Tolerance));
            foreach (var (name, position, toward) in new[]
            {
                ("Spout", new Vector3(3f, 2f, 8f), UndergroundRoomDirection.South),
                ("Outlet", new Vector3(2f, 2f, 7f), UndergroundRoomDirection.East)
            })
            {
                var index = PieceAt(layout, UndergroundRoomPieceKind.Wall, position);
                var piece = layout.Pieces[index];
                Assert.That(piece.YawDegrees, Is.EqualTo(UndergroundRoomDirections.Yaw(toward)), name);
                Assert.That(piece.Slope, Is.Zero, name);

                // The piece of the wall variant that stands there without the water wall, so the
                // rock runs on through it: SpoutB in WallB's place.
                var variant = plain.Pieces[PieceAt(plain, UndergroundRoomPieceKind.Wall, position)].Name;
                Assert.That(variant, Does.StartWith("Wall"), name);
                Assert.That(piece.Name, Is.EqualTo(name + variant.Substring("Wall".Length)));
                // A post's linings name the first lined wall at their corner too.
                var linings = layout.Pieces
                    .Where(candidate => candidate.Kind == UndergroundRoomPieceKind.Lining && candidate.LinedPiece == index && candidate.Name != "Post")
                    .ToArray();
                Assert.That(linings, Has.Length.EqualTo(1), name);
                Assert.That(linings[0].Name, Is.EqualTo(variant), name);
                Assert.That(Vector3.Distance(linings[0].Position, position + (Vector3.down * UndergroundRoomLayout.ChasmLiningDrop)), Is.LessThan(Tolerance), name);
                Assert.That(linings[0].YawDegrees, Is.EqualTo(piece.YawDegrees), name);

                var barrier = layout.Barriers.Single(candidate => candidate.Piece == index);
                Assert.That(barrier.Size.y, Is.EqualTo(0.5f).Within(Tolerance), name);
                Assert.That(barrier.Center.y, Is.EqualTo(4.75f).Within(Tolerance), name);
            }

            // Everything else is the room without its water walls.
            Assert.That(layout.Pieces.Select(piece => piece.Kind), Is.EqualTo(plain.Pieces.Select(piece => piece.Kind)));
            Assert.That(layout.Pieces.Count(piece => piece.Name.StartsWith("Spout", StringComparison.Ordinal) || piece.Name.StartsWith("Outlet", StringComparison.Ordinal)), Is.EqualTo(2));
        }

        // A Spout's water leaves the end of its lip, 0.25 m out from the wall's line and 1.9 m
        // above its foot at 2 m, 0.06 m deep and 0.5 m wide, at 1 m/s, and falls 2.31 m to the
        // lake's surface, 0.686 m further out. Its lake churns and spreads around the landing as
        // around a waterfall's.
        [Test]
        public void ASpoutPoursFromTheEndOfItsLipOntoItsBody()
        {
            var layout = Layout(WallRoom());
            var water = layout.Water;
            Assert.That(water.Waterfalls, Is.Empty);
            Assert.That(water.Spouts, Has.Count.EqualTo(1));
            var spout = water.Spouts[0];
            Assert.That(spout.Wall, Is.EqualTo(0));
            Assert.That(spout.Landing, Is.EqualTo(0));
            var fall = spout.Fall;
            AssertNear(fall.Lip, new Vector2(3f, 7.75f));
            AssertNear(fall.Downstream, Vector2.down);
            Assert.That(fall.HalfWidth, Is.EqualTo(0.25f).Within(Tolerance));
            Assert.That(fall.Surface, Is.EqualTo(3.96f).Within(Tolerance));
            Assert.That(fall.Depth, Is.EqualTo(0.06f).Within(Tolerance));
            Assert.That(fall.LandingLevel, Is.EqualTo(LowSurface).Within(Tolerance));
            Assert.That(fall.Speed, Is.EqualTo(1f));
            AssertNear(fall.Landing, new Vector2(3f, 7.75f - 0.686257f));

            var origin = new Vector3(10f, 0.5f, 1000f);
            var world = spout.FallFrom(origin);
            AssertNear(world.Lip, fall.Lip + new Vector2(10f, 1000f));
            Assert.That(world.Surface, Is.EqualTo(4.46f).Within(Tolerance));
            Assert.That(world.LandingLevel, Is.EqualTo(LowSurface + 0.5f).Within(Tolerance));

            var lake = Surface(Layout(SpoutRoom()), 'l');
            var churn = Churn(new Vector2(3f, 7f), fall.Landing, out var spread);
            Assert.That(churn, Is.GreaterThan(0f));
            AssertFlow(lake, 3f, 7f, spread);
            Assert.That(Turbulence(lake, 3f, 7f), Is.EqualTo(churn).Within(Tolerance));
        }

        // The landing lies in the cell in front of the Spout whatever the surface: the wall's foot
        // stands 0.3 m to just under 0.8 m above it, so the water falls 2.26 m to 2.76 m and lands
        // 0.93 m to 1 m out from the wall's line, inside that cell's 2 m. Water rule 9 still holds
        // a Spout to landing on its body, as water rule 6 holds a waterfall.
        [Test]
        public void ASpoutLandsInTheCellInFrontOfItForEverySurface()
        {
            foreach (var (surface, height) in new[] { (1.7f, 2.26f), (1.21f, 2.75f) })
            {
                var document = WallRoom();
                document.waterBodies[0].surface = surface;
                var map = Map(document);
                AssertValid(map);
                var fall = UndergroundRoomLayout.Create(map).Water.Spouts[0].Fall;
                Assert.That(fall.Surface - fall.LandingLevel, Is.EqualTo(height).Within(Tolerance), "surface " + surface);
                Assert.That(8f - fall.Landing.y, Is.InRange(0.92f, 1f), "surface " + surface);
                Assert.That(UndergroundRoomWater.CellAt(map.CreateGrid(), fall.Landing), Is.EqualTo(new Vector2Int(1, 1)), "surface " + surface);
            }
        }

        // A lake flows toward the mouth of its Outlet, 1.4 m of the wall's line at x 2 around z 7:
        // into the wall at 0.6 m/s on the mouth, where it foams, slower further out, and not at all
        // from 3 m on.
        [Test]
        public void ALakeFlowsIntoTheMouthOfItsOutlet()
        {
            var lake = Surface(Layout(WithWall(BankRoom(), "u", "Outlet", "l", 0, 1)), 'l');
            AssertFlow(lake, 2f, 7f, new Vector2(-0.6f, 0f));
            Assert.That(Turbulence(lake, 2f, 7f), Is.EqualTo(UndergroundRoomWater.OutletFoam).Within(Tolerance));

            // 1 m out the speed has eased by the smooth step of a third, 7/27.
            AssertFlow(lake, 3f, 7f, new Vector2(-0.6f * 20f / 27f, 0f));
            Assert.That(Turbulence(lake, 3f, 7f), Is.Zero);

            // On the wall's line 0.3 m past the mouth's south end the water flows along the wall
            // to it, eased by the smooth step of a tenth, 0.028, and foams by the smooth step of
            // 0.3, 0.216.
            AssertFlow(lake, 2f, 6f, new Vector2(0f, 0.6f * 0.972f));
            Assert.That(Turbulence(lake, 2f, 6f), Is.EqualTo(0.6f * 0.784f).Within(Tolerance));

            foreach (var x in new[] { 5f, 6f, 8f })
            {
                AssertFlow(lake, x, 7f, Vector2.zero);
            }
        }

        // Water on the rock's side of the Outlet's wall line at x 2, as a lake that wraps around
        // the end of a thin wall has, lies around the wall from the mouth: 0.5 m behind the
        // mouth's middle, and 2.4 m from the mouth's south end diagonally behind the wall, it
        // neither flows nor foams, though both lie within 3 m of the mouth.
        [Test]
        public void WaterBehindTheWallOfAnOutletDoesNotFlowToItsMouth()
        {
            var grid = Map(WithWall(BankRoom(), "u", "Outlet", "l", 0, 1)).CreateGrid();
            var outlet = grid.WaterWalls.Single();
            foreach (var point in new[] { new Vector2(1.5f, 7f), new Vector2(0f, 5f) })
            {
                UndergroundRoomWater.OutletPull(grid, outlet, point, out var flow, out var foam);
                AssertNear(flow, Vector2.zero);
                Assert.That(foam, Is.Zero, point.ToString());
            }

            // On the wall's line the water still flows along the wall to the mouth.
            UndergroundRoomWater.OutletPull(grid, outlet, new Vector2(2f, 6f), out var along, out _);
            Assert.That(along.y, Is.GreaterThan(0.5f));
        }

        // A River that ends in its Outlet flows toward it as toward a body it flows into: its
        // last cell at column 7, row 3 flows east across the Outlet's edge at x 16 at the river's
        // speed, half of it on that edge, the cells above it toward it, and its ramp north.
        [Test]
        public void ARiverFlowsIntoItsOutlet()
        {
            var layout = Layout(SpillRoom());
            Assert.That(layout.Water.Spouts, Is.Empty);
            Assert.That(layout.Water.Waterfalls, Is.Empty);
            var river = Surface(layout, 'r');
            AssertFlow(river, 15f, 7f, new Vector2(0.8f, 0f));
            AssertFlow(river, 16f, 7f, new Vector2(0.4f, 0f));
            AssertFlow(river, 9f, 7f, new Vector2(0.8f, 0f));
            AssertFlow(river, 11f, 5f, new Vector2(0f, 0.8f));

            var pieces = layout.Pieces.Where(piece => piece.Name.StartsWith("Outlet", StringComparison.Ordinal)).ToArray();
            Assert.That(pieces, Has.Length.EqualTo(1));
            Assert.That(Vector3.Distance(pieces[0].Position, new Vector3(16f, 2f, 7f)), Is.LessThan(Tolerance));
            Assert.That(pieces[0].YawDegrees, Is.EqualTo(UndergroundRoomDirections.Yaw(UndergroundRoomDirection.West)));
        }

        // The same map gives the same water, to the bit.
        [Test]
        public void TheWaterOfWaterWallsIsTheSameEveryTime()
        {
            foreach (var document in new[] { WallRoom(), SpillRoom() })
            {
                var first = Layout(document).Water;
                var second = Layout(document).Water;
                Assert.That(second.Surfaces, Has.Count.EqualTo(first.Surfaces.Count));
                for (var index = 0; index < first.Surfaces.Count; index++)
                {
                    Assert.That(second.Surfaces[index].Mesh.Vertices, Is.EqualTo(first.Surfaces[index].Mesh.Vertices));
                    Assert.That(second.Surfaces[index].Mesh.Flows, Is.EqualTo(first.Surfaces[index].Mesh.Flows));
                    Assert.That(second.Surfaces[index].Mesh.Colors, Is.EqualTo(first.Surfaces[index].Mesh.Colors));
                    Assert.That(second.Surfaces[index].Mesh.Triangles, Is.EqualTo(first.Surfaces[index].Mesh.Triangles));
                }

                Assert.That(second.Spouts.Select(spout => spout.Fall.Landing), Is.EqualTo(first.Spouts.Select(spout => spout.Fall.Landing)));
            }
        }

        // The loader reads a water wall's keys and only those.
        [Test]
        public void TheLoaderChecksTheKeysOfAWaterWall()
        {
            const string valid = "{ \"formatVersion\": 2, \"kit\": \"Cave\", \"origin\": { \"x\": 0, \"z\": 1000 },"
                + " \"rows\": [ \"#####\", \"#.#.#\", \"F...#\", \"#.s.#\", \"#...#\", \"#####\" ],"
                + " \"levels\": [ \"00000\", \"04040\", \"04240\", \"04240\", \"04440\", \"00000\" ],"
                + " \"water\": [ \".....\", \"..o..\", \"..l..\", \"..r..\", \".....\", \".....\" ],"
                + " \"waterBodies\": [ { \"mark\": \"l\", \"id\": \"pool\", \"kind\": \"Lake\", \"surface\": 1.65 },"
                + " { \"mark\": \"r\", \"id\": \"runnel\", \"kind\": \"River\", \"surface\": 1.65, \"to\": \"l\" } ],"
                + " \"waterWalls\": [ { \"mark\": \"o\", \"piece\": \"Spout\", \"body\": \"l\" } ],"
                + " \"openings\": [ { \"mark\": \"F\", \"piece\": \"Frame\", \"toward\": \"west\", \"transition\": \"test-entry\" } ] }";
            var map = LoadText(valid);
            AssertValid(map);
            var wall = map.CreateGrid().WaterWalls.Single();
            Assert.That(wall.Mark, Is.EqualTo('o'));
            Assert.That(wall.Kind, Is.EqualTo(UndergroundRoomWaterWallKind.Spout));
            Assert.That(wall.Cell, Is.EqualTo(new Vector2Int(2, 1)));
            Assert.That(wall.Toward, Is.EqualTo(UndergroundRoomDirection.South));

            var errors = LoadText(valid.Replace("\"body\": \"l\"", "\"body\": \"l\", \"side\": \"south\"")).Validate();
            Assert.That(errors, Has.Some.Contains("the key 'waterWalls[0].side' is no part of the format; the keys of a water wall are"));
        }

        // The bank room with the Spout 'o' in the rock north of the lake at column 1, row 0, on
        // the edge at z 8 from x 2 to 4, and the Outlet 'u' in the rock west of it at column 0,
        // row 1, on the edge at x 2 from z 6 to 8, both on the lake's one flat cell at column 1,
        // row 1.
        private static UndergroundRoomDocument WallRoom()
        {
            return WithWall(WithWall(BankRoom(), "o", "Spout", "l", 1, 0), "u", "Outlet", "l", 0, 1);
        }

        // The bank room with only its Spout 'o'.
        private static UndergroundRoomDocument SpoutRoom()
        {
            return WithWall(BankRoom(), "o", "Spout", "l", 1, 0);
        }

        // Nine by seven cells of the Cave kit, the dry floor at level 4, 2 m: a Frame 'F' that
        // opens west at column 0, row 2, and the river 'r' at level 2, 0.65 m deep, in columns 4
        // to 7 of row 3, x 8 to 16 and z 6 to 8, with its way out, a ramp cell at column 5, row 4
        // that rises south to the floor. It ends in the Outlet 'u' in the rock east of it at
        // column 8, row 3.
        private static UndergroundRoomDocument SpillRoom()
        {
            var document = CaveDocument(
                new[]
                {
                    "#########",
                    "#.......#",
                    "F.......#",
                    "#.......#",
                    "#....s..#",
                    "#.......#",
                    "#########"
                },
                new[]
                {
                    "000000000",
                    "044444440",
                    "044444440",
                    "044422220",
                    "044442440",
                    "044444440",
                    "000000000"
                },
                Frame());
            document.water = new[] { ".........", ".........", ".........", "....rrrr.", ".....r...", ".........", "........." };
            document.waterBodies = new[] { Body("r", "river", "River", LowSurface, "u") };
            return WithWall(document, "u", "Outlet", "r", 8, 3);
        }

        // The document with a water wall of the piece on the body, its mark in the water layer at
        // the cell; with replace, in place of the water wall of that mark, whose cell turns dry.
        private static UndergroundRoomDocument WithWall(
            UndergroundRoomDocument document,
            string mark,
            string piece,
            string body,
            int column,
            int row,
            char replace = '\0')
        {
            var walls = (document.waterWalls ?? Array.Empty<UndergroundRoomWaterWallDocument>()).ToList();
            if (replace != '\0')
            {
                walls.RemoveAll(wall => wall.mark == replace.ToString());
                for (var line = 0; line < document.water.Length; line++)
                {
                    document.water[line] = document.water[line].Replace(replace, '.');
                }
            }

            SetCell(document.water, column, row, mark[0]);
            walls.Add(new UndergroundRoomWaterWallDocument { mark = mark, piece = piece, body = body });
            document.waterWalls = walls.ToArray();
            return document;
        }
    }
}
