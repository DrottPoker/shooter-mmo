using System.Text.Json;
using Mmorpg.GameSimulation;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Worlds;
using static Mmorpg.Shared.Tests.MovementRouteAssertions;

namespace Mmorpg.Shared.Tests;

// Content tests of the baked development Worlds: every test station behaves as its label
// says when walked with the shared route planner and movement simulation, every actor
// stands on ground the scene keeps clear, every resource node blocks movement, and the
// distances that the stress arena and the interest road rely on hold against the
// SimulationWorker configuration. The station coordinates match
// the Unity builders in src/Client/Assets/Editor/DevelopmentWorlds.
public sealed class DevelopmentWorldLayoutTests
{
    private const string StressArena = "development-world-1";
    private const string TestWorld = "development-world-2";
    private const string CellarEntryId = "keep-cellar-entry";
    private const string CellarStairId = "keep-cellar-stair";
    private const string CellarPlaceId = "keep-cellar-upper";
    private const string LowerCellarPlaceId = "keep-cellar-lower";
    private const string MineMouthId = "quarry-mine-mouth";
    private const string MineShaftId = "quarry-mine-shaft";
    private const string MinePlaceId = "quarry-mine";

    // The keep's cellar stair as DevelopmentWorld2Builder.Underground.cs places it from the
    // keep's model: the well of its six steps, which descend toward +Z from its head, the lowest
    // step's top, and the hole in the World's ground over the well, its curbs, its sill, and its
    // lining. The keep's partition between its hall and its east room stands on X -20.5, with
    // its doorway at Z 22 to 24.
    private const float KeepCellarWellWestX = -17.6f;
    private const float KeepCellarWellEastX = -15.6f;
    private const float KeepCellarWellSouthZ = 20.4f;
    private const float KeepCellarWellNorthZ = 23.4f;
    private const float KeepCellarLowestStep = -1.98f;
    private const float KeepCellarHoleWestX = -17.9f;
    private const float KeepCellarHoleEastX = -15.3f;
    private const float KeepCellarHoleSouthZ = 20.2f;
    private const float KeepCellarHoleNorthZ = 23.7f;
    private const float KeepPartitionX = -20.5f;

    // The cellars as their room maps in content/worlds/development-world-2/rooms lay them out: a
    // ring of rock cells, 2 m wide, around the room, so the inner faces of its walls lie
    // CellarRock inside the place; and in the room's north-west corner a stair up, one cell wide
    // and two long, whose top step, 2.5 m high, ends on the place's north edge.
    private const float CellarRock = 2f;
    private const float CellarStairWidth = 2f;
    private const float CellarStairLength = 4f;
    private const float CellarStairTop = 2.5f;

    // The mine's numbers as DevelopmentWorld2Builder.Mine.cs builds them: the top of the rock
    // stands MineWallHeight above the floor beside it, and the chasm lies across the upper
    // passage between the bridge's rims, its deck between its rails and its curbs on both rims.
    private const float MineWallHeight = 2.5f;
    private const float MineHallFloor = 4f;
    private const float MineDriftFloor = 2f;
    private const float MineUpperFloor = 9f;
    private const float MineChasmWestX = 403.25f;
    private const float MineChasmEastX = 409.25f;
    private const float MineChasmPassageZ = 1066f;
    private const float MinePassageWidth = 5f;
    private const float MineBridgeSouthZ = 1064.5f;
    private const float MineBridgeNorthZ = 1067.5f;
    private const float MineBridgeDeckTop = 9.05f;
    private const float MineRailThickness = 0.1f;
    private const float MineCurbWidth = 0.5f;

    // An aggressive Mob's spawn and patrol keep this far from every arrival of its place.
    private const float AggressiveArrivalDistance = 20f;

    private static readonly Lazy<ChunkedStaticCollisionWorld> DevelopmentWorld1 =
        new(() => LoadCheckedInWorld(StressArena));

    private static readonly Lazy<ChunkedStaticCollisionWorld> DevelopmentWorld2 =
        new(() => LoadCheckedInWorld(TestWorld));

    private static readonly Lazy<JsonElement> WorkerSettings = new(LoadWorkerSettings);

    public static TheoryData<string> CheckedInWorldIds => new(WorldActorTestData.CheckedInWorldIds());

    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void EveryActorAndPatrolPointStandsOnClearGroundInsideTheBounds(string worldId)
    {
        var manifest = LoadManifest(worldId);
        // The scene alone, because a resource node's own box stands where it is placed.
        var world = LoadSceneCollision(worldId);
        var runtime = WorldActorTestData.CompileWorld(worldId);
        var points = runtime.Spawns.SpawnInstances
            .Select(instance => (Name: instance.Id, Position: new SimulationVector3(instance.X, instance.Y, instance.Z)))
            .Concat(runtime.Spawns.PatrolPaths.SelectMany(path => path.Points.Select((point, index) =>
                (Name: path.Id + "#" + index, Position: new SimulationVector3(point.X, point.Y, point.Z)))))
            .Append((Name: "spawn", Position: new SimulationVector3(manifest.spawn.x, manifest.spawn.y, manifest.spawn.z)));

        foreach (var (name, position) in points)
        {
            Assert.InRange(position.X, manifest.bounds.minimumX + 1f, manifest.bounds.maximumX - 1f);
            Assert.InRange(position.Z, manifest.bounds.minimumZ + 1f, manifest.bounds.maximumZ - 1f);
            AssertStandsOnClearGround(world, name, position);
        }
    }

    // Both ends of every transition: of the keep's cellar stair, of the stair between the two
    // cellars, of the mine mouth, and of the mine's shaft. A character arrives on the floor on
    // clear ground, grounded at once, and in the place of its end.
    [Theory]
    [InlineData(CellarEntryId, 0)]
    [InlineData(CellarEntryId, 1)]
    [InlineData(CellarStairId, 0)]
    [InlineData(CellarStairId, 1)]
    [InlineData(MineMouthId, 0)]
    [InlineData(MineMouthId, 1)]
    [InlineData(MineShaftId, 0)]
    [InlineData(MineShaftId, 1)]
    public void TransitionArrivalsStandOnClearGround(string transitionId, int endIndex)
    {
        var manifest = LoadManifest(TestWorld);
        var end = Transition(manifest, transitionId).ends[endIndex];
        var arrival = new SimulationVector3(end.arrival.x, end.arrival.y, end.arrival.z);
        var name = $"the arrival of {transitionId} end {endIndex}";

        AssertStandsOnClearGround(LoadSceneCollision(TestWorld), name, arrival);
        var state = PlayerMovementSimulation.CreateInitialState(
            SettingsFor(TestWorld), DevelopmentWorld2.Value, arrival.X, arrival.Y, arrival.Z, end.arrival.yawDegrees);
        Assert.True(state.IsGrounded, $"{name} is not grounded.");
        Assert.Equal(arrival.Y, state.PositionY, 3);
        Assert.Equal(end.placeId, manifest.places[WorldPlaces.FindPlace(manifest, arrival.X, arrival.Z)].id);
    }

    // In each cellar from the arrival in front of its stair up to the lower of its top two steps,
    // the middle of the stair's volume across its width. The planner keeps its clearance from
    // the black panel behind the top step, so routes end on the step below it, where the body
    // already rests on the top step's edge. Each route ends inside the transition volume of its
    // end.
    [Theory]
    [InlineData("the top of the cellar stair from its foot", CellarEntryId, 1, 3f, 0f, 1011f, CellarStairTop, 1017.25f)]
    [InlineData("the top of the lower cellar's stair from its foot", CellarStairId, 1, 3f, 0f, 1229f, CellarStairTop, 1235.25f)]
    public void KeepCellarStairsAreReachedByWalking(
        string target,
        string transitionId,
        int endIndex,
        float startX,
        float startY,
        float startZ,
        float y,
        float z)
    {
        var manifest = LoadManifest(TestWorld);
        var volume = Transition(manifest, transitionId).ends[endIndex].volume;
        var destination = new SimulationVector3((volume.minimumX + volume.maximumX) * 0.5f, y, z);

        var (_, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), destination);

        AssertInTheVolume(manifest, transitionId, endIndex, final, target);
    }

    // From outside the keep's gate through its hall and the partition's doorway into the east
    // room, round the south end of the curb on the well's west side, and down the cellar stair to
    // its fifth step, the middle of its volume across its width. As in the upper cellar's
    // stairwell, the planner keeps its clearance from the far end, so the route ends on the step
    // above the lowest, which the volume covers too. The character goes down into the well only
    // at its head, past the curbs that close its sides and its far end.
    [Fact]
    public void KeepCellarStairIsReachedThroughTheKeep()
    {
        var manifest = LoadManifest(TestWorld);
        var settings = SettingsFor(TestWorld);
        var volume = Transition(manifest, CellarEntryId).ends[0].volume;
        var start = new SimulationVector3(-23f, 0f, 15f);
        var destination = new SimulationVector3((volume.minimumX + volume.maximumX) * 0.5f, -1.32f, KeepCellarWellNorthZ - 0.75f);

        var (plan, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the keep's cellar stair", start, destination);

        AssertInTheVolume(manifest, CellarEntryId, 0, final, "the keep's cellar stair");
        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var passedTheDoorway = false;
        var enteredTheWell = false;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (MathF.Abs(state.PositionX - KeepPartitionX) < 0.3f)
            {
                Assert.InRange(state.PositionZ, 22f, 24f);
                passedTheDoorway = true;
            }

            if (state.PositionY < -0.05f)
            {
                Assert.InRange(state.PositionX, KeepCellarWellWestX, KeepCellarWellEastX);
                Assert.InRange(state.PositionZ, KeepCellarWellSouthZ, KeepCellarWellNorthZ);
                if (!enteredTheWell)
                {
                    Assert.True(state.PositionZ < KeepCellarWellSouthZ + 0.6f, $"The route entered the well at z {state.PositionZ}, not at its head.");
                    Assert.True(passedTheDoorway, "The route entered the well before it passed the partition's doorway.");
                    enteredTheWell = true;
                }
            }
        }

        Assert.True(enteredTheWell, "The route never went down into the well.");
    }

    // Nobody falls into the keep's cellar stair: below every point of the World ground's hole
    // there is collision no lower than the lowest step, and around the well, on the curbs, the
    // sill, and the lining, no lower than the ground. The rays start just above the curbs, below
    // the keep's upper floor.
    [Fact]
    public void KeepCellarHoleIsFilledEverywhere()
    {
        var world = DevelopmentWorld2.Value;
        var buffer = new CollisionQueryBuffer();
        const float sample = 0.1f;
        const float edge = 0.001f;
        var columns = (int)MathF.Round((KeepCellarHoleEastX - KeepCellarHoleWestX) / sample);
        var rows = (int)MathF.Round((KeepCellarHoleNorthZ - KeepCellarHoleSouthZ) / sample);
        for (var column = 0; column <= columns; column++)
        {
            for (var row = 0; row <= rows; row++)
            {
                var x = KeepCellarHoleWestX + (column * sample);
                var z = KeepCellarHoleSouthZ + (row * sample);
                Assert.True(
                    CollisionRaycast.TryRaycast(
                        world,
                        new SimulationVector3(x, 0.6f, z),
                        new SimulationVector3(0f, -1f, 0f),
                        10f,
                        CollisionLayers.CharacterMovement,
                        buffer,
                        out var hit),
                    $"Nothing collides below ({x}, {z}) in the keep's cellar hole.");
                var inTheWell = x > KeepCellarWellWestX + edge && x < KeepCellarWellEastX - edge
                    && z > KeepCellarWellSouthZ + edge && z < KeepCellarWellNorthZ - edge;
                var besideTheWell = x < KeepCellarWellWestX - edge || x > KeepCellarWellEastX + edge
                    || z < KeepCellarWellSouthZ - edge || z > KeepCellarWellNorthZ + edge;
                Assert.True(hit.Point.Y >= KeepCellarLowestStep - 0.02f, $"The collision below ({x}, {z}) is at {hit.Point.Y}.");
                if (besideTheWell)
                {
                    Assert.True(hit.Point.Y >= -0.001f, $"The collision beside the well at ({x}, {z}) is at {hit.Point.Y}, below the ground.");
                }
                else if (inTheWell)
                {
                    Assert.True(hit.Point.Y < -0.3f, $"The well at ({x}, {z}) is filled up to {hit.Point.Y}.");
                }
            }
        }
    }

    // Nobody enters the keep's cellar stair from the side: a straight walk at the well from the
    // west stops at the curb along its west side, and one from the north at its far curb,
    // without falling.
    [Theory]
    [InlineData("the curb on the well's west side", -19.5f, 22f, -16.6f, 22f)]
    [InlineData("the curb at the well's far end", -16.6f, 25.5f, -16.6f, 22f)]
    public void KeepCellarStairIsNotEnteredFromTheSide(string stop, float startX, float startZ, float x, float z)
    {
        var settings = SettingsFor(TestWorld);

        var walked = AssertWalksUntilBlocked(settings, new SimulationVector3(startX, 0f, startZ), new SimulationVector3(x, -1f, z));

        Assert.True(walked.PositionY > -0.05f, $"The walk at {stop} fell to {walked.PositionY}.");
        Assert.True(
            walked.PositionX < KeepCellarWellWestX - 0.3f || walked.PositionZ > KeepCellarWellNorthZ + 0.3f,
            $"The walk at {stop} ended at ({walked.PositionX}, {walked.PositionZ}), over the well.");
    }

    // In the upper cellar from the arrival in front of its stair up through the partition's
    // gateway and down the stair down to its seventh step, the middle of its volume across its
    // width. The planner keeps its clearance from the well's south end, so the route ends on the
    // step above the lowest, where the body still rests on the edge of the sixth; the volume
    // covers both. The character goes down into the well only at its north end, past the curbs
    // and the black sides that close the others.
    [Fact]
    public void KeepCellarStairwellIsReachedThroughTheGateway()
    {
        var manifest = LoadManifest(TestWorld);
        var settings = SettingsFor(TestWorld);
        var end = Transition(manifest, CellarStairId).ends[0];
        var volume = end.volume;
        var start = new SimulationVector3(3f, 0f, 1011f);
        var destination = new SimulationVector3((volume.minimumX + volume.maximumX) * 0.5f, -1.875f, 1003.1f);

        var (plan, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the stairwell", start, destination);

        AssertInTheVolume(manifest, CellarStairId, 0, final, "the stairwell");
        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var passedTheGateway = false;
        var enteredTheWell = false;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (MathF.Abs(state.PositionX - 14f) < 0.3f)
            {
                Assert.InRange(state.PositionZ, 1008f, 1010f);
                passedTheGateway = true;
            }

            if (state.PositionY < -0.05f)
            {
                Assert.InRange(state.PositionX, volume.minimumX, volume.maximumX);
                Assert.InRange(state.PositionZ, volume.minimumZ, 1006f);
                if (!enteredTheWell)
                {
                    Assert.True(state.PositionZ > 1005.4f, $"The route entered the well at z {state.PositionZ}, not from the north.");
                    Assert.True(passedTheGateway, "The route entered the well before it passed the gateway.");
                    enteredTheWell = true;
                }
            }
        }

        Assert.True(enteredTheWell, "The route never went down into the well.");
    }

    // In the lower cellar from the arrival in front of its stair up past the pillars and up the
    // stair onto the raised part, north-west of the altar.
    [Fact]
    public void LowerCellarPlatformIsReachedUpItsSteps()
    {
        var (_, final) = AssertReached(
            TestWorld,
            DevelopmentWorld2.Value,
            "the lower cellar's raised part",
            new SimulationVector3(3f, 0f, 1229f),
            new SimulationVector3(19f, 1f, 1229f));

        Assert.Equal(1f, final.PositionY, 2);
    }

    // Beside its stair the raised part's edge is a 1 m ledge: a straight walk at it stops below
    // it, south and north of the stair.
    [Theory]
    [InlineData("south", 1223f)]
    [InlineData("north", 1231f)]
    public void LowerCellarLedgeIsNotClimbedBesideTheSteps(string side, float z)
    {
        var settings = SettingsFor(TestWorld);

        var walked = AssertWalksUntilBlocked(settings, new SimulationVector3(14.5f, 0f, z), new SimulationVector3(19f, 1f, z));

        Assert.True(walked.PositionY < 0.05f, $"The walk {side} of the steps climbed the ledge to {walked.PositionY}.");
        Assert.True(walked.PositionX < 16f, $"The walk {side} of the steps ended at x {walked.PositionX}, on the raised part.");
    }

    // Each cellar is closed: a route from its floor toward a point 5 m outside each wall ends
    // inside the room, toward the north wall on the top of the stair up. North of the lower cellar the World's bounds end, so that destination is
    // clamped to them, and the route still ends inside.
    [Theory]
    [InlineData(CellarPlaceId, "south", 10f, 1007f, 10f, 995f)]
    [InlineData(CellarPlaceId, "north", 10f, 1007f, 10f, 1023f)]
    [InlineData(CellarPlaceId, "west", 10f, 1007f, -5f, 1007f)]
    [InlineData(CellarPlaceId, "east", 10f, 1007f, 27f, 1007f)]
    [InlineData(LowerCellarPlaceId, "south", 10f, 1226f, 10f, 1215f)]
    [InlineData(LowerCellarPlaceId, "north", 10f, 1226f, 10f, 1241f)]
    [InlineData(LowerCellarPlaceId, "west", 10f, 1226f, -5f, 1226f)]
    [InlineData(LowerCellarPlaceId, "east", 10f, 1226f, 29f, 1226f)]
    public void KeepCellarIsClosed(string placeId, string side, float startX, float startZ, float x, float z)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, 0f, startZ);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, 0f, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Closest, $"The route out of the {side} wall ended as {plan.Status}.");
        var final = FollowToTheEnd(settings, start, plan);
        AssertOnTheCellarStairOrFloor(placeId, final, "the route toward the " + side + " wall");
    }

    // Nobody steps off the top of a cellar's stair up: black panels close it behind its top step
    // and above its cheeks along its four highest steps. A route from the top step to a cheek's
    // top, to the room's north wall beside the stair, or into the rock past the stair's end ends
    // on the stair or the floor, and a straight walk there stops at the panels. The targets are
    // given from the place's north edge, where the stair ends.
    [Theory]
    [InlineData(CellarPlaceId, "the west cheek's top", 1.8f, 2.5f, -1f)]
    [InlineData(CellarPlaceId, "the east cheek's top", 4.2f, 2.5f, -1f)]
    [InlineData(CellarPlaceId, "the north wall's top east of the stair", 6f, 2.5f, -3.8f)]
    [InlineData(CellarPlaceId, "the rock past the stair's end", 3f, 2.5f, 0.6f)]
    [InlineData(LowerCellarPlaceId, "the west cheek's top", 1.8f, 2.5f, -1f)]
    [InlineData(LowerCellarPlaceId, "the east cheek's top", 4.2f, 2.5f, -1f)]
    [InlineData(LowerCellarPlaceId, "the north wall's top east of the stair", 6f, 2.5f, -3.8f)]
    [InlineData(LowerCellarPlaceId, "the rock past the stair's end", 3f, 2.5f, 0.6f)]
    public void KeepCellarStairTopCannotBePassed(string placeId, string target, float x, float y, float fromNorth)
    {
        var settings = SettingsFor(TestWorld);
        var north = Place(placeId).maximumZ;
        var z = north + fromNorth;
        var start = new SimulationVector3(3f, CellarStairTop, north - 0.25f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, y, z));

        Assert.True(plan.Status != MovementPathPlanStatus.Reached, $"The route to {target} ended as {plan.Status}.");
        var planned = FollowToTheEnd(settings, start, plan);
        AssertOnTheCellarStairOrFloor(placeId, planned, "the route to " + target);

        // Straight on 3 m past the wall top, so the walk is blocked well before its end.
        var deltaX = x - start.X;
        var deltaZ = z - start.Z;
        var length = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
        var beyond = new SimulationVector3(x + (deltaX / length * 3f), y, z + (deltaZ / length * 3f));
        var walked = AssertWalksUntilBlocked(settings, start, beyond);
        AssertOnTheCellarStairOrFloor(placeId, walked, "the walk to " + target);
    }

    // Every opening of the mine is walked into: the mine mouth from the quarry's floor, the
    // shaft's top from the open ground north of it, the entry's frame inside the mine from its
    // arrival, and the shaft's foot from the far side of the bridge. Each route ends on the
    // middle of its end's volume.
    [Theory]
    [InlineData("the mine mouth from the quarry", MineMouthId, 0, 104f, 0f, -92f, 0f)]
    [InlineData("the shaft's top from the open ground", MineShaftId, 1, 165f, 0f, -155f, 0f)]
    [InlineData("the entry's frame from the mine's arrival", MineMouthId, 1, 312f, 4f, 1064f, 4f)]
    [InlineData("the shaft's foot from the bridge", MineShaftId, 0, 414f, 9f, 1066f, 7f)]
    public void QuarryMineOpeningsAreReachedByWalking(
        string target,
        string transitionId,
        int endIndex,
        float startX,
        float startY,
        float startZ,
        float y)
    {
        var manifest = LoadManifest(TestWorld);
        var volume = Transition(manifest, transitionId).ends[endIndex].volume;
        var destination = new SimulationVector3(
            (volume.minimumX + volume.maximumX) * 0.5f,
            y,
            (volume.minimumZ + volume.maximumZ) * 0.5f);

        var (_, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), destination);

        AssertInTheVolume(manifest, transitionId, endIndex, final, target);
    }

    // The parts of the mine, walked to one after the other: from the arrival through the lit
    // passage into the hall, up the ramp onto the ledge, up the 5 m climb of the dark passage to
    // the hairpin, round the hairpin and over the bridge, and down into the side drift's room
    // between its Iron Veins.
    [Theory]
    [InlineData("the hall from the arrival", 308.15f, 4f, 1064f, 337f, 4f, 1042.5f)]
    [InlineData("the ledge up the ramp", 337f, 4f, 1042.5f, 340f, 6.5f, 1053.75f)]
    [InlineData("the hairpin up the climb", 337f, 4f, 1042.5f, 380f, 9f, 1078f)]
    [InlineData("the far side of the chasm over the bridge", 380f, 9f, 1078f, 414f, 9f, 1066f)]
    [InlineData("the side drift's room", 337f, 4f, 1042.5f, 374f, 2f, 1012.5f)]
    public void QuarryMinePartsAreReachedByWalking(
        string target,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        var (_, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), new(x, y, z));

        AssertInsideTheMine(final, target);
    }

    // The way over the chasm is the bridge's deck: wherever the route is above the chasm, the
    // character walks on the deck between its rails.
    [Fact]
    public void QuarryMineChasmIsCrossedOnTheBridge()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(380f, MineUpperFloor, 1078f);
        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(414f, MineUpperFloor, 1066f));
        Assert.Equal(MovementPathPlanStatus.Reached, plan.Status);

        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var crossed = false;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (state.PositionX > MineChasmWestX && state.PositionX < MineChasmEastX)
            {
                Assert.InRange(state.PositionZ, MineBridgeSouthZ + MineRailThickness, MineBridgeNorthZ - MineRailThickness);
                Assert.InRange(state.PositionY, MineBridgeDeckTop - 0.05f, MineBridgeDeckTop + 0.05f);
                crossed = true;
            }
        }

        Assert.True(crossed, "The route never crossed the chasm.");
        Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
    }

    // A straight walk at the chasm beside the bridge stops at the curb on its rim, south and
    // north of the deck, and a walk off the deck's side stops at its rail; nobody falls.
    [Theory]
    [InlineData("the curb south of the bridge", 399f, 1064f, 412f, 1064f)]
    [InlineData("the curb north of the bridge", 399f, 1068f, 412f, 1068f)]
    [InlineData("the curb south of the bridge from the east", 413f, 1064f, 400f, 1064f)]
    [InlineData("the bridge's south rail", 406.25f, 1066f, 406.25f, 1061f)]
    [InlineData("the bridge's north rail", 406.25f, 1066f, 406.25f, 1071f)]
    public void QuarryMineChasmIsNotWalkedInto(string stop, float startX, float startZ, float x, float z)
    {
        var settings = SettingsFor(TestWorld);
        var startY = startX > MineChasmWestX && startX < MineChasmEastX ? MineBridgeDeckTop : MineUpperFloor;

        var walked = AssertWalksUntilBlocked(
            settings,
            new SimulationVector3(startX, startY, startZ),
            new SimulationVector3(x, MineUpperFloor, z));

        Assert.True(walked.PositionY > MineUpperFloor - 0.05f, $"The walk at {stop} fell to {walked.PositionY}.");
        if (walked.PositionX > MineChasmWestX - 0.25f && walked.PositionX < MineChasmEastX + 0.25f)
        {
            Assert.InRange(walked.PositionZ, MineBridgeSouthZ, MineBridgeNorthZ);
        }
    }

    // The chasm, a rule of underground terrain rooms: it is at least 14 m deep, a curb higher
    // than a step lines both of its rims across the passage wherever the bridge's deck does
    // not, and the deck has a rail as high along both sides.
    [Fact]
    public void QuarryMineChasmIsLinedByCurbsAndItsBridgeByRails()
    {
        var world = DevelopmentWorld2.Value;
        var half = MinePassageWidth * 0.5f;
        foreach (var rim in new[] { MineChasmWestX - 0.25f - (MineCurbWidth * 0.5f), MineChasmEastX + 0.25f + (MineCurbWidth * 0.5f) })
        {
            for (var z = MineChasmPassageZ - half - 0.75f; z <= MineChasmPassageZ + half + 0.75f; z += 0.25f)
            {
                var ground = GroundBelow(world, rim, z).Y;
                if (z > MineBridgeSouthZ + MineRailThickness && z < MineBridgeNorthZ - MineRailThickness)
                {
                    Assert.True(MathF.Abs(ground - MineBridgeDeckTop) < 0.01f, $"The deck at ({rim}, {z}) is at {ground}.");
                }
                else
                {
                    Assert.True(ground > MineUpperFloor + CharacterCollisionSettings.Default.StepHeight, $"The rim at ({rim}, {z}) is only {ground - MineUpperFloor} m high.");
                }
            }
        }

        for (var x = MineChasmWestX - 0.25f; x <= MineChasmEastX + 0.25f; x += 0.25f)
        {
            foreach (var rail in new[] { MineBridgeSouthZ + (MineRailThickness * 0.5f), MineBridgeNorthZ - (MineRailThickness * 0.5f) })
            {
                var ground = GroundBelow(world, x, rail).Y;
                Assert.True(ground > MineBridgeDeckTop + CharacterCollisionSettings.Default.StepHeight, $"The rail at ({x}, {rail}) is only {ground - MineBridgeDeckTop} m high.");
            }

            if (x > MineChasmWestX + 0.25f && x < MineChasmEastX - 0.25f)
            {
                foreach (var z in new[] { MineChasmPassageZ - half + 0.25f, MineChasmPassageZ + half - 0.25f })
                {
                    Assert.True(GroundBelow(world, x, z).Y <= MineUpperFloor - 14f, $"The chasm at ({x}, {z}) is not 14 m deep.");
                }
            }
        }
    }

    // The top of the rock is never reached. It is a hole in the terrain, so no ground lies
    // under any of these targets, and each route ends as the closest point the character can
    // stand on: from the hall's floor toward the rock south of the hall and from the drift's
    // room toward the rock of the place's closed rim on the floor below, and from the ledge
    // toward the rock beside the hall's west wall, which stood level with the ledge, on the
    // ledge itself. Each end stands on ground of the baked collision.
    [Theory]
    [InlineData("the rock south of the hall", 337f, 4f, 1042.5f, 337f, 6.5f, 1031f, 4f)]
    [InlineData("the rock west of the ledge", 340f, 6.5f, 1053.75f, 331f, 6.5f, 1049.5f, 6.5f)]
    [InlineData("the rock above the drift's room", 374f, 2f, 1012.5f, 374f, 4.5f, 1003f, 2f)]
    public void QuarryMineRockTopIsNotReached(
        string target,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z,
        float floor)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, startY, startZ);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, y, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Closest, $"The route to {target} ended as {plan.Status}.");
        var final = FollowToTheEnd(settings, start, plan);
        Assert.InRange(final.PositionY, floor - 0.05f, floor + 0.15f);
        AssertInsideTheMine(final, "the route to " + target);

        // With the rock's top open nothing stands over the mine's floor, so the highest ground
        // below the end is the ground it stands on.
        var ground = GroundBelow(DevelopmentWorld2.Value, final.PositionX, final.PositionZ);
        Assert.True(
            MathF.Abs(ground.Y - final.PositionY) <= CharacterCollisionSettings.Default.StepHeight,
            $"The route to {target} ended at {final.PositionY} over ground at {ground.Y}.");
    }

    // The mine is closed: a route from its floor toward a point 5 m outside each edge of its
    // place ends inside it. East of the mine the World's bounds end, so that destination is
    // clamped to them, and the route still ends inside.
    [Theory]
    [InlineData("west", 308.15f, 4f, 1064f, 295f, 1064f)]
    [InlineData("south", 374f, 2f, 1012.5f, 374f, 995f)]
    [InlineData("north", 415f, 7f, 1117.85f, 415f, 1133f)]
    [InlineData("east", 415f, 7f, 1117.85f, 433f, 1117.85f)]
    public void QuarryMineIsClosed(string side, float startX, float startY, float startZ, float x, float z)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, startY, startZ);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, startY, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Closest, $"The route out of the {side} edge ended as {plan.Status}.");
        var final = FollowToTheEnd(settings, start, plan);
        Assert.InRange(final.PositionY, startY - 0.05f, startY + 0.15f);
        AssertInsideTheMine(final, "the route toward the " + side + " edge");
    }

    // A steep edge inside an underground terrain room is at most the rock's height above the
    // floor: on the mine's terrain, every 0.5 m cell that a character reaches from an arrival
    // in steps no higher than a step lies at most MineWallHeight above or below each neighbor,
    // apart from the chasm, which its curbs line. The top of the rock is a hole in the terrain,
    // which the place's closed outer 3 m always are, and no reached cell is a hole or lies
    // beside one, so nobody walks into a hole.
    [Fact]
    public void QuarryMineSteepEdgesAreAtMostTheWallHeight()
    {
        var world = DevelopmentWorld2.Value;
        var place = Place(MinePlaceId);
        const float cell = 0.5f;
        const float closedRim = 3f;
        var cells = (int)MathF.Round((place.maximumX - place.minimumX) / cell);
        var rimCells = (int)MathF.Round(closedRim / cell);
        var heights = new float[cells, cells];
        var holes = new bool[cells, cells];
        for (var row = 0; row < cells; row++)
        {
            for (var column = 0; column < cells; column++)
            {
                var x = place.minimumX + ((column + 0.5f) * cell);
                var z = place.minimumZ + ((row + 0.5f) * cell);
                holes[column, row] = !CollisionRaycast.TryRaycast(
                    world,
                    new SimulationVector3(x, 50f, z),
                    new SimulationVector3(0f, -1f, 0f),
                    100f,
                    CollisionLayers.Terrain,
                    new CollisionQueryBuffer(),
                    out var hit);
                heights[column, row] = holes[column, row] ? float.NaN : hit.Point.Y;
                var onTheRim = column < rimCells || row < rimCells || column >= cells - rimCells || row >= cells - rimCells;
                Assert.True(!onTheRim || holes[column, row], $"The rock's top on the closed rim at ({x}, {z}) is not a hole.");
            }
        }

        var manifest = LoadManifest(TestWorld);
        var reached = new bool[cells, cells];
        var queue = new Queue<(int Column, int Row)>();
        foreach (var end in manifest.transitions.SelectMany(transition => transition.ends).Where(end => end.placeId == MinePlaceId))
        {
            var column = (int)((end.arrival.x - place.minimumX) / cell);
            var row = (int)((end.arrival.z - place.minimumZ) / cell);
            Assert.False(holes[column, row], $"The arrival at ({end.arrival.x}, {end.arrival.z}) lies in a hole.");
            reached[column, row] = true;
            queue.Enqueue((column, row));
        }

        var neighbors = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        var count = 0;
        while (queue.Count > 0)
        {
            var (column, row) = queue.Dequeue();
            count++;
            var height = heights[column, row];
            foreach (var (stepColumn, stepRow) in neighbors)
            {
                var nextColumn = column + stepColumn;
                var nextRow = row + stepRow;
                if (nextColumn < 0 || nextRow < 0 || nextColumn >= cells || nextRow >= cells)
                {
                    continue;
                }

                Assert.False(
                    holes[nextColumn, nextRow],
                    $"The reached cell ({column}, {row}) at {height} lies beside the hole ({nextColumn}, {nextRow}).");
                var next = heights[nextColumn, nextRow];
                if (!InTheChasm(place, column, row, cell) && !InTheChasm(place, nextColumn, nextRow, cell))
                {
                    Assert.True(
                        MathF.Abs(next - height) <= MineWallHeight + 0.05f,
                        $"The edge between ({column}, {row}) at {height} and ({nextColumn}, {nextRow}) at {next} is too high.");
                }

                if (!reached[nextColumn, nextRow] && MathF.Abs(next - height) <= CharacterCollisionSettings.Default.StepHeight)
                {
                    reached[nextColumn, nextRow] = true;
                    queue.Enqueue((nextColumn, nextRow));
                }
            }
        }

        // The hall, the ledge, the climb's top, the drift's room, and the shaft's room are all
        // part of the reached floor.
        foreach (var (x, z) in new[] { (337f, 1042.5f), (340f, 1053.75f), (380f, 1078f), (374f, 1012.5f), (415f, 1115f) })
        {
            Assert.True(
                reached[(int)((x - place.minimumX) / cell), (int)((z - place.minimumZ) / cell)],
                $"The floor at ({x}, {z}) was not reached; {count} cells were.");
        }
    }

    // A cell of the mine's grid in the chasm or on its rims, where the curbs line the drop.
    private static bool InTheChasm(WorldBoundsDocument place, int column, int row, float cell)
    {
        var x = place.minimumX + ((column + 0.5f) * cell);
        var z = place.minimumZ + ((row + 0.5f) * cell);
        var half = MinePassageWidth * 0.5f;
        return x > MineChasmWestX - 0.5f && x < MineChasmEastX + 0.5f
            && z > MineChasmPassageZ - half - 1f && z < MineChasmPassageZ + half + 1f;
    }

    // Inside the mine, off the top of its rock, which covers its outer 3 m.
    private static void AssertInsideTheMine(PlayerMovementState state, string what)
    {
        var place = Place(MinePlaceId);
        Assert.InRange(state.PositionX, place.minimumX + 3f, place.maximumX - 3f);
        Assert.InRange(state.PositionZ, place.minimumZ + 3f, place.maximumZ - 3f);
        Assert.True(state.PositionY < 10f, $"{what} ended at height {state.PositionY}, on the rock.");
    }

    // Every actor in the mine stands on a flat patch of floor at the height that the builder
    // states for its part, 1.5 m around it: the Feral Wolves on the hall's floor and the Iron
    // Veins on the drift's.
    [Fact]
    public void QuarryMineActorsStandOnFlatFloor()
    {
        var manifest = LoadManifest(TestWorld);
        var world = LoadSceneCollision(TestWorld);
        var runtime = WorldActorTestData.CompileWorld(TestWorld);
        var actors = runtime.Spawns.SpawnInstances
            .Where(instance => manifest.places[WorldPlaces.FindPlace(manifest, instance.X, instance.Z)].id == MinePlaceId)
            .ToArray();
        Assert.Equal(8, actors.Length);
        foreach (var actor in actors)
        {
            var floor = actor.ActorId == "mob.feral_wolf" ? MineHallFloor : MineDriftFloor;
            Assert.True(actor.Y == floor, $"{actor.Id} stands at {actor.Y}, not on the floor at {floor}.");
            for (var x = -1.5f; x <= 1.5f; x += 0.25f)
            {
                for (var z = -1.5f; z <= 1.5f; z += 0.25f)
                {
                    var ground = GroundBelow(world, actor.X + x, actor.Z + z).Y;
                    Assert.True(MathF.Abs(ground - floor) < 0.02f, $"{actor.Id}'s ground at ({actor.X + x}, {actor.Z + z}) is at {ground}.");
                }
            }
        }
    }

    // Every spawn point and patrol point of an aggressive Mob lies at least 20 m from every
    // arrival in its place, so nobody arrives into a fight.
    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void AggressiveMobsStandAwayFromEveryArrivalOfTheirPlace(string worldId)
    {
        var manifest = LoadManifest(worldId);
        var runtime = WorldActorTestData.CompileWorld(worldId);
        var aggressive = runtime.Catalog.Actors
            .Where(actor => runtime.Catalog.BrainProfiles.Any(brain =>
                brain.Id == actor.BrainProfileId && brain.Aggression == WorldActorAggressionIds.Aggressive))
            .Select(actor => actor.Id)
            .ToHashSet();
        var arrivals = manifest.transitions.SelectMany(transition => transition.ends).ToArray();
        foreach (var instance in runtime.Spawns.SpawnInstances.Where(instance => aggressive.Contains(instance.ActorId)))
        {
            var points = new List<(float X, float Z)> { (instance.X, instance.Z) };
            var patrol = runtime.Spawns.PatrolPaths.SingleOrDefault(path => path.Id == instance.PatrolPathId);
            if (patrol != null)
            {
                points.AddRange(patrol.Points.Select(point => (point.X, point.Z)));
            }

            var place = manifest.places[WorldPlaces.FindPlace(manifest, instance.X, instance.Z)].id;
            foreach (var end in arrivals.Where(end => end.placeId == place))
            {
                foreach (var (x, z) in points)
                {
                    var distance = MathF.Sqrt(MathF.Pow(end.arrival.x - x, 2f) + MathF.Pow(end.arrival.z - z, 2f));
                    Assert.True(
                        distance >= AggressiveArrivalDistance,
                        $"{instance.Id} at ({x}, {z}) is only {distance} m from the arrival at ({end.arrival.x}, {end.arrival.z}).");
                }
            }
        }
    }

    // The compiled collision holds one box per resource node, on the movement layer only, so
    // characters walk around a node while sight and arrows pass it.
    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void EveryResourceNodeBlocksMovementButNotSight(string worldId)
    {
        var world = LoadCheckedInWorld(worldId);
        var runtime = WorldActorTestData.CompileWorld(worldId);
        var boxes = WorldActorCollision.Boxes(runtime.Catalog, runtime.Spawns);

        Assert.NotEmpty(boxes);
        foreach (var box in boxes)
        {
            var center = new CollisionAabb(
                new SimulationVector3(box.CenterX - 0.01f, box.CenterY - 0.01f, box.CenterZ - 0.01f),
                new SimulationVector3(box.CenterX + 0.01f, box.CenterY + 0.01f, box.CenterZ + 0.01f));
            var movement = new CollisionQueryBuffer();
            world.QueryShapes(center, CollisionLayers.CharacterMovement, movement);
            var shape = Assert.Single(movement.Shapes);
            Assert.Equal(box.CenterX - box.HalfExtentX, shape.Bounds.Minimum.X, 0.001f);
            Assert.Equal(box.CenterZ + box.HalfExtentZ, shape.Bounds.Maximum.Z, 0.001f);
            Assert.Equal(box.CenterY + box.HalfExtentY, shape.Bounds.Maximum.Y, 0.001f);

            var combat = new CollisionQueryBuffer();
            world.QueryShapes(center, CollisionLayers.CombatQueries, combat);
            Assert.True(combat.Shapes.Count == 0, box.SourcePath + " blocks sight.");
        }
    }

    // The north oak of the grove stands at (38, -80): walking straight through it stops at
    // its trunk, and a planned route walks around it.
    [Fact]
    public void ACharacterWalksAroundAnOakTreeNotThroughIt()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(38f, 0f, -84f);
        var destination = new SimulationVector3(38f, 0f, -76f);

        var straight = new MovementPath(1, [destination]);
        var state = PlayerMovementSimulation.CreateInitialState(
            settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        for (uint tick = 1; tick <= 300; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                new PlayerMovementInput(tick, tick, straight),
                settings,
                PlayerCarryState.Default,
                DevelopmentWorld2.Value);
        }

        Assert.True(state.PositionZ < -80.5f, $"The character walked into the oak to z {state.PositionZ}.");

        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, "past the north oak", start, destination);
        Assert.True(
            PathLength(start, plan) > 8.2f,
            $"The route past the oak is only {PathLength(start, plan)} m, as if through its trunk.");
    }

    [Fact]
    public void StressArenaKeepsEveryPointInsideOneInterestRadius()
    {
        var bounds = LoadManifest(StressArena).bounds;
        var diagonal = MathF.Sqrt(
            MathF.Pow(bounds.maximumX - bounds.minimumX, 2f)
            + MathF.Pow(bounds.maximumZ - bounds.minimumZ, 2f));

        Assert.True(diagonal < InterestEnterRadius(), $"The arena diagonal of {diagonal} m leaves the interest radius.");
    }

    // StackStressGenerator walks a square of two seconds of walking per side from the spawn
    // without route planning, so its straight legs must be free.
    [Fact]
    public void StressBotSquareFromTheSpawnIsFree()
    {
        var spawn = LoadManifest(StressArena).spawn;
        var leg = WalkSpeed() * 2f;
        var settings = SettingsFor(StressArena);
        var start = new SimulationVector3(spawn.x, spawn.y, spawn.z);
        var corners = new[]
        {
            new SimulationVector3(spawn.x, spawn.y, spawn.z + leg),
            new SimulationVector3(spawn.x + leg, spawn.y, spawn.z + leg),
            new SimulationVector3(spawn.x + leg, spawn.y, spawn.z),
            start
        };

        foreach (var corner in corners)
        {
            var final = AssertFollowsToTheEnd(DevelopmentWorld1.Value, settings, start, [corner]);
            start = new SimulationVector3(final.PositionX, final.PositionY, final.PositionZ);
        }
    }

    [Theory]
    [InlineData("Mira", 0f, 0f, 23f)]
    [InlineData("the Iron Veins", 18.5f, 0f, -2f)]
    [InlineData("inside the wolf pen", -24f, 0f, 0f)]
    [InlineData("the platform", 10f, 1f, -24f)]
    [InlineData("the foot of the platform stairs", 10f, 0f, -30f)]
    public void StressArenaHotspotsAreReachableFromTheSpawn(string target, float x, float y, float z)
    {
        var spawn = LoadManifest(StressArena).spawn;

        AssertReached(StressArena, DevelopmentWorld1.Value, target, new(spawn.x, spawn.y, spawn.z), new(x, y, z));
    }

    [Fact]
    public void TownRoutesAroundTheServiceHall()
    {
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, "north of the hall", new(0f, 0f, 8f), new(0f, 0f, 26f));

        Assert.True(plan.Waypoints.Count >= 3);
    }

    [Fact]
    public void TownHallRoofEndsOnOpenGroundBesideTheHall()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(0f, 0f, -12f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(0f, 6.5f, 16f));

        Assert.Equal(MovementPathPlanStatus.Closest, plan.Status);
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        Assert.Equal(0f, final.PositionY, 3);
        Assert.True(IsOpenAbove(DevelopmentWorld2.Value, final, 6.5f));
        Assert.InRange(DistanceXz(final, 0f, 16f), 4f, 7f);
    }

    [Theory]
    [InlineData("under the arcade roof", 22f, 10f, 22f, 22f)]
    [InlineData("into the house through its door", -22f, -10f, -22f, -22f)]
    public void TownRoofsCanBeWalkedUnder(string target, float startX, float startZ, float x, float z)
    {
        var (_, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, 0f, startZ), new(x, 0f, z));

        Assert.False(IsOpenAbove(DevelopmentWorld2.Value, final, 10f), $"No roof above {target}.");
    }

    // The test house, turned so its door faces the plaza to the west: in through the door, up
    // the stairs along its far wall to the upper floor and back down, and through the
    // partition's doorway into the far room.
    [Theory]
    [InlineData("the test house's upper floor", 13f, 0f, -10f, 20f, 3.3f, -13.5f)]
    [InlineData("the test house's far room", 13f, 0f, -10f, 24.5f, 0f, -9.5f)]
    [InlineData("the plaza from the test house's upper floor", 20f, 3.3f, -13.5f, 13f, 0f, -10f)]
    public void TestHouseIsWalkedThroughAndUpItsStairs(
        string target,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), new(x, y, z));
    }

    // Like the service hall's roof, the test house roof is out of reach, and its upper floor
    // lies under the roof, so the walk ends on open ground beside the house.
    [Fact]
    public void TestHouseRoofEndsOnOpenGroundBesideTheHouse()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(13f, 0f, -10f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(22f, 7f, -11.5f));

        Assert.Equal(MovementPathPlanStatus.Closest, plan.Status);
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        Assert.Equal(0f, final.PositionY, 3);
        Assert.True(IsOpenAbove(DevelopmentWorld2.Value, final, 7.5f));
        Assert.InRange(DistanceXz(final, 22f, -11.5f), 4f, 8f);
    }

    // The pilot keep, the building from Blender, whose model's origin stands at (-22, 0, 23)
    // turned 180 degrees, so its gate, the north side of the model, faces the town square: in
    // through the gate into the hall, up the straight stairs to their landing and on past the
    // railing's end to the middle of the upper floor at 3.6 m and through the angled
    // partition's door into the chamber, through the tower door on the upper floor, up the
    // curved stairs to the tower's top room at 7.2 m, all of it from outside the gate, across
    // the top room under the keep's roof, whose collider ends at the tower, and in through the
    // postern in the angled wall to the west room. The west room's destination is a point in
    // the open room, 1.5 m north of the cellar stair's far curb and clear of the chest.
    [Theory]
    [InlineData("the keep's hall through its gate", -23f, 0f, 15f, -23f, 0f, 21f)]
    [InlineData("the keep's stair landing up its straight stairs", -23f, 0f, 21f, -27.75f, 3.6f, 26.75f)]
    [InlineData("the middle of the keep's upper floor up its straight stairs", -23f, 0f, 21f, -23.75f, 3.6f, 22.25f)]
    [InlineData("the keep's chamber through its door", -23.75f, 3.6f, 22.25f, -16.75f, 3.6f, 20.75f)]
    [InlineData("the keep's tower through its door", -24.5f, 3.6f, 22.5f, -27.5f, 3.6f, 19.5f)]
    [InlineData("the keep's top room up its curved stairs", -24.5f, 3.6f, 22.5f, -27.75f, 7.2f, 16.25f)]
    [InlineData("the keep's top room from outside its gate", -23f, 0f, 15f, -27.75f, 7.2f, 16.25f)]
    [InlineData("across the keep's top room beside the roof", -27.75f, 7.2f, 16.25f, -27.25f, 7.2f, 19.25f)]
    [InlineData("the keep's west room through its postern", -15f, 0f, 28f, -18.5f, 0f, 25.2f)]
    public void PilotKeepIsWalkedThroughAndUpBothStairs(
        string target,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), new(x, y, z));
    }

    [Theory]
    [InlineData(-20f, 0.15f, true)]
    [InlineData(-12f, 0.25f, true)]
    [InlineData(-4f, 0.34f, true)]
    [InlineData(4f, 0.36f, false)]
    [InlineData(12f, 0.5f, false)]
    public void StepPadsFollowTheStepHeightLimit(float x, float rise, bool passable)
    {
        AssertStation(new(x, 0f, 73f), new(x, rise, 78f), passable, "step " + rise);
    }

    [Theory]
    [InlineData(-20f, 20f, true)]
    [InlineData(-12f, 35f, true)]
    [InlineData(-4f, 42f, true)]
    [InlineData(4f, 48f, false)]
    [InlineData(12f, 60f, false)]
    public void SlopePadsFollowTheSlopeLimit(float x, float degrees, bool passable)
    {
        AssertStation(new(x, 0f, 86f), new(x, 2f, 98f), passable, "slope " + degrees);
    }

    [Theory]
    [InlineData(4.25f, 1.5f, true)]
    [InlineData(12.25f, 1f, true)]
    [InlineData(20.25f, 0.6f, false)]
    public void GapsFollowTheBodyWidth(float x, float width, bool passable)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(x, 0f, 109f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, 0f, 116f));

        Assert.True(plan.Status == MovementPathPlanStatus.Reached, $"The {width} m gap plan ended as {plan.Status}.");
        AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        var length = PathLength(start, plan);
        if (passable)
        {
            Assert.True(length < 9f, $"The route through the {width} m gap is {length} m long.");
        }
        else
        {
            Assert.True(length > 12f, $"The route went through the {width} m gap.");
        }
    }

    [Theory]
    [InlineData("the stairs platform", -32f, 0f, 104f, -32f, 3f, 116f)]
    [InlineData("the west platform by its ramp", -20f, 0f, 108f, -20f, 4f, 140f)]
    [InlineData("the east platform by its stairs", 20f, 0f, 122f, 20f, 4f, 140f)]
    [InlineData("across the bridge", -20f, 4f, 140f, 20f, 4f, 140f)]
    [InlineData("under the bridge", 0f, 0f, 133f, 0f, 0f, 147f)]
    [InlineData("through the maze", -55f, 0f, 79f, -55f, 0f, 91f)]
    [InlineData("through the low corridor", 44f, 0f, 78f, 44f, 0f, 94f)]
    [InlineData("through the narrow alley", 41f, 0f, 98f, 41f, 0f, 118f)]
    [InlineData("into the arena", 74f, 0f, 0f, 100f, 0f, 0f)]
    public void MovementCourseAndArenaAreReachableByWalking(
        string target,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, target, new(startX, startY, startZ), new(x, y, z));

        if (target == "through the maze")
        {
            Assert.True(plan.Waypoints.Count >= 4, "The maze route did not wind through its lanes.");
        }
    }

    // Routes never step off a ledge higher than the ground snap distance, so the way down
    // from the 3 m platform is back down its stairs; only walking straight off falls.
    [Fact]
    public void StairsPlatformLedgeIsLeftByTheStairsAndFallsWhenWalkedOff()
    {
        var settings = SettingsFor(TestWorld);
        var top = new SimulationVector3(-32f, 3f, 118f);
        var below = new SimulationVector3(-32f, 0f, 123f);

        var (plan, _) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the ground below the ledge", top, below);
        Assert.True(PathLength(top, plan) > 15f, "The route stepped off the ledge.");

        var fallen = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, top, [below]);
        Assert.Equal(0f, fallen.PositionY, 2);
    }

    // The highlands terrain: a hill, the peak by its east face from the east and from the
    // southeast around the south cliff, through the tunnel below the peak, and down the
    // peak's west face onto the terrain above the tunnel.
    [Theory]
    [InlineData("hilltop", 1, 104f, 0f, 64f, 126f, 4.02f, 98f)]
    [InlineData("peak from the east", 1, 156f, 0f, 152f, 118f, 20.02f, 152f)]
    [InlineData("peak from the southeast", 2, 150f, 0f, 124f, 118f, 20.02f, 152f)]
    [InlineData("through the tunnel", 1, 110f, 0f, 128f, 110f, 0.02f, 176f)]
    [InlineData("above the tunnel", 1, 118f, 20.02f, 152f, 111f, 15.82f, 152f)]
    public void HighlandsAreReachableByWalking(
        string target,
        int minimumWaypoints,
        float startX,
        float startY,
        float startZ,
        float x,
        float y,
        float z)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, startY, startZ);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, y, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Reached, $"The {target} plan ended as {plan.Status}.");
        Assert.False(plan.IsTruncated);
        Assert.True(plan.Waypoints.Count >= minimumWaypoints, $"The {target} route did not bend around the cliff.");
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);

        // On a slope the capsule rests slightly above the surface it touches.
        Assert.InRange(final.PositionY, y - 0.05f, y + 0.15f);
    }

    // The terrain above the tunnel faces up, so only the tunnel walls keep a walker out of
    // the hollow space below the peak.
    [Fact]
    public void HighlandsTunnelWallsKeepTheInsideOfThePeakUnreachable()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(110f, 0f, 152f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(120f, 0f, 152f));

        Assert.Equal(MovementPathPlanStatus.Closest, plan.Status);
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        Assert.InRange(final.PositionX, 110f, 113f - 0.35f);
        Assert.Equal(0f, final.PositionY, 3);
    }

    // A click on the peak above the tunnel from south of the peak is unreachable within the
    // search budget. The tunnel floor right below the click is the closest point, but the
    // walk ends on open ground at the foot of the peak, next to the click.
    [Fact]
    public void HighlandsClickAboveTheTunnelEndsAtTheFootOfThePeakInsteadOfInTheTunnel()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(110f, 0f, 128f);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(111f, 15.82f, 152f));

        Assert.Equal(MovementPathPlanStatus.Closest, plan.Status);
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        Assert.True(IsOpenAbove(DevelopmentWorld2.Value, final, 15.82f), $"Ended under cover at ({final.PositionX}, {final.PositionZ}).");
        Assert.True(final.PositionY < 0.5f, $"Ended above the ground at {final.PositionY}.");
        Assert.InRange(DistanceXz(final, 111f, 152f), 10f, 17f);
    }

    // The waterside lake around (-108, 112): its surface lies at 3.6 m on a 4 m plateau, and
    // the water reaches the depth limit 9 m from the center. A walker stops there, and a
    // click into the middle plans to the edge.
    [Fact]
    public void WatersideLakeStopsAWalkerWhereTheWaterGetsTooDeep()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(-90f, 4f, 112f);
        var center = new SimulationVector3(-108f, 0.6f, 112f);

        var walked = AssertWalksUntilBlocked(settings, start, center);
        Assert.InRange(DistanceXz(walked, -108f, 112f), 9f, 9.9f);
        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, walked.Position, new CollisionQueryBuffer(), out var depth));
        Assert.InRange(depth, 1f, WaterRules.BlockDepth);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, center);
        Assert.Equal(MovementPathPlanStatus.Closest, plan.Status);
        var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
        Assert.InRange(DistanceXz(final, -108f, 112f), 9f, 10.5f);
    }

    // A click across the lake walks around it in the shallow edge and on the shore, which is
    // faster than wading along the deep water, so it wades for a moment at most.
    [Fact]
    public void WatersideLakeIsWalkedAroundInsteadOfWadedAlong()
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(-125f, 4f, 112f);
        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(-91f, 4f, 112f));

        Assert.Equal(MovementPathPlanStatus.Reached, plan.Status);
        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var buffer = new CollisionQueryBuffer();
        var wadingTicks = 0;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (WaterRules.TryGetDepth(DevelopmentWorld2.Value, state.Position, buffer, out var depth) && depth >= WaterRules.WadeDepth)
            {
                wadingTicks++;
            }
        }

        Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
        Assert.True(wadingTicks <= settings.TickRateHz, $"The route waded for {wadingTicks} ticks.");
    }

    // The shore is waded, and the bank behind it rises from the water to the plateau, so the
    // waterline is a clean circle instead of land level with the water.
    [Fact]
    public void WatersideLakeShoreIsWadedAtTheWadingSpeed()
    {
        var ground = GroundBelow(DevelopmentWorld2.Value, -97f, 112f);

        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, ground, new CollisionQueryBuffer(), out var depth));
        Assert.InRange(depth, 0.55f, 0.65f);
        Assert.Equal(WaterRules.WadeSpeedMultiplier, WaterRules.SpeedMultiplier(depth));
        foreach (var (x, z) in new[] { (-94f, 112f), (-108f, 98f), (-117.9f, 102.1f) })
        {
            Assert.InRange(GroundBelow(DevelopmentWorld2.Value, x, z).Y, 3.75f, 3.85f);
        }
    }

    // The river is 2 m deep under the bridge and 0.8 m deep across the ford, 16 m upstream.
    // A route across the river never enters deep water: at the bridge it goes over the deck,
    // and at the ford it wades.
    [Theory]
    [InlineData("bridge", -147.46f, 133.40f, -132.47f, 152.14f, false)]
    [InlineData("ford", -134.97f, 123.40f, -119.97f, 142.15f, true)]
    public void WatersideRiverIsCrossedWithoutEnteringDeepWater(
        string crossing,
        float startX,
        float startZ,
        float x,
        float z,
        bool wades)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, 4f, startZ);
        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, 4f, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Reached, $"The {crossing} route ended as {plan.Status}.");
        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var buffer = new CollisionQueryBuffer();
        var deepest = 0f;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (WaterRules.TryGetDepth(DevelopmentWorld2.Value, state.Position, buffer, out var depth))
            {
                deepest = MathF.Max(deepest, depth);
            }
        }

        Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
        Assert.True(deepest <= WaterRules.BlockDepth, $"The {crossing} route went {deepest} m deep.");
        if (wades)
        {
            Assert.InRange(deepest, WaterRules.WadeDepth, WaterRules.BlockDepth);
        }
        else
        {
            Assert.Equal(0f, deepest);
        }
    }

    // The sea fills the World's northwest corner, where the boundary walls end out in it. A
    // walker toward the corner stops where it gets too deep, far inside the bounds, and the
    // water is deep everywhere along the open stretch of each bound.
    [Fact]
    public void WatersideSeaIsTheEdgeOfTheWorld()
    {
        var settings = SettingsFor(TestWorld);

        var walked = AssertWalksUntilBlocked(settings, new SimulationVector3(-122f, 4f, 164f), new SimulationVector3(-192f, 0.1f, 192f));
        Assert.InRange(DistanceXz(walked, -192f, 192f), 52f, 53.2f);

        var buffer = new CollisionQueryBuffer();
        for (var along = 147f; along <= 189f; along += 3f)
        {
            foreach (var point in new[] { GroundBelow(DevelopmentWorld2.Value, -189.5f, along), GroundBelow(DevelopmentWorld2.Value, -along, 189.5f) })
            {
                Assert.True(
                    WaterRules.TryGetDepth(DevelopmentWorld2.Value, point, buffer, out var depth) && depth > WaterRules.BlockDepth,
                    $"The sea is not deep at ({point.X}, {point.Z}).");
            }
        }
    }

    // The waterfall falls from the outcrop on the lake's north shore into a pool about 1 m deep,
    // which is waded, and the stream on the outcrop above runs 0.3 m deep.
    [Fact]
    public void WatersideWaterfallPoolIsWadedAndItsStreamIsShallow()
    {
        var buffer = new CollisionQueryBuffer();
        var pool = GroundBelow(DevelopmentWorld2.Value, -103.94f, 123.16f);
        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, pool, buffer, out var poolDepth));
        Assert.InRange(poolDepth, 0.8f, 1.15f);
        Assert.Equal(WaterRules.WadeSpeedMultiplier, WaterRules.SpeedMultiplier(poolDepth));

        var stream = GroundBelow(DevelopmentWorld2.Value, -102.08f, 128.26f);
        Assert.True(WaterRules.TryGetDepth(DevelopmentWorld2.Value, stream, buffer, out var streamDepth));
        Assert.InRange(streamDepth, 0.25f, 0.35f);
        Assert.InRange(stream.Y, 7.1f, 7.3f);
    }

    [Fact]
    public void WatersideWaterBodiesAreBakedWithTheirIds()
    {
        Assert.Equal("waterside-lake", WaterBodyAt(DevelopmentWorld2.Value, -108f, 112f));
        Assert.Equal("waterside-river", WaterBodyAt(DevelopmentWorld2.Value, -127.47f, 132.78f));
        Assert.Equal("waterside-sea", WaterBodyAt(DevelopmentWorld2.Value, -175f, 175f));
        Assert.Equal("waterside-stream", WaterBodyAt(DevelopmentWorld2.Value, -102.08f, 128.26f));
        Assert.Null(WaterBodyAt(DevelopmentWorld2.Value, 0f, 0f));

        var stressArenaWater = new CollisionQueryBuffer();
        DevelopmentWorld1.Value.QueryShapes(
            new CollisionAabb(new SimulationVector3(-64f, -10f, -64f), new SimulationVector3(64f, 20f, 64f)),
            CollisionLayers.Water | CollisionLayers.DeepWaterEdge,
            stressArenaWater);
        Assert.Empty(stressArenaWater.Shapes);
    }

    // Walking the west road to the outpost must take the town out of interest and bring the
    // outpost guard in, so both sides of the exit radius are covered.
    [Fact]
    public void InterestRoadOutpostLiesBeyondTheInterestExitRadiusFromTheTown()
    {
        var runtime = WorldActorTestData.CompileWorld(TestWorld);
        var outpost = runtime.Spawns.SpawnInstances.Single(instance => instance.SpawnDefinitionId == "development_world_2.outpost_guard");
        var spawn = LoadManifest(TestWorld).spawn;
        var town = runtime.Spawns.SpawnInstances
            .Where(instance => MathF.Abs(instance.X) <= 36f && MathF.Abs(instance.Z) <= 36f)
            .Select(instance => (instance.X, instance.Z))
            .Append((spawn.x, spawn.z))
            .ToArray();

        Assert.NotEmpty(town);
        foreach (var (x, z) in town)
        {
            var distance = MathF.Sqrt(MathF.Pow(outpost.X - x, 2f) + MathF.Pow(outpost.Z - z, 2f));
            Assert.True(distance > InterestExitRadius() + 16f, $"The outpost is only {distance} m from ({x}, {z}).");
        }
    }

    // A point stands on ground with a free 0.6 m radius column above the step height, room
    // for any actor body, in the scene's own collision.
    private static void AssertStandsOnClearGround(ICollisionWorld world, string name, SimulationVector3 position)
    {
        var buffer = new CollisionQueryBuffer();
        Assert.True(
            CollisionRaycast.TryRaycast(
                world,
                new SimulationVector3(position.X, position.Y + 3f, position.Z),
                new SimulationVector3(0f, -1f, 0f),
                6f,
                CollisionLayers.CharacterMovement,
                buffer,
                out var hit),
            name + " has no ground below it.");
        Assert.True(MathF.Abs(hit.Point.Y - position.Y) < 0.05f, $"{name} stands at {position.Y}, the ground is at {hit.Point.Y}.");

        var column = new CollisionQueryBuffer();
        world.QueryShapes(
            new CollisionAabb(
                new SimulationVector3(position.X - 0.6f, position.Y + 0.4f, position.Z - 0.6f),
                new SimulationVector3(position.X + 0.6f, position.Y + 1.8f, position.Z + 0.6f)),
            CollisionLayers.CharacterMovement,
            column);
        Assert.True(column.Shapes.Count == 0, $"{name} at ({position.X}, {position.Z}) overlaps {column.Shapes.Count} collision shapes.");
    }

    private static WorldTransitionDocument Transition(WorldManifestDocument manifest, string transitionId)
    {
        return manifest.transitions.Single(transition => transition.id == transitionId);
    }

    private static WorldBoundsDocument Place(string placeId)
    {
        return LoadManifest(TestWorld).places.Single(candidate => candidate.id == placeId).bounds;
    }

    private static void AssertInTheVolume(
        WorldManifestDocument manifest,
        string transitionId,
        int endIndex,
        PlayerMovementState state,
        string target)
    {
        Assert.True(
            WorldPlaces.TryFindTransitionEnd(manifest, state.PositionX, state.PositionY, state.PositionZ, out var reachedTransition, out var reachedEnd)
                && manifest.transitions[reachedTransition].id == transitionId
                && reachedEnd == endIndex,
            $"The route to {target} ended at ({state.PositionX}, {state.PositionY}, {state.PositionZ}), outside the volume.");
    }

    // Follows a plan that may have no waypoint at all, when the start is the closest point.
    private static PlayerMovementState FollowToTheEnd(
        MovementSimulationSettings settings,
        SimulationVector3 start,
        MovementPathPlan plan)
    {
        return plan.Waypoints.Count == 0
            ? PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f)
            : AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
    }

    // On a cellar's floor or its stair up: inside the inner faces of its walls, or between the
    // stair's cheeks north of the room, and no higher than the stair's top step.
    private static void AssertOnTheCellarStairOrFloor(string placeId, PlayerMovementState state, string what)
    {
        var place = Place(placeId);
        Assert.InRange(state.PositionX, place.minimumX + CellarRock, place.maximumX - CellarRock);
        Assert.InRange(state.PositionZ, place.minimumZ + CellarRock, place.maximumZ);
        if (state.PositionZ > place.maximumZ - CellarStairLength)
        {
            Assert.True(
                state.PositionX <= place.minimumX + CellarRock + CellarStairWidth,
                $"{what} ended at ({state.PositionX}, {state.PositionZ}), on the room's north wall.");
        }

        Assert.True(state.PositionY <= CellarStairTop + 0.15f, $"{what} ended at height {state.PositionY}, above the top step.");
    }

    // Walks straight at the destination until the motor blocks the path.
    private static PlayerMovementState AssertWalksUntilBlocked(
        MovementSimulationSettings settings,
        SimulationVector3 start,
        SimulationVector3 destination)
    {
        var path = new MovementPath(1, [destination]);
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
        }

        Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
        Assert.True(DistanceXz(state, destination.X, destination.Z) > 1f, "The walk was not blocked.");
        return state;
    }

    private static SimulationVector3 GroundBelow(ICollisionWorld world, float x, float z)
    {
        Assert.True(
            CollisionRaycast.TryRaycast(
                world,
                new SimulationVector3(x, 50f, z),
                new SimulationVector3(0f, -1f, 0f),
                100f,
                CollisionLayers.CharacterMovement,
                new CollisionQueryBuffer(),
                out var hit),
            $"There is no ground at ({x}, {z}).");
        return hit.Point;
    }

    // The body of the highest water surface at the point, or null when there is none.
    private static string? WaterBodyAt(ICollisionWorld world, float x, float z)
    {
        var buffer = new CollisionQueryBuffer();
        world.QueryShapes(
            new CollisionAabb(new SimulationVector3(x, -10f, z), new SimulationVector3(x, 50f, z)),
            CollisionLayers.Water,
            buffer);
        string? body = null;
        var highest = float.MinValue;
        foreach (var surface in buffer.Shapes.OfType<CollisionWaterSurface>())
        {
            if (surface.TryRaycast(new SimulationVector3(x, 50f, z), new SimulationVector3(0f, -1f, 0f), 100f, out var hit)
                && hit.Point.Y > highest)
            {
                highest = hit.Point.Y;
                body = surface.BodyId;
            }
        }

        return body;
    }

    private static void AssertStation(SimulationVector3 start, SimulationVector3 destination, bool passable, string station)
    {
        var settings = SettingsFor(TestWorld);
        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, destination);
        if (passable)
        {
            Assert.True(plan.Status == MovementPathPlanStatus.Reached, $"The {station} plan ended as {plan.Status}.");
            var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
            Assert.InRange(final.PositionY, destination.Y - 0.05f, destination.Y + 0.15f);
            return;
        }

        Assert.NotEqual(MovementPathPlanStatus.Reached, plan.Status);
        if (plan.Waypoints.Count > 0)
        {
            var final = AssertFollowsToTheEnd(DevelopmentWorld2.Value, settings, start, plan);
            Assert.True(final.PositionY < 0.4f, $"The {station} station was climbed to {final.PositionY}.");
        }
    }

    private static (MovementPathPlan Plan, PlayerMovementState Final) AssertReached(
        string worldId,
        ICollisionWorld world,
        string target,
        SimulationVector3 start,
        SimulationVector3 destination)
    {
        var settings = SettingsFor(worldId);
        var plan = Planner(world, settings).Plan(start, destination);

        Assert.True(plan.Status == MovementPathPlanStatus.Reached, $"The route to {target} ended as {plan.Status}.");
        Assert.False(plan.IsTruncated);
        var final = AssertFollowsToTheEnd(world, settings, start, plan);
        Assert.InRange(final.PositionY, destination.Y - 0.05f, destination.Y + 0.15f);
        return (plan, final);
    }

    private static MovementPathPlanner Planner(ICollisionWorld world, MovementSimulationSettings settings)
    {
        return new MovementPathPlanner(world, settings, MovementPathPlannerSettings.Default);
    }

    private static MovementSimulationSettings SettingsFor(string worldId)
    {
        var bounds = LoadManifest(worldId).bounds;
        return new MovementSimulationSettings(
            30,
            WalkSpeed(),
            720f,
            -24f,
            -2f,
            0f,
            bounds.minimumX,
            bounds.maximumX,
            bounds.minimumZ,
            bounds.maximumZ,
            CharacterCollisionSettings.Default);
    }

    private static WorldManifestDocument LoadManifest(string worldId)
    {
        var path = Path.Combine(ContentLayout.WorldDirectory(RepositoryPaths.Content, worldId), WorldManifestFormat.FileName);
        var manifest = JsonSerializer.Deserialize<WorldManifestDocument>(
            File.ReadAllText(path),
            new JsonSerializerOptions { IncludeFields = true })!;
        WorldManifestValidator.Validate(manifest);
        return manifest;
    }

    private static float WalkSpeed()
    {
        return WorkerSettings.Value.GetProperty("Movement").GetProperty("WalkSpeed").GetSingle();
    }

    private static float InterestEnterRadius()
    {
        return WorkerSettings.Value.GetProperty("InterestManagement").GetProperty("EnterRadius").GetSingle();
    }

    private static float InterestExitRadius()
    {
        return WorkerSettings.Value.GetProperty("InterestManagement").GetProperty("ExitRadius").GetSingle();
    }

    private static JsonElement LoadWorkerSettings()
    {
        var path = Path.Combine(RepositoryPaths.Root, "src", "Server", "SimulationWorker", "Config", "appsettings.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.GetProperty("SimulationWorker").Clone();
    }
}
