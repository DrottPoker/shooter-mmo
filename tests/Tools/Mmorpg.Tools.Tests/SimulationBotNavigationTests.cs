using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Worlds;
using Mmorpg.Testing;
using Mmorpg.Tools.ActiveSimulationBots;
using Mmorpg.Tools.SimulationBotClient;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.Tests;

public sealed class SimulationBotNavigationTests
{
    private static readonly RealtimeMovementSettings Movement = new(
        30,
        15,
        5f,
        720f,
        -24f,
        55f,
        -2f,
        0f,
        -14f,
        14f,
        -14f,
        14f,
        0.35f,
        2f,
        0.35f,
        45f,
        0.4f,
        0.1f,
        6);

    [Fact]
    public void LoadsTheCompiledWorldCollisionThatTheWorkerUses()
    {
        using var navigation = SimulationBotNavigation.Load(
            "WorldData/Worlds",
            "development-world-2",
            1);

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            RepositoryPaths.Root,
            "src",
            "Shared",
            "WorldData",
            "Generated",
            "WorldCollision",
            "development-world-2",
            "manifest.json")));
        Assert.Equal(
            manifest.RootElement.GetProperty("Revision").GetString(),
            navigation.CollisionWorld.Revision);
    }

    [Fact]
    public async Task PlansAWalkAroundAWallInsteadOfIntoIt()
    {
        using var navigation = SimulationBotNavigation.Create(WorldWithWall(), 1);

        var plan = await navigation.TryPlan(
            Movement,
            new SimulationVector3(0f, 0f, -8f),
            new SimulationVector3(0f, 0f, 8f))!;

        Assert.Equal(MovementPathPlanStatus.Reached, plan.Status);
        Assert.True(plan.Waypoints.Count > 1);
        Assert.Contains(plan.Waypoints, waypoint => Math.Abs(waypoint.X) > 4f);
    }

    [Fact]
    public async Task WalkingBotKeepsItsPathUntilThePlanArrivesThenFollowsIt()
    {
        using var navigation = SimulationBotNavigation.Create(WorldWithWall(), 1);
        var options = WalkingOptions();
        var source = new ActiveSimulationBotInputSource(options, 1, navigation);
        var joined = JoinedSession(navigation.CollisionWorld.Revision);
        var position = new SimulationBotPosition(0f, 0f, -8f);

        Assert.Null(source.SelectPath(1, joined, position));
        RealtimeMovementPath? path = null;
        for (var tick = 2u; tick < 200 && path is null; tick++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
            path = source.SelectPath(tick, joined, position);
        }

        Assert.NotNull(path);
        Assert.Equal(1, source.PlannedWalks);
        Assert.Equal(0, source.StraightWalks);
        Assert.InRange(path.Waypoints.Length, 1, MovementPath.MaximumWaypoints);
    }

    [Fact]
    public void WithoutMatchingCollisionTheBotWalksAStraightLine()
    {
        using var navigation = SimulationBotNavigation.Create(WorldWithWall(), 1);
        var options = WalkingOptions();
        var source = new ActiveSimulationBotInputSource(options, 1, navigation);

        var path = source.SelectPath(
            1,
            JoinedSession("another-collision-revision"),
            new SimulationBotPosition(0f, 0f, -8f));

        Assert.NotNull(path);
        Assert.Single(path.Waypoints);
        Assert.Equal(1, source.StraightWalks);
    }

    // Pinned, so a random source seeded per process, like System.HashCode, fails here.
    [Fact]
    public void ClicksVaryWithTheVisibleWorldAndKeepDistanceFromActors()
    {
        var view = new SimulationBotWorldView("Walker", collectCombatEvents: false);
        var walk = new SimulationBotWalk(new Random(1337));
        var area = new SimulationBotWalkArea(-60, 60, -60, 60);
        var origin = new SimulationBotPosition(0, 0, 0);
        view.ApplyWorldActorSpawn(PlayingTestWorld.VendorAt(10, 12, 0));
        var clicks = Enumerable.Range(0, 100).Select(_ => walk.Choose(origin, area, 1, 24, 25, view)).ToList();
        Assert.Contains(clicks, click => click.Kind == SimulationBotWalkKind.Continue);
        Assert.Contains(clicks, click => click.Kind == SimulationBotWalkKind.Reposition);
        Assert.Contains(clicks, click => click.Kind == SimulationBotWalkKind.Approach && click.X == 9);
        Assert.All(clicks, click => Assert.InRange(MathF.Sqrt(click.X * click.X + click.Z * click.Z), 1f, 25.001f));

        view.ApplyWorldActorSpawn(PlayingTestWorld.Mob(11, 5, 0, aggression: RealtimeWorldActorAggression.Aggressive));
        var escape = walk.Choose(origin, area, 1, 24, 25, view);
        Assert.Equal(SimulationBotWalkKind.Retreat, escape.Kind);
        Assert.True(escape.X < 0);
    }

    [Fact]
    public void TheSameSeedGivesABotTheSameWalkInEveryRun()
    {
        var path = new ActiveSimulationBotInputSource(WalkingOptions(), 3).SelectPath(
            1,
            JoinedSession("collision-revision"),
            new SimulationBotPosition(0f, 0f, -8f));
        var otherBot = new ActiveSimulationBotInputSource(WalkingOptions(), 4).SelectPath(
            1,
            JoinedSession("collision-revision"),
            new SimulationBotPosition(0f, 0f, -8f));

        var waypoint = Assert.Single(path!.Waypoints);
        Assert.Equal(2.9092066f, waypoint.X, 0.0001f);
        Assert.Equal(11.176582f, waypoint.Z, 0.0001f);
        Assert.NotEqual(waypoint.X, Assert.Single(otherBot!.Waypoints).X);
    }

    [Fact]
    public void AnActiveBotWalksOnlyInsideThePlaceItStandsIn()
    {
        var world = SimulationBotWalkAreaTests.TwoPlaceWorld();
        var inCellar = WalkDestinations(world, new SimulationBotPosition(10f, 0f, 1007f));
        var onSurface = WalkDestinations(world, new SimulationBotPosition(0f, 0f, 185f));
        var withoutManifest = WalkDestinations(null, new SimulationBotPosition(10f, 0f, 1007f));

        Assert.All(inCellar, destination =>
        {
            Assert.InRange(destination.X, 1f, 19f);
            Assert.InRange(destination.Z, 1001f, 1013f);
        });
        Assert.All(onSurface, destination => Assert.InRange(destination.Z, -189f, 189f));
        // The test can fail: the same walks leave the cellar's rectangle without the manifest.
        Assert.Contains(withoutManifest, destination => destination.X < 1f || destination.X > 19f);
    }

    [Fact]
    public void AWanderRadiusKeepsABotAroundWhereItJoined()
    {
        static double Farthest(double radius)
        {
            var options = WalkingOptions() with { WanderRadiusMeters = radius };
            var source = new ActiveSimulationBotInputSource(options, 1);
            var joined = PlayingTestWorld.Join();
            var position = new SimulationBotPosition(20f, 0f, -8f);
            var farthest = 0d;
            for (var behavior = 0u; behavior < 200; behavior++)
            {
                var waypoint = Assert.Single(source.SelectPath(1 + (behavior * 100_000), joined, position)!.Waypoints);
                position = new SimulationBotPosition(waypoint.X, 0f, waypoint.Z);
                farthest = Math.Max(farthest, Math.Max(Math.Abs(waypoint.X - 20f), Math.Abs(waypoint.Z + 8f)));
            }

            return farthest;
        }

        Assert.InRange(Farthest(40d), 20d, 40d);
        Assert.True(Farthest(0d) > 100d);
    }

    [Fact]
    public void ABotWithAWanderRadiusStandsInsteadOfTakingAPortal()
    {
        var world = WorldManifestFileStore.Load("WorldData/Worlds", "development-world-2");
        var position = new SimulationBotPosition(-22f, 0f, -11f);

        (int Stands, int Portals) Walk(double radius)
        {
            var source = new ActiveSimulationBotInputSource(WalkingOptions() with { WanderRadiusMeters = radius }, 1, world: world);
            var paths = Enumerable.Range(0, 200)
                .Select(behavior => source.SelectPath(1 + ((uint)behavior * 100_000), PlayingTestWorld.Join(), position))
                .ToArray();
            return (paths.Count(path => path is null),
                paths.Count(path => path is not null && SimulationBotWalkArea.PassesPortal(world, position, path.Waypoints)));
        }

        var (stands, portals) = Walk(40d);
        Assert.Equal(0, portals);
        Assert.InRange(stands, 1, 199);
        // The test can fail: a bot without a radius takes the hatch from the same place.
        Assert.True(Walk(0d).Portals > 0);
    }

    private static List<(float X, float Z)> WalkDestinations(
        WorldManifestDocument? world,
        SimulationBotPosition position)
    {
        var source = new ActiveSimulationBotInputSource(WalkingOptions(), 1, world: world);
        var joined = PlayingTestWorld.Join();
        var destinations = new List<(float X, float Z)>();
        for (var behavior = 0u; behavior < 40; behavior++)
        {
            var path = source.SelectPath(1 + (behavior * 100_000), joined, position);
            var waypoint = Assert.Single(path!.Waypoints);
            destinations.Add((waypoint.X, waypoint.Z));
        }

        return destinations;
    }

    // A 28 m ground with a wall across the middle, 8 m wide, between the bot and its goal.
    private static ChunkedStaticCollisionWorld WorldWithWall()
    {
        var bake = CollisionWorldCompiler.Compile(new CollisionWorldAuthoringDocument
        {
            FormatVersion = CollisionDataFormat.Version,
            WorldId = "development-world-1",
            ChunkSize = 32f,
            Boxes =
            [
                new CollisionBoxAuthoringEntry
                {
                    SourcePath = "Test/Ground#BoxCollider0",
                    LayerMask = CollisionLayers.CharacterMovement,
                    CenterY = -0.25f,
                    HalfExtentX = 15f,
                    HalfExtentY = 0.25f,
                    HalfExtentZ = 15f,
                    RotationW = 1f
                },
                new CollisionBoxAuthoringEntry
                {
                    SourcePath = "Test/Wall#BoxCollider0",
                    LayerMask = CollisionLayers.CharacterMovement,
                    CenterY = 1.5f,
                    HalfExtentX = 4f,
                    HalfExtentY = 1.5f,
                    HalfExtentZ = 0.5f,
                    RotationW = 1f
                }
            ]
        });
        return new ChunkedStaticCollisionWorld(
            bake.Manifest.WorldId,
            bake.Manifest.Revision,
            bake.Manifest.ChunkSize,
            bake.Chunks.Select(chunk => CollisionChunkCodec.Decode(chunk.Data)));
    }

    private static RealtimeJoinAccepted JoinedSession(string collisionRevision)
    {
        return new RealtimeJoinAccepted(
            Guid.NewGuid().ToString("D"),
            Guid.NewGuid().ToString("D"),
            Guid.NewGuid().ToString("D"),
            "Active Bot 1",
            "local-shard-1",
            "development-world-2",
            1,
            "movement-simulation",
            collisionRevision,
            "2026-10-20T00:00:00Z",
            "2026-10-20T00:01:00Z",
            false,
            new RealtimeCarryState(0, 0, 200),
            Movement,
            new RealtimePlayerState(0f, 0f, -8f, 0f, 0f, 0f, 0f, true),
            new RealtimeShardRules(false));
    }

    private static ActiveSimulationBotOptions WalkingOptions()
    {
        return ActiveSimulationBotOptions.FromConfiguration(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ActiveSimulationBots:AuthorityUrl"] = "http://127.0.0.1:5000",
                    ["ActiveSimulationBots:AuthoritySecret"] = new string('s', 40),
                    ["ActiveSimulationBots:ShardId"] = "local-shard-1",
                    ["ActiveSimulationBots:IdleChance"] = "0"
                })
                .Build());
    }
}
