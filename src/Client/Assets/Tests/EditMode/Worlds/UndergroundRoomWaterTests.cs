using System;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The water of a room map: the water rules of the map, each on a small map with the error
    // that names the cell, and the surfaces, flows, foam, waterfalls, and curbs that the layout
    // derives from the cells, checked by hand.
    public sealed class UndergroundRoomWaterTests
    {
        private const float Tolerance = 0.0001f;

        // The surfaces of the test maps: the lake and the rivers that meet it, and the brook
        // above them.
        private const float LowSurface = 1.65f;
        private const float HighSurface = 3.15f;

        [Test]
        public void AMapWithWaterIsValidAndItsLayoutHoldsEveryBodyAndItsWaterfall()
        {
            var map = Map(WaterRoom());
            AssertValid(map);

            var grid = map.CreateGrid();
            Assert.That(grid.WaterBodies.Select(body => body.Mark), Is.EqualTo(new[] { 'l', 'r', 'v' }));
            Assert.That(grid.WaterBodies.Select(body => body.BodyId), Is.EqualTo(new[] { "test-room-lake", "test-room-river", "test-room-brook" }));
            Assert.That(grid.WaterBodies.Select(body => body.Kind), Is.EqualTo(new[] { WaterBodyKind.Lake, WaterBodyKind.River, WaterBodyKind.River }));
            Assert.That(grid.WaterBodies[1].Speed, Is.EqualTo(UndergroundRoomWater.DefaultRiverSpeed));
            Assert.That(grid.WaterBody(new Vector2Int(8, 5)), Is.EqualTo(0), "a ramp cell of the beach");
            Assert.That(grid.WaterBody(new Vector2Int(7, 3)), Is.EqualTo(-1));

            // A surface of 1 m quads over exactly the body's cells, the vertices shared, every
            // triangle facing up: the lake's eight cells span x 16 to 20 and z 4 to 12.
            var water = Layout(WaterRoom()).Water;
            Assert.That(water.Surfaces.Select(surface => surface.Body.Mark), Is.EqualTo(new[] { 'l', 'r', 'v' }));
            var lake = water.Surfaces[0];
            Assert.That(lake.Cells, Has.Count.EqualTo(8));
            Assert.That(lake.Mesh.VertexCount, Is.EqualTo(5 * 9));
            Assert.That(lake.Mesh.Triangles, Has.Count.EqualTo(8 * 4 * 2 * 3));
            Assert.That(water.Surfaces[1].Mesh.VertexCount, Is.EqualTo((7 * 3) + (3 * 2)), "the river's row and its ramp");
            Assert.That(water.Surfaces[2].Mesh.VertexCount, Is.EqualTo(5 * 5));
            foreach (var surface in water.Surfaces)
            {
                var vertices = surface.Mesh.Vertices;
                Assert.That(vertices.All(vertex => vertex.y == 0f), surface.Body.Id);
                var triangles = surface.Mesh.Triangles;
                for (var index = 0; index < triangles.Count; index += 3)
                {
                    var normal = Vector3.Cross(vertices[triangles[index + 1]] - vertices[triangles[index]], vertices[triangles[index + 2]] - vertices[triangles[index]]);
                    Assert.That(normal.y, Is.GreaterThan(0f), surface.Body.Id);
                }
            }

            Assert.That(water.Waterfalls, Has.Count.EqualTo(1));
            Assert.That(water.Waterfalls[0].River, Is.EqualTo(2));
            Assert.That(water.Waterfalls[0].Landing, Is.EqualTo(0));

            // A map without water has none.
            var dry = Layout(CaveRoom()).Water;
            Assert.That(dry.Surfaces, Is.Empty);
            Assert.That(dry.Waterfalls, Is.Empty);
        }

        // Water rule 1: the layer has the shape of the rows, every mark of it is declared once
        // with a valid and unique id and kind, a River flows into another body with a speed above
        // 0, and no rivers flow into each other in a ring.
        [Test]
        public void EveryWaterMarkIsDeclaredOnceWithAValidBody()
        {
            var document = WaterRoom();
            SetCell(document.water, 5, 4, 'x');
            AssertError(Map(document), "the water mark 'x' at column 5, row 4 is declared in none of waterBodies.");

            document = WaterRoom();
            SetCell(document.water, 5, 4, '#');
            AssertError(Map(document), "water has the unknown character '#' at column 5, row 4.");

            document = WaterRoom();
            document.water = document.water.Take(8).ToArray();
            AssertError(Map(document), "water has 8 rows; rows has 9.");

            document = WaterRoom();
            document.waterBodies = document.waterBodies.Append(Body("l", "pool", "Lake", LowSurface)).ToArray();
            AssertError(Map(document), "the water mark 'l' is declared more than once.");

            document = WaterRoom();
            document.waterBodies = document.waterBodies.Append(Body("p", "pool", "Lake", LowSurface)).ToArray();
            AssertError(Map(document), "the water body 'p' is declared but stands in no cell of water.");

            // An id is lowercase letters and digits in parts joined by single dashes, so its name
            // in Pascal case drops no empty part: pond- would give Pond, and pond--a PondA.
            foreach (var id in new[] { "Lake", "pond-", "-pond", "pond--a", "pond_a", "pond.a", "" })
            {
                document = WaterRoom();
                document.waterBodies[0].id = id;
                AssertError(Map(document), "the water body 'l' has the id '" + id + "'; an id is lowercase letters and digits in parts joined by single dashes, "
                    + "and the body's id in the World, test-room-<id>, is at most 64 characters long.");
            }

            document = WaterRoom();
            document.waterBodies[1].id = "lake";
            AssertError(Map(document), "the water body 'r' has the id 'lake', which the water body 'l' has already.");

            // The builder names a body's objects and meshes by its id in Pascal case, and names
            // that differ only in case are one file on Windows.
            foreach (var (first, second, firstName, secondName) in new[] { ("pond-a1", "pond-a-1", "PondA1", "PondA1"), ("pond-a", "pon-da", "PondA", "PonDa") })
            {
                document = WaterRoom();
                document.waterBodies[0].id = first;
                document.waterBodies[1].id = second;
                AssertError(Map(document), "the water body 'r' has the id '" + second + "', whose name for its objects and meshes, " + secondName
                    + ", is the name " + firstName + " of the id '" + first + "' of the water body 'l' when case is ignored; "
                    + "the ids of a room's water give names that differ in more than case.");
            }

            document = WaterRoom();
            document.waterBodies[0].kind = "Pond";
            AssertError(Map(document), "the water body 'l' is of the kind 'Pond'; kind is Lake or River.");

            document = WaterRoom();
            document.waterBodies[0].to = "r";
            AssertError(Map(document), "the Lake 'l' flows into 'r', but only a River flows into another body.");

            document = WaterRoom();
            document.waterBodies[0].speed = 1f;
            AssertError(Map(document), "the Lake 'l' has a speed, which only a River has.");

            document = WaterRoom();
            document.waterBodies[1].to = null;
            AssertError(Map(document), "the River 'r' names no body it flows into; to is the mark of that body.");

            document = WaterRoom();
            document.waterBodies[1].to = "x";
            AssertError(Map(document), "the River 'r' flows into 'x', which is the mark of no water body.");

            document = WaterRoom();
            document.waterBodies[1].to = "r";
            AssertError(Map(document), "the River 'r' flows into itself.");

            document = WaterRoom();
            document.waterBodies[1].speed = -1f;
            AssertError(Map(document), "the River 'r' has the speed -1 m/s; a River's speed is above 0.");

            document = WaterRoom();
            document.waterBodies[1].to = "v";
            document.waterBodies[2].to = "r";
            AssertError(Map(document), "the Rivers 'r' and 'v' flow into each other in a ring; the water of every river ends in a body that flows into none.");
        }

        // The file's own keys: a water body takes only its keys and needs its surface, a speed
        // written as 0 is a speed, and a river without one flows at the default speed.
        [Test]
        public void TheLoaderChecksTheKeysOfTheWater()
        {
            const string valid = "{ \"formatVersion\": 2, \"kit\": \"Cave\", \"origin\": { \"x\": 0, \"z\": 1000 },"
                + " \"rows\": [ \"#####\", \"#...#\", \"F...#\", \"#.s.#\", \"#...#\", \"#####\" ],"
                + " \"levels\": [ \"00000\", \"04440\", \"04240\", \"04240\", \"04440\", \"00000\" ],"
                + " \"water\": [ \".....\", \".....\", \"..l..\", \"..r..\", \".....\", \".....\" ],"
                + " \"waterBodies\": [ { \"mark\": \"l\", \"id\": \"pool\", \"kind\": \"Lake\", \"surface\": 1.65 },"
                + " { \"mark\": \"r\", \"id\": \"runnel\", \"kind\": \"River\", \"surface\": 1.65, \"to\": \"l\" } ],"
                + " \"openings\": [ { \"mark\": \"F\", \"piece\": \"Frame\", \"toward\": \"west\", \"transition\": \"test-entry\" } ] }";
            var map = LoadText(valid);
            AssertValid(map);
            var grid = map.CreateGrid();
            Assert.That(grid.WaterBodies[1].Speed, Is.EqualTo(UndergroundRoomWater.DefaultRiverSpeed));
            Assert.That(grid.WaterBodies[0].Surface, Is.EqualTo(LowSurface));

            var faster = LoadText(valid.Replace("\"to\": \"l\"", "\"to\": \"l\", \"speed\": 1.2"));
            AssertValid(faster);
            Assert.That(faster.CreateGrid().WaterBodies[1].Speed, Is.EqualTo(1.2f));

            var errors = LoadText(valid.Replace("\"id\": \"pool\",", "\"id\": \"pool\", \"depth\": 2,")).Validate();
            Assert.That(errors, Has.Some.Contains("the key 'waterBodies[0].depth' is no part of the format; the keys of a water body are"));
            AssertHasError(LoadText(valid.Replace(", \"surface\": 1.65 },", " },")), "waterBodies[0].surface is missing; it is the height of the water in meters.");
            AssertHasError(LoadText(valid.Replace("\"to\": \"l\"", "\"to\": \"l\", \"speed\": 0")), "the River 'r' has the speed 0 m/s; a River's speed is above 0.");
        }

        // Water rule 2: water lies on a flat cell without a piece or on a ramp cell, and nowhere
        // else; a piece in the water could trap a walker between it and a bank.
        [Test]
        public void WaterLiesOnlyOnAFlatCellOrARampCell()
        {
            var document = WaterRoom();
            SetCell(document.rows, 9, 4, 'P');
            document.pieces = new[] { Piece("P", "Pillar") };
            AssertError(Map(document), "the water 'l' at column 9, row 4 lies on the cell of the piece 'P'; water lies on a flat cell without a piece or on a ramp cell.");

            document = WaterRoom();
            SetCell(document.water, 7, 1, 'v');
            AssertError(Map(document), "the water 'v' at column 7, row 1 lies on rock; water lies on a flat cell without a piece or on a ramp cell.");

            document = WaterRoom();
            SetCell(document.water, 1, 3, 'r');
            AssertError(Map(document), "the water 'r' at column 1, row 3 lies on the entry cell of the opening 'F';");

            document = WaterRoom();
            SetCell(document.water, 0, 3, 'r');
            AssertError(Map(document), "the water 'r' at column 0, row 3 lies on a cell of the opening 'F';");

            // The Cave room of the test maps: half cells in row 1, a chasm across row 4 with a
            // bridge at column 4, a Shaft at column 4, row 8, and a drop at column 4, row 5.
            foreach (var (cell, ground) in new[]
                     {
                         (new Vector2Int(1, 1), "a half cell"),
                         (new Vector2Int(3, 4), "a chasm cell"),
                         (new Vector2Int(4, 4), "a bridge cell"),
                         (new Vector2Int(4, 8), "a cell of the opening 'L'"),
                         (new Vector2Int(4, 5), "the cell of the drop 'P'")
                     })
            {
                var cave = WithPool(CaveRoomWith(drop: Drop()), 1f, cell);
                AssertError(Map(cave), "the water 'p' at " + UndergroundRoomMap.CellName(cell) + " lies on " + ground + ";");
            }
        }

        // Water rule 3: the cells of one body are connected along their edges; a lake cell
        // beyond the river is not.
        [Test]
        public void TheCellsOfABodyAreConnected()
        {
            var document = WaterRoom();
            SetCell(document.water, 5, 4, 'l');
            AssertError(Map(document), "the water body 'l' at column 5, row 4 lies apart from its cell at column 8, row 3; the cells of a body are connected along their edges.");
        }

        // Water rule 4: every flat water cell lies below its body's surface, and every ramp water
        // cell has its low end below it.
        [Test]
        public void EveryWaterCellLiesBelowItsSurface()
        {
            var document = WaterRoom();
            SetCell(document.levels, 5, 4, '4');
            AssertError(Map(document), "the water 'r' at column 5, row 4 has its floor at 2 m, not below the body's surface at 1.65 m; lower the floor or raise the surface.");

            document = WaterRoom();
            document.waterBodies[0].surface = 0.9f;
            document.waterBodies[1].surface = 0.9f;
            AssertHasError(Map(document), "the water 'l' at column 8, row 6 has the low end of its ramp at 1 m, not below the body's surface at 0.9 m;");
        }

        // Water rule 5: the floor beside water lies at least 0.3 m above its surface, the height
        // of the baked deep water edge, but where another body meets it at its surface or a river
        // falls into a lower one; and no water borders a chasm, a bridge, or a stair piece.
        [Test]
        public void TheWaterStaysIn()
        {
            var document = WaterRoom();
            SetCell(document.levels, 4, 4, '3');
            AssertError(Map(document), "the water 'r' at column 5, row 4 would run out over column 4, row 4, whose floor beside it lies at 1.5 m; "
                + "a floor beside water lies at least 0.3 m above its surface at 1.65 m. Mark that cell as water of the body, "
                + "raise its floor there to at least 1.95 m, or lower the surface to at most 1.2 m.");

            // Exactly 0.3 m above the surface holds; less does not.
            document = WaterRoom();
            document.waterBodies[0].surface = 1.7f;
            document.waterBodies[1].surface = 1.7f;
            AssertValid(Map(document));
            document.waterBodies[0].surface = 1.75f;
            document.waterBodies[1].surface = 1.75f;
            AssertHasError(Map(document), "the water 'l' at column 8, row 3 would run out over column 7, row 3, whose floor beside it lies at 2 m;");

            AssertHasError(Map(WithPool(CaveRoom(), 0.6f, new Vector2Int(3, 5))),
                "the water 'p' at column 3, row 5 borders the chasm cell at column 3, row 4; water borders no chasm, bridge, or stair piece.");
            AssertHasError(Map(WithPool(CaveRoom(), 0.6f, new Vector2Int(4, 5))),
                "the water 'p' at column 4, row 5 borders the bridge cell at column 4, row 4;");
        }

        // Water rule 5: two bodies that touch only at a corner lie at the same surface or at least
        // 0.3 m apart, as a river falls, since the World Builder's validation requires surfaces
        // that touch within 0.25 m to agree, which the bake runs.
        [Test]
        public void TwoBodiesThatTouchAtACornerLieAtOneSurfaceOrFallApart()
        {
            foreach (var surface in new[] { LowSurface, LowSurface - 0.35f })
            {
                AssertValid(Map(CornerRoom(surface)));
            }

            AssertError(Map(CornerRoom(1.5f)), "the water 'b' at column 3, row 1 touches the water 'a' at column 2, row 2 at a corner, "
                + "where their surfaces at 1.5 m and 1.65 m meet; two bodies that touch lie at the same surface or at least 0.3 m apart.");
        }

        // Water rule 6: a river shares an edge with the body it flows into, which lies at its
        // surface or at least 0.3 m below it, and falls into a lower one over one straight run.
        [Test]
        public void ARiverMeetsTheBodyItFlowsInto()
        {
            var document = WaterRoom();
            document.waterBodies[1].to = "v";
            AssertError(Map(document), "the River 'r' touches no cell of the body 'v' it flows into; a river shares an edge with that body.");

            // The brook reaches round the lake's north-east corner, so it falls south and west.
            document = WaterRoom();
            SetCell(document.rows, 10, 2, '.');
            SetCell(document.rows, 10, 3, '.');
            SetCell(document.levels, 10, 2, '3');
            SetCell(document.levels, 10, 3, '3');
            SetCell(document.water, 10, 2, 'v');
            SetCell(document.water, 10, 3, 'v');
            AssertError(Map(document), "the River 'v' falls into 'l' over edges that are not one straight unbroken run: "
                + "its edges with that body at column 8, row 2 and column 10, row 3 do not lie on one straight line.");

            document = WaterRoom();
            document.waterBodies[2].surface = 1.85f;
            for (var row = 1; row <= 2; row++)
            {
                SetCell(document.levels, 8, row, '3');
                SetCell(document.levels, 9, row, '3');
            }

            AssertHasError(Map(document), "the River 'v' falls only 0.2 m into 'l'; a river meets the body it flows into at its level or falls at least 0.3 m.");

            document = WaterRoom();
            document.waterBodies[2].kind = "Lake";
            document.waterBodies[2].to = null;
            document.waterBodies[0].kind = "River";
            document.waterBodies[0].to = "v";
            AssertHasError(Map(document), "the River 'l' flows into 'v', whose surface at 3.15 m lies above its own at 1.65 m;");
        }

        // Water rule 6: a waterfall lands on a cell of the body it falls into, where the layout's
        // fall lands. The brook of the fall room falls west into a lake one cell wide: from a
        // surface at 6 m its water lands 1.51 m out from the lip, in the lake, and from 12 m
        // 2.32 m out, beyond the lake over its bank.
        [Test]
        public void AWaterfallLandsOnTheBodyItFallsInto()
        {
            var map = Map(FallRoom(6f));
            AssertValid(map);
            var fall = UndergroundRoomLayout.Create(map).Water.Waterfalls[0].Fall;
            Assert.That(Vector2.Distance(fall.Lip, fall.Landing), Is.EqualTo(1.507f).Within(0.001f));

            AssertError(Map(FallRoom(12f)), "the River 'v' falls 10.35 m into 'l' and lands 2.324 m out from its lip, over column 2, row 1, "
                + "which is no cell of 'l'; a waterfall lands on the body it falls into, so give that body cells there or let the river fall less.");
        }

        // Water rule 7: from every water cell a walk that keeps level or goes down reaches dry
        // floor that the openings reach, since a character steps up less than a level, and it
        // steps into water 1.2 m deep only from water that deep, since the baked deep water edges
        // stop a walker in shallower water and let one already that deep walk out. Without its
        // beach the lake traps a walker, and so does the deep brook, whose only way out leads
        // into it.
        [Test]
        public void NobodyGetsStuckInTheWater()
        {
            Assert.That(CharacterCollisionSettings.Default.StepHeight, Is.LessThan(UndergroundRoomMap.LevelHeight));
            const string Trapped = " traps a walker: no walk from there that keeps level or goes down, and never steps from shallower water "
                + "into water 1.2 m deep, reaches dry floor that the openings reach.";

            var document = WaterRoom();
            for (var row = 5; row <= 6; row++)
            {
                SetCell(document.rows, 8, row, '.');
                SetCell(document.rows, 9, row, '.');
                SetCell(document.levels, 8, row, '0');
                SetCell(document.levels, 9, row, '0');
            }

            var errors = Map(document).Validate();
            Assert.That(errors, Has.Count.EqualTo(2), string.Join(Environment.NewLine, errors));
            Assert.That(errors[0], Does.Contain("the water 'v' at column 8, row 1" + Trapped));
            Assert.That(errors[1], Does.Contain("the water 'l' at column 8, row 3" + Trapped));

            // Without its own ramp the river, 0.65 m deep, has no way out: a walker in it cannot
            // step into the lake, 1.65 m deep.
            document = WaterRoom();
            SetCell(document.rows, 6, 5, '.');
            SetCell(document.levels, 6, 5, '4');
            SetCell(document.water, 6, 5, '.');
            AssertError(Map(document), "the water 'r' at column 5, row 4" + Trapped);

            // A shelf of the deep pool 0.65 m deep beside its bank: a walker who drops onto it
            // can neither climb the bank nor step into the deep water.
            document = DeepPool();
            SetCell(document.levels, 3, 2, '2');
            AssertError(Map(document), "the water 'l' at column 3, row 2" + Trapped);

            // A shelf 0.65 m deep in row 1 from which a ramp falls into the deep pool: a walker
            // who comes down the ramp from the shelf stops where its water reaches 1.2 m, so only
            // one already that deep walks up out of the pool onto the shelf.
            document = DeepPool();
            SetCell(document.levels, 3, 1, '2');
            SetCell(document.water, 3, 1, 'l');
            SetCell(document.rows, 3, 2, 'n');
            AssertError(Map(document), "the water 'l' at column 3, row 1" + Trapped);
        }

        // Rule 9 with the water: a walker steps into water 1.2 m deep only from water that deep,
        // so a ford whose sill lies that deep below the surface joins no two openings, though its
        // ramps reach the sill and a walker on it walks out up either side; 1.15 m deep it does.
        [Test]
        public void AFordDeeperThanAWalkerWadesJoinsNoOpenings()
        {
            AssertError(Map(FordRoom("04420002440")),
                "the entry cell of the opening 'G' at column 9, row 2 cannot be reached from the entry cell of the opening 'F' at column 1, row 2.");
            AssertValid(Map(FordRoom("04421112440")));
        }

        // Water rule 8: a bank beside water that reaches the block depth is a flat cell, which
        // the layout lines with the kit's curb, so the kit has one.
        [Test]
        public void ADeepBankIsAFlatCellOfAKitWithACurb()
        {
            AssertValid(Map(DeepPool()));

            // A ramp east of the pool rises from the floor to a floor 1 m higher.
            var document = DeepPool();
            SetCell(document.rows, 5, 3, 'n');
            SetCell(document.levels, 5, 2, '6');
            AssertError(Map(document), "the water 'l' at column 4, row 3 reaches 1.2 m deep beside the dry ramp cell at column 5, row 3; "
                + "a bank beside water this deep is a flat cell, which the layout lines with a curb.");

            // The masonry kit has no curb.
            var masonry = WithPool(WithStairUp(Rows()), 1.5f, new Vector2Int(2, 3));
            AssertHasError(Map(masonry), "the water 'p' at column 2, row 3 reaches 1.2 m deep beside the dry floor at column 2, row 2, "
                + "but the kit Masonry has no curb to line a bank beside water this deep; keep the water shallower there.");
        }

        // The numbers that the water rules share with the simulation and with the validation of
        // the World's water.
        [Test]
        public void TheWaterRulesKeepTheNumbersOfTheSimulation()
        {
            var deepWaterEdges = typeof(WaterRules).Assembly.GetType("Mmorpg.GameSimulation.DeepWaterEdges", true);
            var height = (float)deepWaterEdges.GetField("HeightAboveSurface", BindingFlags.Public | BindingFlags.Static).GetRawConstantValue();
            Assert.That(UndergroundRoomWater.BankHeightAboveSurface, Is.EqualTo(height));
            Assert.That(UndergroundRoomWater.MinimumFall, Is.GreaterThan(WaterValidation.MeetingHeight));
            Assert.That(UndergroundRoomMap.LevelHeight - UndergroundRoomWater.BankHeightAboveSurface, Is.GreaterThan(0f),
                "water one level below a floor lies far enough below it");
        }

        // A dry flat cell beside water that reaches the block depth has the kit's curb on that
        // edge, as on a chasm's rim, at the cell's own height, also high above the water; a bank
        // beside water that stays shallower has none.
        [Test]
        public void ADryFloorBesideDeepWaterHasACurb()
        {
            // The lake's west bank at column 7: row 3 beside the lake, row 5 beside the low ramp
            // of the beach; the river's banks and row 6, beside the beach's high ramp, stay open.
            var curbs = Curbs(Layout(WaterRoom()));
            Assert.That(curbs, Has.Length.EqualTo(2));
            AssertCurb(curbs[0], new Vector3(16f, 2f, 11f), 270);
            AssertCurb(curbs[1], new Vector3(16f, 2f, 7f), 270);

            var document = WaterRoom();
            SetCell(document.levels, 7, 3, '7');
            curbs = Curbs(Layout(document));
            Assert.That(curbs, Has.Length.EqualTo(2));
            AssertCurb(curbs[0], new Vector3(16f, 3.5f, 11f), 270);
        }

        // A river flows from cell to cell toward its mouth: south along the narrow arm of the L,
        // east along its wide arm, round the corner where they meet, at full speed in the middle
        // and half speed on a bank, where only half of the quads around a vertex are water.
        [Test]
        public void ARiverFlowsAlongItsCellsAndSlowsAtItsBanks()
        {
            var river = Surface(Layout(FlowRoom()), 'r');
            var speed = UndergroundRoomWater.DefaultRiverSpeed;
            AssertFlow(river, 5f, 15f, new Vector2(0f, -speed));
            AssertFlow(river, 5f, 13f, new Vector2(0f, -speed));
            AssertFlow(river, 4f, 13f, new Vector2(0f, -speed * 0.5f));
            AssertFlow(river, 5f, 12f, new Vector2(speed * 0.5f, -speed * 0.5f));
            AssertFlow(river, 8f, 10f, new Vector2(speed, 0f));
            AssertFlow(river, 8f, 12f, new Vector2(speed * 0.5f, 0f));
            AssertFlow(river, 8f, 8f, new Vector2(speed * 0.5f, 0f));
        }

        // Where a river meets a body of its own surface, both surfaces are still on their shared
        // edge, so they agree, and the river's flow and foam ease in over 2 m from it; the churn
        // of the waterfall that spreads in the lake ends there too.
        [Test]
        public void TwoBodiesMeetStillAtAJunction()
        {
            var flowRoom = Layout(FlowRoom());
            var river = Surface(flowRoom, 'r');
            var speed = UndergroundRoomWater.DefaultRiverSpeed;
            AssertFlow(river, 11f, 10f, new Vector2(speed * 0.5f, 0f));
            foreach (var surface in new[] { river, Surface(flowRoom, 'l') })
            {
                for (var z = 8f; z <= 12f; z++)
                {
                    AssertFlow(surface, 12f, z, Vector2.zero);
                    Assert.That(Turbulence(surface, 12f, z), Is.EqualTo(0f), surface.Body.Id + " at z " + z);
                }
            }

            var waterRoom = Layout(WaterRoom());
            var lake = Surface(waterRoom, 'l');
            var landing = waterRoom.Water.Waterfalls[0].Fall.Landing;
            Assert.That(Churn(new Vector2(16f, 10f), landing, out _), Is.GreaterThan(0.1f), "the churn reaches the junction");
            foreach (var surface in new[] { Surface(waterRoom, 'r'), lake })
            {
                for (var z = 8f; z <= 10f; z++)
                {
                    AssertFlow(surface, 16f, z, Vector2.zero);
                    Assert.That(Turbulence(surface, 16f, z), Is.EqualTo(0f), surface.Body.Id + " at z " + z);
                }
            }

            var churn = Churn(new Vector2(17f, 10f), landing, out var spread);
            Assert.That(Turbulence(lake, 17f, 10f), Is.EqualTo(churn * 0.5f).Within(Tolerance));
            AssertFlow(lake, 17f, 10f, spread * 0.5f);
            Assert.That(Turbulence(Surface(waterRoom, 'r'), 15f, 9f), Is.EqualTo(ShallowFoam(LowSurface - 1f) * 0.5f).Within(Tolerance));
        }

        // The brook falls over the middle of its two cells' edges with the lake, as wide as they
        // are but 0.1 m at each end, from its surface, 1.65 m deep there, to the lake's.
        [Test]
        public void ARiverFallsOverOneRunIntoALowerBody()
        {
            var fall = Layout(WaterRoom()).Water.Waterfalls[0].Fall;
            AssertNear(fall.Lip, new Vector2(18f, 12f));
            AssertNear(fall.Downstream, Vector2.down);
            Assert.That(fall.HalfWidth, Is.EqualTo(1.9f).Within(Tolerance));
            Assert.That(fall.Surface, Is.EqualTo(HighSurface).Within(Tolerance));
            Assert.That(fall.Depth, Is.EqualTo(HighSurface - 1.5f).Within(Tolerance));
            Assert.That(fall.LandingLevel, Is.EqualTo(LowSurface).Within(Tolerance));
            Assert.That(fall.Speed, Is.EqualTo(UndergroundRoomWater.WaterfallSpeed));
            var seconds = Mathf.Sqrt(2f * (HighSurface - LowSurface) / WaterfallFall.Gravity);
            AssertNear(fall.Landing, new Vector2(18f, 12f - (UndergroundRoomWater.WaterfallSpeed * seconds)));

            // In world space for a room whose origin lies elsewhere.
            var world = Layout(WaterRoom()).Water.Waterfalls[0].FallFrom(new Vector3(100f, 3f, 1000f));
            AssertNear(world.Lip, new Vector2(118f, 1012f));
            Assert.That(world.Surface, Is.EqualTo(HighSurface + 3f).Within(Tolerance));
            Assert.That(world.LandingLevel, Is.EqualTo(LowSurface + 3f).Within(Tolerance));
            Assert.That(world.Depth, Is.EqualTo(fall.Depth));
        }

        // The lake churns fully around the waterfall's landing and less further out, and its
        // water spreads away from the landing; far from it the lake lies still.
        [Test]
        public void TheWaterChurnsWhereAWaterfallLands()
        {
            var layout = Layout(WaterRoom());
            var lake = Surface(layout, 'l');
            var landing = layout.Water.Waterfalls[0].Fall.Landing;
            foreach (var point in new[] { new Vector2(18f, 11f), new Vector2(18f, 10f), new Vector2(20f, 11f), new Vector2(18f, 4f) })
            {
                var churn = Churn(point, landing, out var spread);
                Assert.That(Turbulence(lake, point.x, point.y), Is.EqualTo(churn).Within(Tolerance), point.ToString());
                AssertFlow(lake, point.x, point.y, spread);
            }

            Assert.That(Turbulence(lake, 18f, 11f), Is.EqualTo(1f));
            Assert.That(Turbulence(lake, 18f, 4f), Is.EqualTo(0f));
            Assert.That(Flow(lake, 18f, 10f).y, Is.LessThan(-0.4f));
            Assert.That(Flow(lake, 20f, 11f).x, Is.GreaterThan(0.2f));
        }

        // A river foams along the last 1.5 m before its lip, fully on it, and shallow flowing
        // water foams: fully over a sill 0.65 m deep and not at all in water 1.65 m deep.
        [Test]
        public void ARiverFoamsBeforeItsLipAndOverAShallowSill()
        {
            var brook = Surface(Layout(WaterRoom()), 'v');
            foreach (var x in new[] { 16f, 18f, 20f })
            {
                Assert.That(Turbulence(brook, x, 12f), Is.EqualTo(UndergroundRoomWater.LipFoam).Within(Tolerance), "x " + x);
            }

            var oneMeterBack = UndergroundRoomWater.LipFoam * (1f - WorldBuilderGeometry.Smooth01(1f / UndergroundRoomWater.LipFoamLength));
            Assert.That(Turbulence(brook, 18f, 13f), Is.EqualTo(oneMeterBack).Within(Tolerance));
            Assert.That(Turbulence(brook, 18f, 14f), Is.EqualTo(0f));
            AssertFlow(brook, 18f, 12f, new Vector2(0f, -UndergroundRoomWater.DefaultRiverSpeed));

            var river = Surface(Layout(FlowRoom()), 'r');
            var sill = ShallowFoam(LowSurface - 1f);
            Assert.That(sill, Is.GreaterThan(0.3f));
            Assert.That(Turbulence(river, 6f, 10f), Is.EqualTo(sill).Within(Tolerance));
            Assert.That(Turbulence(river, 5f, 15f), Is.EqualTo(sill).Within(Tolerance));
            Assert.That(Turbulence(river, 10f, 10f), Is.EqualTo(0f));
        }

        // Twelve by nine cells of the Cave kit, the dry floor at level 4, 2 m: a Frame 'F' that
        // opens west at column 0, row 3; the lake 'l' at level 0 in columns 8 and 9 of rows 3 and
        // 4, x 16 to 20 and z 8 to 12, 1.65 m deep, with its beach of two ramp cells rising south
        // in rows 5 and 6 to the floor of row 7; the river 'r' at level 2, 0.65 m deep, in
        // columns 5 to 7 of row 4, which meets the lake at its surface, with its own way out, a
        // ramp cell at column 6, row 5 that rises south to the floor, since a walker in its
        // shallow water cannot step into the deep lake; and the brook 'v' at level 3, 1.65 m deep,
        // in columns 8 and 9 of rows 1 and 2, in a channel of rock, which falls 1.5 m into the
        // lake over z 12.
        private static UndergroundRoomDocument WaterRoom()
        {
            var document = CaveDocument(
                new[]
                {
                    "############",
                    "#.....##..##",
                    "#.....##..##",
                    "F.........##",
                    "#.........##",
                    "#.....s.ss##",
                    "#.......ss##",
                    "#.........##",
                    "############"
                },
                new[]
                {
                    "000000000000",
                    "044444003300",
                    "044444003300",
                    "044444440000",
                    "044442220000",
                    "044444240000",
                    "044444442200",
                    "044444444400",
                    "000000000000"
                },
                Frame());
            document.water = new[]
            {
                "............",
                "........vv..",
                "........vv..",
                "........ll..",
                ".....rrrll..",
                "......r.ll..",
                "........ll..",
                "............",
                "............"
            };
            document.waterBodies = new[]
            {
                Body("l", "lake", "Lake", LowSurface),
                Body("r", "river", "River", LowSurface, "l"),
                Body("v", "brook", "River", HighSurface, "l")
            };
            return document;
        }

        // Nine by nine cells of the Cave kit, the dry floor at level 4: a Frame 'F' that opens
        // west at column 0, row 2; the river 'r' in an L, one cell wide south along column 2 in
        // rows 1 and 2 and two cells wide east along rows 3 and 4 to column 5, x 4 to 12 and z 8
        // to 12, a sill at level 2, 0.65 m deep, but in columns 4 and 5, which lie at level 0; it
        // meets the lake 'l' at level 0 in columns 6 and 7 of the same rows at x 12, and the
        // lake's beach rises south in rows 5 and 6. A walker on the sill cannot step into the
        // deep water, so a ramp cell of the river at column 2, row 5 rises south out of it.
        private static UndergroundRoomDocument FlowRoom()
        {
            var document = CaveDocument(
                new[]
                {
                    "#########",
                    "#.......#",
                    "F.......#",
                    "#.......#",
                    "#.......#",
                    "#.s...ss#",
                    "#.....ss#",
                    "#.......#",
                    "#########"
                },
                new[]
                {
                    "000000000",
                    "042444440",
                    "042444440",
                    "042200000",
                    "042200000",
                    "042444000",
                    "044444220",
                    "044444440",
                    "000000000"
                },
                Frame());
            document.water = new[]
            {
                ".........",
                "..r......",
                "..r......",
                "..rrrrll.",
                "..rrrrll.",
                "..r...ll.",
                "......ll.",
                ".........",
                "........."
            };
            document.waterBodies = new[]
            {
                Body("l", "lake", "Lake", LowSurface),
                Body("r", "river", "River", LowSurface, "l")
            };
            return document;
        }

        // Seven by eight cells of the Cave kit, the dry floor at level 4: a Frame 'F' that opens
        // west at column 0, row 2, and the lake 'l' at level 0 in columns 3 and 4 of rows 2 and
        // 3, with its beach of two ramp cells rising south in rows 4 and 5.
        private static UndergroundRoomDocument DeepPool()
        {
            var document = CaveDocument(
                new[]
                {
                    "#######",
                    "#.....#",
                    "F.....#",
                    "#.....#",
                    "#..ss.#",
                    "#..ss.#",
                    "#.....#",
                    "#######"
                },
                new[]
                {
                    "0000000",
                    "0444440",
                    "0440040",
                    "0440040",
                    "0440040",
                    "0442240",
                    "0444440",
                    "0000000"
                },
                Frame());
            document.water = new[]
            {
                ".......",
                ".......",
                "...ll..",
                "...ll..",
                "...ll..",
                "...ll..",
                ".......",
                "......."
            };
            document.waterBodies = new[] { Body("l", "lake", "Lake", LowSurface) };
            return document;
        }

        // Eleven by five cells of the Cave kit, the dry floor at level 4: a Frame 'F' that opens
        // west at column 0, row 2 and a Frame 'G' that opens east at column 10, row 2, joined only
        // by a ford through the lake 'l' in columns 3 to 7 of row 2, between walls of rock: two
        // ramp cells fall west of its sill in column 5 and two rise east of it, at the levels of
        // the row.
        private static UndergroundRoomDocument FordRoom(string fordLevels)
        {
            var east = Frame("G", "east");
            east.transition = DownTransition;
            var document = CaveDocument(
                new[]
                {
                    "###########",
                    "#..#####..#",
                    "F..ww.ee..G",
                    "#..#####..#",
                    "###########"
                },
                new[]
                {
                    "00000000000",
                    "04400000440",
                    fordLevels,
                    "04400000440",
                    "00000000000"
                },
                Frame(),
                east);
            document.water = new[] { "...........", "...........", "...lllll...", "...........", "..........." };
            document.waterBodies = new[] { Body("l", "lake", "Lake", LowSurface) };
            return document;
        }

        // Seven by six cells of the Cave kit, the dry floor at level 4: a Frame 'F' that opens
        // west at column 0, row 2; the pond 'a' at level 2, 0.65 m deep, at column 2, row 2 with
        // its ramp south out of it, and the basin 'b' at level 2 and the surface at column 3, row
        // 1 with its ramp east out of it, so the two touch only at a corner.
        private static UndergroundRoomDocument CornerRoom(float surface)
        {
            var document = CaveDocument(
                new[]
                {
                    "#######",
                    "#...e.#",
                    "F.....#",
                    "#.s...#",
                    "#.....#",
                    "#######"
                },
                new[]
                {
                    "0000000",
                    "0442240",
                    "0424440",
                    "0424440",
                    "0444440",
                    "0000000"
                },
                Frame());
            document.water = new[] { ".......", "...bb..", "..a....", "..a....", ".......", "......." };
            document.waterBodies = new[] { Body("a", "pond", "Lake", LowSurface), Body("b", "basin", "Lake", surface) };
            return document;
        }

        // Seven by seven cells of the Cave kit, the dry floor at level 4: a Frame 'F' that opens
        // west at column 0, row 2; the lake 'l' at level 0 in column 3 of rows 1 and 2, one cell
        // wide, with its beach of two ramp cells rising south in rows 3 and 4; and the brook 'v'
        // at level 9, 4.5 m, at the surface at column 4, row 1, in a nook of rock, which falls
        // west into the lake over x 8.
        private static UndergroundRoomDocument FallRoom(float surface)
        {
            var document = CaveDocument(
                new[]
                {
                    "#######",
                    "#....##",
                    "F...###",
                    "#..s..#",
                    "#..s..#",
                    "#.....#",
                    "#######"
                },
                new[]
                {
                    "0000000",
                    "0440900",
                    "0440000",
                    "0440440",
                    "0442440",
                    "0444440",
                    "0000000"
                },
                Frame());
            document.water = new[] { ".......", "...lv..", "...l...", "...l...", "...l...", ".......", "......." };
            document.waterBodies = new[] { Body("l", "lake", "Lake", LowSurface), Body("v", "brook", "River", surface, "l") };
            return document;
        }

        // The document with the lake 'p' at the surface in the cells.
        private static UndergroundRoomDocument WithPool(UndergroundRoomDocument document, float surface, params Vector2Int[] cells)
        {
            document.water = document.rows.Select(row => new string('.', row.Length)).ToArray();
            foreach (var cell in cells)
            {
                SetCell(document.water, cell.x, cell.y, 'p');
            }

            document.waterBodies = new[] { Body("p", "pool", "Lake", surface) };
            return document;
        }

        private static UndergroundRoomWaterBodyDocument Body(string mark, string id, string kind, float surface, string to = null)
        {
            return new UndergroundRoomWaterBodyDocument { mark = mark, id = id, kind = kind, surface = surface, to = to };
        }

        private static UndergroundRoomWaterSurface Surface(UndergroundRoomLayout layout, char mark)
        {
            return layout.Water.Surfaces.Single(surface => surface.Body.Mark == mark);
        }

        private static UndergroundRoomPiece[] Curbs(UndergroundRoomLayout layout)
        {
            return layout.Pieces
                .Where(piece => piece.Kind == UndergroundRoomPieceKind.Curb)
                .OrderByDescending(piece => piece.Position.z)
                .ToArray();
        }

        private static void AssertCurb(UndergroundRoomPiece curb, Vector3 position, int yawDegrees)
        {
            Assert.That(curb.Name, Is.EqualTo("Curb"));
            Assert.That(Vector3.Distance(curb.Position, position), Is.LessThan(Tolerance), "a curb at " + curb.Position.ToString("F3"));
            Assert.That(curb.YawDegrees, Is.EqualTo(yawDegrees));
        }

        // The index of the surface's vertex at the point of room space in plan.
        private static int VertexAt(UndergroundRoomWaterSurface surface, float x, float z)
        {
            var vertices = surface.Mesh.Vertices;
            for (var index = 0; index < vertices.Count; index++)
            {
                if (Mathf.Abs(vertices[index].x - x) < Tolerance && Mathf.Abs(vertices[index].z - z) < Tolerance)
                {
                    return index;
                }
            }

            Assert.Fail(surface.Body.Id + " has no vertex at (" + x + ", " + z + ").");
            return -1;
        }

        private static Vector2 Flow(UndergroundRoomWaterSurface surface, float x, float z)
        {
            return surface.Mesh.Flows[VertexAt(surface, x, z)];
        }

        private static float Turbulence(UndergroundRoomWaterSurface surface, float x, float z)
        {
            return surface.Mesh.Colors[VertexAt(surface, x, z)].r;
        }

        private static void AssertFlow(UndergroundRoomWaterSurface surface, float x, float z, Vector2 expected)
        {
            var flow = Flow(surface, x, z);
            Assert.That(Vector2.Distance(flow, expected), Is.LessThan(Tolerance),
                surface.Body.Id + " flows " + flow.ToString("F4") + " at (" + x + ", " + z + "), not " + expected.ToString("F4"));
        }

        private static void AssertNear(Vector2 actual, Vector2 expected)
        {
            Assert.That(Vector2.Distance(actual, expected), Is.LessThan(Tolerance), actual.ToString("F4") + ", not " + expected.ToString("F4"));
        }

        // The churn and the spread of a landing at the point, with the room's numbers.
        private static float Churn(Vector2 point, Vector2 landing, out Vector2 spread)
        {
            spread = Vector2.zero;
            var churn = 0f;
            WaterfallChurn.Add(
                point,
                landing,
                UndergroundRoomWater.ChurnRadius,
                UndergroundRoomWater.ChurnFade,
                UndergroundRoomWater.SpreadSpeed,
                ref spread,
                ref churn);
            return churn;
        }

        // The foam of a river this deep.
        private static float ShallowFoam(float depth)
        {
            return UndergroundRoomWater.ShallowFoam
                * Mathf.Clamp01((UndergroundRoomWater.ShallowFoamDepth - depth) / UndergroundRoomWater.ShallowFoamFade);
        }
    }
}
