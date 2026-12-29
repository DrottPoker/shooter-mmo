using System.Text.Json;
using Mmorpg.GameSimulation;
using Mmorpg.Testing;
using Mmorpg.WorldData.Content;
using static Mmorpg.Shared.Tests.MovementRouteAssertions;

namespace Mmorpg.Shared.Tests;

// The water of the waterside cave as the bake of Development World 2 holds it, walked with the
// shared route planner and movement simulation.
public sealed partial class DevelopmentWorldLayoutTests
{
    // The waterside cave as its room map, content/worlds/development-world-2/rooms/
    // waterside-cave.json, lays it out from the place's south-west corner: cell c spans x 384 + 2c
    // and row r, counted from the north, z 1416 + 2 (18 - r). Its dry floor lies at 2 m, the
    // terrace in its north-east at 3.5 m, the spring pool, the river, and the lake at 1.65 m,
    // 1.65 m deep, and the upper pond and the brook on the terrace at 3.15 m. The ford crosses
    // the river on column 12, x 408 to 410, down two ramp cells to its sill in rows 8 and 9,
    // z 1434 to 1438, 0.65 m deep, and up two to the floor; east and west of the sill the river's
    // bed falls over two ramp cells, the ford's shoulders, to 1.65 m deep. The island in the lake
    // fills columns 13 and 14 of row 15, x 410 to 414 and z 1422 to 1424, and its sill, row 15's
    // column 17, leads from the east bank. The kit's curb, 0.4 m deep, lines every dry floor
    // beside water that reaches the block depth, on the water's side of the edge. The bridge
    // crosses the river's northern arm on row 5, z 1442 to 1444, at column 9, x 402 to 404, its
    // deck at 2.5 m between raised floors at columns 8 and 10, which ramps at columns 7 and 11
    // reach from the floor; its deck's underside lies 2.3 m above the river's bed, and its rails
    // line the deck's north and south edges.
    private const string CavePlaceId = "waterside-cave";
    private const string CaveMouthId = "waterside-cave-mouth";
    private const float CaveFloor = 2f;
    private const float CaveTerrace = 3.5f;
    private const float CaveSill = 1f;
    private const float CaveFordWestX = 408f;
    private const float CaveFordEastX = 410f;
    private const float CaveFordSouthZ = 1434f;
    private const float CaveFordNorthZ = 1438f;
    private const float CaveIslandSillWestX = 418f;
    private const float CaveIslandSillEastX = 420f;
    private const float CaveIslandSouthZ = 1422f;
    private const float CaveIslandNorthZ = 1424f;
    private const float CaveBridgeDeck = 2.5f;
    private const float CaveBridgeWestX = 402f;
    private const float CaveBridgeEastX = 404f;
    private const float CaveBridgeSouthZ = 1442f;
    private const float CaveBridgeNorthZ = 1444f;

    // The bake lists the bodies by their hierarchy paths.
    private static readonly string[] CheckedInWaterBodyIds =
    [
        "meadow-rift-cascade",
        "meadow-rift-plunge",
        "meadow-rift-race",
        "meadow-rift-sink",
        "meadow-rift-spring",
        "waterside-lake",
        "waterside-river",
        "waterside-sea",
        "waterside-stream",
        "waterside-cave-brook",
        "waterside-cave-lake",
        "waterside-cave-river",
        "waterside-cave-spring-pool",
        "waterside-cave-upper-pond",
    ];

    [Fact]
    public void CollisionSourceHoldsTheWaterOfTheSurfaceAndBothCaves()
    {
        var path = Path.Combine(ContentLayout.WorldDirectory(RepositoryPaths.Content, TestWorld), ContentLayout.CollisionSourceFileName);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var bodies = document.RootElement.GetProperty("Water").EnumerateArray().Select(water => water.GetProperty("BodyId").GetString()).ToArray();

        Assert.Equal(CheckedInWaterBodyIds, bodies);
    }

    // The sills of the ford and of the island are waded at the wading speed, the brook on the
    // terrace is walked at full speed, the upper pond's floor is waded, and the spring pool, the
    // river, also below the bridge, which a ray from below its deck finds, and the lake are
    // deeper than a walker goes.
    [Theory]
    [InlineData("the ford's north sill cell", 409f, 1437f, 50f, CaveSill, "waterside-cave-river", 0.65f)]
    [InlineData("the ford's south sill cell", 409f, 1435f, 50f, CaveSill, "waterside-cave-river", 0.65f)]
    [InlineData("the island's sill", 419f, 1423f, 50f, CaveSill, "waterside-cave-lake", 0.65f)]
    [InlineData("the brook", 409f, 1451f, 50f, 3f, "waterside-cave-brook", 0.15f)]
    [InlineData("the upper pond", 415f, 1451f, 50f, 2.5f, "waterside-cave-upper-pond", 0.65f)]
    [InlineData("the spring pool", 403f, 1451f, 50f, 0f, "waterside-cave-spring-pool", 1.65f)]
    [InlineData("the river", 403f, 1447f, 50f, 0f, "waterside-cave-river", 1.65f)]
    [InlineData("the river below the bridge", 403f, 1443f, 2f, 0f, "waterside-cave-river", 1.65f)]
    [InlineData("the lake", 413f, 1427f, 50f, 0f, "waterside-cave-lake", 1.65f)]
    public void WatersideCaveWaterIsAsDeepAsItsMapSays(string water, float x, float z, float from, float bed, string bodyId, float expectedDepth)
    {
        var ground = GroundBelow(DevelopmentWorld2.Value, x, z, from);
        Assert.True(MathF.Abs(ground.Y - bed) < 0.01f, $"The bed of {water} lies at {ground.Y}.");
        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, ground, new CollisionQueryBuffer(), out var depth, out var body), $"{water} has no water.");
        Assert.Equal(bodyId, body);
        Assert.InRange(depth, expectedDepth - 0.01f, expectedDepth + 0.01f);
        Assert.Equal(expectedDepth >= WaterRules.WadeDepth ? WaterRules.WadeSpeedMultiplier : 1f, WaterRules.SpeedMultiplier(depth));
    }

    // The island and the upper end of the beach, whose ramp rises out of the lake to the floor,
    // are dry; lower down the beach is waded.
    [Fact]
    public void WatersideCaveIslandAndTheTopOfTheBeachAreDry()
    {
        var buffer = new CollisionQueryBuffer();
        foreach (var (place, x, z, floor) in new[]
                 {
                     ("the island", 411f, 1423f, CaveFloor),
                     ("the island's east end", 413.5f, 1423f, CaveFloor),
                     ("the top of the beach", 400.5f, 1423f, 1.875f),
                     ("the beach's dry end", 401.25f, 1425f, 1.6875f),
                 })
        {
            var ground = GroundBelow(DevelopmentWorld2.Value, x, z);
            Assert.True(MathF.Abs(ground.Y - floor) < 0.01f, $"{place} lies at {ground.Y}.");
            Assert.False(WaterRules.TryGetDepth(DevelopmentWorld2.Value, ground, buffer, out var depth), $"{place} stands {depth} m deep in water.");
        }

        var beach = GroundBelow(DevelopmentWorld2.Value, 403f, 1423f);
        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, beach, buffer, out var beachDepth));
        Assert.InRange(beachDepth, 0.35f, 0.45f);
    }

    // From the arrival inside the mouth a route leads across the river, over the bridge or the
    // ford's sill, the two ways across it, to the east side, to the island over its sill, and up
    // the terrace's ramp; the route to the east side, the bridge's way, crosses on the bridge.
    [Theory]
    [InlineData("the east side", 421f, CaveFloor, 1435f, false, true)]
    [InlineData("the island", 412f, CaveFloor, 1423f, true, false)]
    [InlineData("the terrace", 423f, CaveTerrace, 1449f, false, false)]
    public void WatersideCaveRoutesLeadFromTheMouthOverTheBridgeOrTheFord(string target, float x, float y, float z, bool overTheIslandSill, bool overTheBridge)
    {
        var manifest = LoadManifest(TestWorld);
        var arrival = Transition(manifest, CaveMouthId).ends.Single(end => end.placeId == CavePlaceId).arrival;
        var start = new SimulationVector3(arrival.x, arrival.y, arrival.z);
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, start, new SimulationVector3(x, y, z));

        var overTheFord = false;
        var onTheBridge = false;
        var overTheSill = false;
        FollowEveryTick(SettingsFor(TestWorld), start, plan, state =>
        {
            overTheFord |= state.PositionX > CaveFordWestX && state.PositionX < CaveFordEastX
                && state.PositionZ > CaveFordSouthZ && state.PositionZ < CaveFordNorthZ;
            onTheBridge |= OnTheBridge(state);
            overTheSill |= state.PositionX > CaveIslandSillWestX && state.PositionX < CaveIslandSillEastX
                && state.PositionZ > CaveIslandSouthZ && state.PositionZ < CaveIslandNorthZ;
        });

        Assert.True(overTheFord || onTheBridge, $"The route to {target} crossed neither the ford nor the bridge.");
        if (overTheBridge)
        {
            Assert.True(onTheBridge, $"The route to {target} did not cross the bridge.");
        }

        Assert.Equal(overTheIslandSill, overTheSill);
    }

    // A route between the bridge's two ends leads over its deck and arrives without a step in
    // the water below it.
    [Fact]
    public void WatersideCaveRouteOverTheBridgeArrivesDry()
    {
        var start = new SimulationVector3(401f, CaveBridgeDeck, 1443f);
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the bridge's east end", start, new SimulationVector3(405f, CaveBridgeDeck, 1443f));

        var buffer = new CollisionQueryBuffer();
        var onTheBridge = false;
        var wetTicks = 0;
        FollowEveryTick(SettingsFor(TestWorld), start, plan, state =>
        {
            onTheBridge |= OnTheBridge(state);
            wetTicks += WaterRules.TryGetDepth(DevelopmentWorld2.Value, state.Position, buffer, out _) ? 1 : 0;
        });

        Assert.True(onTheBridge, "The route between the bridge's ends did not cross its deck.");
        Assert.Equal(0, wetTicks);
    }

    // A straight walk over the bridge, up the ramp to its west end, over the deck, and down the
    // ramp from its east end to the floor at the top of the ford's ramp, stays dry.
    [Fact]
    public void WatersideCaveWalkOverTheBridgeStaysDry()
    {
        var (final, _, wetTicks) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(397f, CaveFloor, 1443f), new SimulationVector3(409f, CaveFloor, 1443f));

        Assert.True(DistanceXz(final, 409f, 1443f) < 0.05f, $"The walk over the bridge ended at ({final.PositionX}, {final.PositionZ}).");
        Assert.InRange(final.PositionY, CaveFloor - 0.05f, CaveFloor + 0.05f);
        Assert.Equal(0, wetTicks);
    }

    // A walker on the bridge's deck who turns north or south is stopped by the rail on that
    // side, on the deck, and never stands in the water below.
    [Theory]
    [InlineData("north", 1448f)]
    [InlineData("south", 1438f)]
    public void WatersideCaveBridgeRailsKeepAWalkerOnTheDeck(string side, float z)
    {
        var (final, _, wetTicks) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(403f, CaveBridgeDeck, 1443f), new SimulationVector3(403f, 0f, z));

        Assert.Equal(0, wetTicks);
        Assert.InRange(final.PositionY, CaveBridgeDeck - 0.05f, CaveBridgeDeck + 0.05f);
        Assert.True(
            final.PositionZ > CaveBridgeSouthZ && final.PositionZ < CaveBridgeNorthZ,
            $"The walk {side} from the deck ended at ({final.PositionX}, {final.PositionY}, {final.PositionZ}).");
    }

    // The raised floors at the bridge's ends lie a level above the banks beside them, but for the
    // bank north of the east end, which lies level with it, so they are ledges: a straight walk
    // from them diagonally toward the river passes the end of the bridge's rail, onto the top of
    // the bank's curb at the floor's height, and off it into the river. A curb stops a walk on the
    // bank's own floor only. Rule 14 of the map guarantees the way out: from where it lands,
    // 1.65 m deep, the walker walks to the floor north of the ford, along the river's bed, below
    // the bridge when it landed north of it, and up the ford's west shoulder. Should the walk ever stop landing in the river, the documents that name these
    // ends as such a ledge need to change with this test.
    [Theory]
    [InlineData("north-east from the west end", 401f, 405f, 1447f, true)]
    [InlineData("south-east from the west end", 401f, 405f, 1439f, false)]
    [InlineData("south-west from the east end", 405f, 401f, 1439f, false)]
    public void WatersideCaveWalkerWhoLeavesTheBridgesEndsIntoTheRiverWalksOut(string walk, float startX, float x, float z, bool northOfTheBridge)
    {
        var (landing, _, _) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(startX, CaveBridgeDeck, 1443f), new SimulationVector3(x, 0f, z));

        AssertLandedIn(walk, landing, "waterside-cave-river");
        Assert.True(
            northOfTheBridge ? landing.PositionZ > CaveBridgeNorthZ : landing.PositionZ < CaveBridgeSouthZ,
            $"The walk {walk} landed at ({landing.PositionX}, {landing.PositionY}, {landing.PositionZ}).");
        AssertWalksOutOverTheFordsShoulder(walk, landing.Position, northOfTheBridge);
    }

    // The brook's lip north of the terrace lies a level below it, so the curb between the lip and
    // the spring pool ends at the terrace's height: a straight walk from the terrace north-west
    // follows the terrace's own curb, passes over the lip's, and lands in the pool, 1.65 m deep.
    // From there the walker walks out along the beds of the pool and the river, below the bridge,
    // and up the ford's west shoulder.
    [Fact]
    public void WatersideCaveWalkerWhoLeavesTheTerraceIntoTheSpringPoolWalksOut()
    {
        const string walk = "north-west from the terrace";
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(407f, CaveTerrace, 1447.4f);
        var path = new MovementPath(1, [new SimulationVector3(404.5f, 0f, 1451.73f)]);
        var landing = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var overTheLipsCurb = false;
        for (uint tick = 1; tick <= 3_000 && landing.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            landing = PlayerMovementSimulation.Step(landing, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            overTheLipsCurb |= landing.PositionX > 405.6f && landing.PositionX < 406f
                && landing.PositionZ > 1450f && landing.PositionZ < 1452f && landing.PositionY > 3f;
        }

        Assert.Equal(path.Count, landing.PathProgress.NextWaypointIndex);
        Assert.True(overTheLipsCurb, "The walk off the terrace did not pass over the curb of the brook's lip.");
        AssertLandedIn(walk, landing, "waterside-cave-spring-pool");
        AssertWalksOutOverTheFordsShoulder(walk, landing.Position, true);
    }

    // A straight walk off the brook's lip or off the terrace toward the rock north of the spring
    // pool once landed on the top of the pool's north wall, which stood on the pool's bed with its
    // top 2.5 m up, walked along it, and fell behind it out of the world. That wall stands at the
    // pool's bank level now, 2 m, with its top above every floor nearby, so the walk ends inside
    // the room, never below its lowest floor: in the pool, on its bed against that wall, from
    // where the walker walks out.
    [Theory]
    [InlineData("north-west from the brook's lip", 409f, 3f, 1451f)]
    [InlineData("north-west from the terrace", 407f, CaveTerrace, 1447f)]
    public void WatersideCaveWalkerWhoWalksTowardTheRockNorthOfTheSpringPoolStaysInTheRoom(string walk, float x, float y, float z)
    {
        var settings = SettingsFor(TestWorld);
        var path = new MovementPath(1, [new SimulationVector3(403f, 0f, 1455f)]);
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, x, y, z, 0f);
        var lowest = state.PositionY;
        for (uint tick = 1; tick <= 600; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            lowest = Math.Min(lowest, state.PositionY);
        }

        var end = $"The walk {walk} ended at ({state.PositionX}, {state.PositionY}, {state.PositionZ}), its lowest at {lowest}.";
        Assert.True(state.PositionX > 384f && state.PositionX < 428f && state.PositionZ > 1416f && state.PositionZ < 1454f, end);
        Assert.True(lowest > -0.05f, end);
        Assert.True(state.PositionX > 402f && state.PositionX < 406f && state.PositionZ > 1451f, end);
        AssertLandedIn(walk, state, "waterside-cave-spring-pool");
        AssertWalksOutOverTheFordsShoulder(walk, state.Position, true);
    }

    // The walker stands in the named body, as deep as its 1.65 m.
    private static void AssertLandedIn(string walk, PlayerMovementState landing, string bodyId)
    {
        Assert.True(
            WaterRules.TryGetDepth(DevelopmentWorld2.Value, landing.Position, new CollisionQueryBuffer(), out var depth, out var body),
            $"The walk {walk} ended dry at ({landing.PositionX}, {landing.PositionY}, {landing.PositionZ}).");
        Assert.Equal(bodyId, body);
        Assert.InRange(depth, 1.64f, 1.66f);
    }

    // From where a walker landed in the water, a route leads to the floor north of the ford and
    // arrives there dry: along the river's bed, below the bridge or not, and up the ford's west
    // shoulder.
    private static void AssertWalksOutOverTheFordsShoulder(string walk, SimulationVector3 start, bool belowTheBridge)
    {
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, $"the floor north of the ford after the walk {walk}", start, new SimulationVector3(409f, CaveFloor, 1443f));

        var passedBelow = false;
        var overTheShoulder = false;
        var final = FollowEveryTick(SettingsFor(TestWorld), start, plan, state =>
        {
            passedBelow |= state.PositionX > CaveBridgeWestX && state.PositionX < CaveBridgeEastX
                && state.PositionZ > CaveBridgeSouthZ && state.PositionZ < CaveBridgeNorthZ
                && state.PositionY < 0.5f;
            overTheShoulder |= state.PositionX > 404f && state.PositionX < CaveFordWestX
                && state.PositionZ > CaveFordSouthZ && state.PositionZ < CaveFordNorthZ
                && state.PositionY > 0.1f && state.PositionY < CaveSill;
        });

        Assert.Equal(belowTheBridge, passedBelow);
        Assert.True(overTheShoulder, $"The walk out after the walk {walk} did not climb the ford's west shoulder.");
        Assert.True(DistanceXz(final, 409f, 1443f) < 0.05f, $"The walk out after the walk {walk} ended at ({final.PositionX}, {final.PositionZ}).");
        Assert.InRange(final.PositionY, CaveFloor - 0.05f, CaveFloor + 0.05f);
        Assert.False(
            WaterRules.TryGetDepth(DevelopmentWorld2.Value, final.Position, new CollisionQueryBuffer(), out var depth),
            $"The walk out after the walk {walk} ended {depth} m deep in water.");
    }

    // Whether the walker stands on the bridge's deck, not in the river below it.
    private static bool OnTheBridge(PlayerMovementState state)
    {
        return state.PositionX > CaveBridgeWestX && state.PositionX < CaveBridgeEastX
            && state.PositionZ > CaveBridgeSouthZ && state.PositionZ < CaveBridgeNorthZ
            && state.PositionY > CaveBridgeDeck - 0.1f;
    }

    // Straight walks that cross water arrive: across the ford from the floor north of the river
    // to the floor south of it, from the east bank over the island's sill onto the island, and
    // down the beach into the lake's wading water, never deeper than the block depth.
    [Theory]
    [InlineData("across the ford", 409f, CaveFloor, 1443f, 409f, CaveFloor, 1429f)]
    [InlineData("over the island's sill", 425f, CaveFloor, 1423f, 412f, CaveFloor, 1423f)]
    [InlineData("down the beach", 399f, CaveFloor, 1423f, 404.5f, 0.875f, 1423f)]
    public void WatersideCaveWaterIsWalkedStraightAcrossItsSillsAndDownItsBeach(
        string walk,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        var (final, deepest, _) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(startX, startY, startZ), new SimulationVector3(x, y, z));

        Assert.True(DistanceXz(final, x, z) < 0.05f, $"The walk {walk} ended at ({final.PositionX}, {final.PositionZ}).");
        Assert.InRange(final.PositionY, y - 0.05f, y + 0.05f);
        Assert.InRange(deepest, WaterRules.WadeDepth, WaterRules.BlockDepth);
    }

    // A walker who starts on the river's bed below the spring pool, as one who fell in, plans
    // and walks out along the bed, below the bridge, to the ford, up its shoulder to the sill,
    // and onto the floor north of the river.
    [Fact]
    public void WatersideCaveWalkerOnTheRiverBedWalksOutOverTheFordsShoulder()
    {
        var start = new SimulationVector3(403f, 0f, 1445f);
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the floor north of the ford", start, new SimulationVector3(409f, CaveFloor, 1443f));

        var overTheShoulder = false;
        FollowEveryTick(SettingsFor(TestWorld), start, plan, state =>
        {
            overTheShoulder |= state.PositionX > 404f && state.PositionX < CaveFordWestX
                && state.PositionZ > CaveFordSouthZ && state.PositionZ < CaveFordNorthZ
                && state.PositionY > 0.1f && state.PositionY < CaveSill;
        });

        Assert.True(overTheShoulder, "The walk out did not climb the ford's west shoulder.");
    }

    // A straight walk from a dry floor toward deep water stops at the curb on the bank, the
    // walker's radius before the water's edge, and never stands in water: on both banks of the
    // river, also beside the bridge, from three sides of the lake, from the island toward the
    // lake, and from the terrace toward the spring pool 1.85 m below it.
    [Theory]
    [InlineData("the river's west bank, row 4", 399f, CaveFloor, 1445f, 403f, 1445f, 402f)]
    [InlineData("the river's west bank, row 6", 399f, CaveFloor, 1441f, 403f, 1441f, 402f)]
    [InlineData("the river's west bank, row 7", 399f, CaveFloor, 1439f, 403f, 1439f, 402f)]
    [InlineData("the river's east bank, row 4", 405.5f, CaveBridgeDeck, 1445f, 403f, 1445f, 404f)]
    [InlineData("the river's east bank, row 6", 407f, CaveFloor, 1441f, 403f, 1441f, 404f)]
    [InlineData("the spring pool's south bank", 405f, CaveBridgeDeck, 1445f, 405f, 1451f, 1448f)]
    [InlineData("the lake's north bank", 411f, CaveFloor, 1429f, 411f, 1421f, 1428f)]
    [InlineData("the lake's west bank", 401f, CaveFloor, 1427f, 415f, 1427f, 406f)]
    [InlineData("the lake's east bank", 425f, CaveFloor, 1427f, 415f, 1427f, 422f)]
    [InlineData("the island's north shore", 411f, CaveFloor, 1423f, 411f, 1431f, 1424f)]
    [InlineData("the terrace over the spring pool", 409f, CaveTerrace, 1449f, 403f, 1449f, 406f)]
    public void WatersideCaveBankStopsAWalkerAtItsCurb(string bank, float startX, float y, float startZ, float x, float z, float edge)
    {
        var (final, _, wetTicks) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(startX, y, startZ), new SimulationVector3(x, 0f, z));

        Assert.True(wetTicks == 0, $"The walk at {bank} stood in water for {wetTicks} ticks.");
        Assert.InRange(final.PositionY, y - 0.05f, y + 0.05f);
        var alongX = startX != x;
        var from = alongX ? startX : startZ;
        var reached = alongX ? final.PositionX : final.PositionZ;
        var gap = MathF.Sign(edge - from) * (edge - reached);
        Assert.True(
            gap > 0.3f && gap < 0.45f,
            $"The walk at {bank} ended {gap} m before the water's edge, at ({final.PositionX}, {final.PositionZ}).");
    }

    // A wader on a sill who turns toward the deep water beside it is stopped by the baked deep
    // water edge, where the water reaches the block depth: on the ford's sill east down its
    // shoulder toward the river, and on the island's sill north toward the lake, whose bed
    // drops 1 m at the sill's edge.
    [Theory]
    [InlineData("the ford's sill toward the river", 409f, 1437f, 415f, 1437f, 411.5f, 412.2f)]
    [InlineData("the island's sill toward the lake", 419f, 1423f, 419f, 1429f, 1423.5f, CaveIslandNorthZ)]
    public void WatersideCaveSillWaderIsStoppedByTheDeepWaterEdge(string wade, float startX, float startZ, float x, float z, float stopFrom, float stopTo)
    {
        var (final, deepest, _) = WalkStraight(SettingsFor(TestWorld), new SimulationVector3(startX, CaveSill, startZ), new SimulationVector3(x, 0f, z));

        Assert.InRange(deepest, WaterRules.WadeDepth, WaterRules.BlockDepth);
        var stop = startX != x ? final.PositionX : final.PositionZ;
        Assert.True(stop > stopFrom && stop < stopTo, $"The wade on {wade} stopped at ({final.PositionX}, {final.PositionZ}).");
    }

    // A straight walk toward the destination until it arrives or the motor blocks it, with the
    // deepest water it stood in and how many ticks it stood in water.
    private static (PlayerMovementState Final, float Deepest, int WetTicks) WalkStraight(
        MovementSimulationSettings settings,
        SimulationVector3 start,
        SimulationVector3 destination)
    {
        var path = new MovementPath(1, [destination]);
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var buffer = new CollisionQueryBuffer();
        var deepest = 0f;
        var wetTicks = 0;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (WaterRules.TryGetDepth(DevelopmentWorld2.Value, state.Position, buffer, out var depth))
            {
                deepest = MathF.Max(deepest, depth);
                wetTicks++;
            }
        }

        Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
        return (state, deepest, wetTicks);
    }
}
