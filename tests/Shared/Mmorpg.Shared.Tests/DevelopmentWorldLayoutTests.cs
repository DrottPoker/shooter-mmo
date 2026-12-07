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
    private const string CellarHatchId = "keep-cellar-hatch";
    private const string CellarStairId = "keep-cellar-stair";
    private const string CellarPlaceId = "keep-cellar-upper";
    private const string LowerCellarPlaceId = "keep-cellar-lower";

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

    // Both ends of the keep's cellar hatch and of the stair between the two cellars: a
    // character arrives on the floor on clear ground, grounded at once, and in the place of its
    // end.
    [Theory]
    [InlineData(CellarHatchId, 0)]
    [InlineData(CellarHatchId, 1)]
    [InlineData(CellarStairId, 0)]
    [InlineData(CellarStairId, 1)]
    public void KeepCellarArrivalsStandOnClearGround(string transitionId, int endIndex)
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

    // From outside the keep's gate through its hall and the partition's doorway into the east
    // room and onto the middle of the hatch, past its open side; and in each cellar from the
    // arrival at its stair's foot up to the lower of its top two steps, the middle of the
    // stair's volume across its width. The planner keeps its clearance from the north wall,
    // which the top step touches, so routes end on the step below it, where the body already
    // rests on the top step's edge. Each route ends inside the transition volume of its end.
    [Theory]
    [InlineData("the keep's cellar hatch from outside its gate", CellarHatchId, 0, -23f, 0f, 15f, 0f, 20f)]
    [InlineData("the top of the cellar stair from its foot", CellarHatchId, 1, 1.75f, 0f, 1008.25f, 2.97f, 1012.75f)]
    [InlineData("the top of the lower cellar's stair from its foot", CellarStairId, 1, 1.75f, 0f, 1226.25f, 2.97f, 1230.75f)]
    public void KeepCellarHatchAndStairsAreReachedByWalking(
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

    // In the upper cellar from the arrival at the stair's foot through the partition's gateway
    // and down the stairwell to its fifth step, the middle of its volume across its width. The
    // planner keeps its clearance from the well's south side, so the route ends on the step
    // above the lowest, which the volume covers too. The character goes down into the well only
    // at its north end, past the curb and the black sides that close the others.
    [Fact]
    public void KeepCellarStairwellIsReachedThroughTheGateway()
    {
        var manifest = LoadManifest(TestWorld);
        var settings = SettingsFor(TestWorld);
        var end = Transition(manifest, CellarStairId).ends[0];
        var volume = end.volume;
        var start = new SimulationVector3(1.75f, 0f, 1008.25f);
        var destination = new SimulationVector3((volume.minimumX + volume.maximumX) * 0.5f, -1.32f, 1002.75f);

        var (plan, final) = AssertReached(TestWorld, DevelopmentWorld2.Value, "the stairwell", start, destination);

        AssertInTheVolume(manifest, CellarStairId, 0, final, "the stairwell");
        var path = new MovementPath(1, plan.Waypoints.ToArray());
        var state = PlayerMovementSimulation.CreateInitialState(settings, DevelopmentWorld2.Value, start.X, start.Y, start.Z, 0f);
        var passedTheGateway = false;
        var enteredTheWell = false;
        for (uint tick = 1; tick <= 3_000 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
        {
            state = PlayerMovementSimulation.Step(state, new PlayerMovementInput(tick, tick, path), settings, PlayerCarryState.Default, DevelopmentWorld2.Value);
            if (MathF.Abs(state.PositionX - 12f) < 0.3f)
            {
                Assert.InRange(state.PositionZ, 1006f, 1008f);
                passedTheGateway = true;
            }

            if (state.PositionY < -0.05f)
            {
                Assert.InRange(state.PositionX, volume.minimumX, volume.maximumX);
                Assert.InRange(state.PositionZ, 1002f, 1005f);
                if (!enteredTheWell)
                {
                    Assert.True(state.PositionZ > 1004.4f, $"The route entered the well at z {state.PositionZ}, not from the north.");
                    Assert.True(passedTheGateway, "The route entered the well before it passed the gateway.");
                    enteredTheWell = true;
                }
            }
        }

        Assert.True(enteredTheWell, "The route never went down into the well.");
    }

    // In the lower cellar from the arrival at the stair's foot past the pillars and up the three
    // steps onto the raised part, in front of the altar's north end.
    [Fact]
    public void LowerCellarPlatformIsReachedUpItsSteps()
    {
        var (_, final) = AssertReached(
            TestWorld,
            DevelopmentWorld2.Value,
            "the lower cellar's raised part",
            new SimulationVector3(1.75f, 0f, 1226.25f),
            new SimulationVector3(18.25f, 0.99f, 1229.25f));

        Assert.Equal(0.99f, final.PositionY, 2);
    }

    // Beside its steps the raised part's edge is a 0.99 m ledge: a straight walk at it stops
    // below it, south and north of the steps.
    [Theory]
    [InlineData("south", 1222.25f)]
    [InlineData("north", 1229.75f)]
    public void LowerCellarLedgeIsNotClimbedBesideTheSteps(string side, float z)
    {
        var settings = SettingsFor(TestWorld);

        var walked = AssertWalksUntilBlocked(settings, new SimulationVector3(13.5f, 0f, z), new SimulationVector3(19f, 0.99f, z));

        Assert.True(walked.PositionY < 0.05f, $"The walk {side} of the steps climbed the ledge to {walked.PositionY}.");
        Assert.True(walked.PositionX < 16f, $"The walk {side} of the steps ended at x {walked.PositionX}, on the raised part.");
    }

    // Each cellar is closed: a route from its floor toward a point 5 m outside each wall ends
    // inside the room. North of the lower cellar the World's bounds end, so that destination is
    // clamped to them, and the route still ends inside.
    [Theory]
    [InlineData(CellarPlaceId, "south", 10f, 1007f, 10f, 995f)]
    [InlineData(CellarPlaceId, "north", 10f, 1007f, 10f, 1019f)]
    [InlineData(CellarPlaceId, "west", 10f, 1007f, -5f, 1007f)]
    [InlineData(CellarPlaceId, "east", 10f, 1007f, 25f, 1007f)]
    [InlineData(LowerCellarPlaceId, "south", 10f, 1226f, 10f, 1215f)]
    [InlineData(LowerCellarPlaceId, "north", 10f, 1226f, 10f, 1237f)]
    [InlineData(LowerCellarPlaceId, "west", 10f, 1226f, -5f, 1226f)]
    [InlineData(LowerCellarPlaceId, "east", 10f, 1226f, 29f, 1226f)]
    public void KeepCellarIsClosed(string placeId, string side, float startX, float startZ, float x, float z)
    {
        var settings = SettingsFor(TestWorld);
        var start = new SimulationVector3(startX, 0f, startZ);

        var plan = Planner(DevelopmentWorld2.Value, settings).Plan(start, new SimulationVector3(x, 0f, z));

        Assert.True(plan.Status == MovementPathPlanStatus.Closest, $"The route out of the {side} wall ended as {plan.Status}.");
        var final = FollowToTheEnd(settings, start, plan);
        Assert.True(final.PositionY < 1.05f, $"The route toward the {side} wall ended at height {final.PositionY}.");
        AssertInsideTheCellar(placeId, final, "the route toward the " + side + " wall");
    }

    // Nobody climbs from a stair's top step onto a cellar wall: black panels close the top of
    // the stair on the north wall, on the west wall beside it, and along its open side. A route
    // to a wall top ends on the stair or the floor, or finds no route at all where barrels or a
    // tomb stand below the wall, and a straight walk off the top stops at the panels.
    [Theory]
    [InlineData(CellarPlaceId, "the north wall's top", 5f, 3f, 1013.75f)]
    [InlineData(CellarPlaceId, "the north wall's top above the stair", 1.75f, 3f, 1013.75f)]
    [InlineData(CellarPlaceId, "the west wall's top", 0.25f, 3f, 1010f)]
    [InlineData(CellarPlaceId, "the west wall's top beside the stair", 0.25f, 3f, 1013.25f)]
    [InlineData(LowerCellarPlaceId, "the north wall's top", 5f, 3f, 1231.75f)]
    [InlineData(LowerCellarPlaceId, "the north wall's top above the stair", 1.75f, 3f, 1231.75f)]
    [InlineData(LowerCellarPlaceId, "the west wall's top", 0.25f, 3f, 1228f)]
    [InlineData(LowerCellarPlaceId, "the west wall's top beside the stair", 0.25f, 3f, 1231.25f)]
    public void KeepCellarStairTopCannotBePassed(string placeId, string target, float x, float y, float z)
    {
        var settings = SettingsFor(TestWorld);
        var north = Place(placeId).maximumZ;
        var start = new SimulationVector3(1.75f, 2.97f, north - 0.75f);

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
    // postern in the angled wall to the west room.
    [Theory]
    [InlineData("the keep's hall through its gate", -23f, 0f, 15f, -23f, 0f, 21f)]
    [InlineData("the keep's stair landing up its straight stairs", -23f, 0f, 21f, -27.75f, 3.6f, 26.75f)]
    [InlineData("the middle of the keep's upper floor up its straight stairs", -23f, 0f, 21f, -23.75f, 3.6f, 22.25f)]
    [InlineData("the keep's chamber through its door", -23.75f, 3.6f, 22.25f, -16.75f, 3.6f, 20.75f)]
    [InlineData("the keep's tower through its door", -24.5f, 3.6f, 22.5f, -27.5f, 3.6f, 19.5f)]
    [InlineData("the keep's top room up its curved stairs", -24.5f, 3.6f, 22.5f, -27.75f, 7.2f, 16.25f)]
    [InlineData("the keep's top room from outside its gate", -23f, 0f, 15f, -27.75f, 7.2f, 16.25f)]
    [InlineData("across the keep's top room beside the roof", -27.75f, 7.2f, 16.25f, -27.25f, 7.2f, 19.25f)]
    [InlineData("the keep's west room through its postern", -15f, 0f, 28f, -17.5f, 0f, 24f)]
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

    // Inside the walls of a cellar, whose outer faces lie on its place's rectangle.
    private static void AssertInsideTheCellar(string placeId, PlayerMovementState state, string what)
    {
        var place = Place(placeId);
        Assert.InRange(state.PositionX, place.minimumX + 0.5f, place.maximumX - 0.5f);
        Assert.InRange(state.PositionZ, place.minimumZ + 0.5f, place.maximumZ - 0.5f);
        Assert.True(state.PositionY < 3f, $"{what} ended at height {state.PositionY}, on a wall.");
    }

    private static void AssertOnTheCellarStairOrFloor(string placeId, PlayerMovementState state, string what)
    {
        AssertInsideTheCellar(placeId, state, what);
        Assert.True(state.PositionY <= 2.97f + 0.15f, $"{what} ended at height {state.PositionY}, above the top step.");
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
