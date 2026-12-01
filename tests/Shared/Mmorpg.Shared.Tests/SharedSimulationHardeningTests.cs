using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SharedTests;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.Tools.ContentPipeline;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Shared.Tests;

public sealed class SharedSimulationHardeningTests
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        IncludeFields = true,
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public void SharedMovementMatchesThePinnedRevisionAndFingerprint()
    {
        // A failure here means shared movement or collision behavior changed. If the change
        // is intended, bump GameSimulationCompatibility.Revision and pin the new fingerprint
        // in MovementDeterminismScenario, which the Unity EditMode tests also check.
        Assert.Equal(
            MovementDeterminismScenario.ExpectedSimulationRevision,
            GameSimulationCompatibility.Revision);
        Assert.Equal(
            MovementDeterminismScenario.ExpectedFingerprint,
            MovementDeterminismScenario.ComputeFingerprint());
    }

    [Fact]
    public void DeterminismScenarioExercisesEveryCollisionCase()
    {
        var states = MovementDeterminismScenario.ComputeTrace().States;

        // Blocked by the wall face at x = 6 minus the capsule radius until the path ended.
        Assert.True(states.Count(state =>
            state.PositionX is > 5.6f and < 5.7f && Math.Abs(state.PositionZ) < 3.5f) >= 10);
        Assert.Contains(states, state =>
            state.PathProgress == new MovementPathProgress(1, 1, 0) && state.PositionX < 6f);
        // Climbed the rotated ramp to its high edge and dropped off it.
        Assert.Contains(states, state => state.PositionY > 2f);
        Assert.True(states.Count(state => !state.IsGrounded) >= 8);
        // Stopped against a face of the rotated pillar.
        Assert.Contains(states, state => DistanceXz(state, 2f, -8f) < 0.9f);
        // Stepped up onto the step while encumbered.
        Assert.True(states.Count(state =>
            Math.Abs(state.PositionY - 0.3f) < 0.005f && state.PositionX is > -8f and < -4f) >= 10);
        // Reached the last waypoint of a multi-waypoint path.
        Assert.Contains(states, state => state.PathProgress == new MovementPathProgress(2, 2, 0));
        // Walked over the top of the heightfield mound.
        Assert.Contains(states, state => state.PositionY > 2.8f && DistanceXz(state, 18f, -18f) < 1f);
        // Blocked by the front of the mesh wall at x = -16 plus the capsule radius.
        Assert.True(states.Count(state =>
            state.PositionX is > -15.66f and < -15.6f && Math.Abs(state.PositionZ) < 7f) >= 10);
        // Walked through the back of the same wall from behind it.
        var behindWall = states.ToList().FindIndex(state =>
            state.PositionX < -18f && Math.Abs(state.PositionZ) < 7f);
        Assert.True(behindWall >= 0);
        Assert.Contains(states.Skip(behindWall), state => state.PositionX > -12f && Math.Abs(state.PositionZ) < 7f);
        // Waded at the wading speed into the pond and stopped at its deep water edge.
        Assert.Contains(Enumerable.Range(1, states.Count - 1), index =>
            DistanceXz(states[index], MovementDeterminismScenario.PondCenter, MovementDeterminismScenario.PondCenter) is > 2.7f and < 3.3f
            && Math.Abs(StepLength(states[index - 1], states[index]) - (5f * WaterRules.WadeSpeedMultiplier / 30f)) < 0.005f);
        Assert.True(states.Count(state =>
            DistanceXz(state, MovementDeterminismScenario.PondCenter, MovementDeterminismScenario.PondCenter) is > 2.3f and < 2.8f) >= 10);
        Assert.DoesNotContain(states, state =>
            DistanceXz(state, MovementDeterminismScenario.PondCenter, MovementDeterminismScenario.PondCenter) < 2.27f);
    }

    [Fact]
    public void SharedPlannerMatchesThePinnedFingerprintAndItsPlansAreFollowable()
    {
        // The Unity EditMode tests check the same fingerprint, so the worker and the client
        // plan identical routes.
        var trace = MovementDeterminismScenario.ComputePlannerTrace();

        Assert.Equal(MovementDeterminismScenario.ExpectedPlannerFingerprint, trace.Fingerprint);
        Assert.All(trace.Plans.Take(trace.Plans.Count - 1), plan => Assert.Equal(MovementPathPlanStatus.Reached, plan.Status));

        // Past the wading pool the route walks around its end, and across it the route wades
        // straight through, whichever takes less time.
        var aroundPool = trace.Plans[^3];
        Assert.True(aroundPool.Waypoints.Count >= 2, "The route past the pool did not bend around it.");
        Assert.All(aroundPool.Waypoints, waypoint => Assert.True(
            MathF.Abs(waypoint.Z) >= 2f || waypoint.X <= 20f || waypoint.X >= 26f,
            $"The route past the pool turns at ({waypoint.X}, {waypoint.Z}) in the water."));
        Assert.Single(trace.Plans[^2].Waypoints);

        // The last click lands in the deep middle of the pond, so its plan ends at the edge.
        var pond = trace.Plans[^1];
        Assert.Equal(MovementPathPlanStatus.Closest, pond.Status);
        var pondEnd = pond.Waypoints[^1];
        Assert.InRange(
            MathF.Sqrt(MathF.Pow(pondEnd.X - MovementDeterminismScenario.PondCenter, 2f) + MathF.Pow(pondEnd.Z - MovementDeterminismScenario.PondCenter, 2f)),
            2.27f,
            3.2f);

        // The motor follows every planned path to its end without being blocked.
        var starts = trace.Starts;
        for (var index = 0; index < trace.Plans.Count; index++)
        {
            var path = new MovementPath((uint)(index + 1), trace.Plans[index].Waypoints.ToArray());
            var state = PlayerMovementSimulation.CreateInitialState(
                trace.Settings,
                trace.CollisionWorld,
                starts[index].X,
                starts[index].Y,
                starts[index].Z,
                0f);
            var maximumBlockedTicks = 0;
            for (uint tick = 1; tick <= 600 && state.PathProgress.NextWaypointIndex < path.Count; tick++)
            {
                state = PlayerMovementSimulation.Step(
                    state,
                    new PlayerMovementInput(tick, tick, path),
                    trace.Settings,
                    PlayerCarryState.Default,
                    trace.CollisionWorld);
                maximumBlockedTicks = Math.Max(maximumBlockedTicks, state.PathProgress.BlockedTicks);
            }

            Assert.Equal(path.Count, state.PathProgress.NextWaypointIndex);
            Assert.True(maximumBlockedTicks <= 1, $"Plan {index} was blocked for {maximumBlockedTicks} ticks.");
            Assert.True(DistanceXz(state, path.Destination.X, path.Destination.Z) < 0.02f);
        }
    }

    [Fact]
    public void DiagonalSubstepCannotTunnelThroughAThinRotatedWall()
    {
        // The largest substep the settings allow equals the radius. A wall turned by 45
        // degrees makes a diagonal move cross it along its normal.
        var settings = new CharacterCollisionSettings(0.35f, 2f, 0.35f, 45f, 0.4f, 0.35f, 6);
        var world = CompileWorld(
            16f,
            Box("Hardening/ThinWall", 0f, 1f, 0f, 0.01f, 1f, 5f, 0f, 0.38268343f, 0f, 0.9238795f));
        var normalX = 0.70710677f;
        var normalZ = -0.70710677f;
        var start = new SimulationVector3(-0.36f * normalX, 0.5f, -0.36f * normalZ);
        var displacement = new SimulationVector3(0.98f * normalX, 0f, 0.98f * normalZ);

        var result = KinematicCharacterMotor.Move(
            world,
            settings,
            start,
            displacement,
            new SimulationVector3(0f, 0f, 0f),
            false);

        var signedDistance = (result.Position.X * normalX) + (result.Position.Z * normalZ);
        Assert.True(signedDistance < 0f, $"The capsule tunneled to {signedDistance}.");
    }

    [Fact]
    public void SettingsBudgetCoversWalkAndFallTogether()
    {
        // Walk or fall alone fits 256 substeps of 0.1, but walking while falling
        // does not, and the motor would reject that move at runtime.
        var exception = Assert.Throws<ArgumentException>(() => new MovementSimulationSettings(
            1,
            20f,
            720f,
            -24f,
            20f,
            -2f,
            0f,
            -14f,
            14f,
            -14f,
            14f,
            CharacterCollisionSettings.Default));

        Assert.Contains("collision substep budget", exception.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 5_000)]
    public async Task UnboundedQueriesFinishAndStillReturnLoadedBoxes()
    {
        var world = CompileWorld(32f, Box("Hardening/Ground", 0f, -0.25f, 0f, 15f, 0.25f, 15f));
        var dynamicWorld = new DynamicCollisionWorld(32f);
        dynamicWorld.Upsert(new CollisionBox(
            7,
            CollisionLayers.CharacterMovement,
            new SimulationVector3(2f, 1f, 2f),
            new SimulationVector3(0.5f, 1f, 0.5f),
            new SimulationQuaternion(0f, 0f, 0f, 1f)));
        var everywhere = new CollisionAabb(
            new SimulationVector3(-1e30f, -1e30f, -1e30f),
            new SimulationVector3(1e30f, 1e30f, 1e30f));
        var staticResults = new CollisionQueryBuffer();
        var dynamicResults = new CollisionQueryBuffer();

        await Task.Run(
            () =>
            {
                world.QueryShapes(everywhere, CollisionLayers.All, staticResults);
                dynamicWorld.QueryShapes(everywhere, CollisionLayers.All, dynamicResults);
            },
            TestContext.Current.CancellationToken);

        Assert.Single(staticResults.Shapes);
        Assert.Single(dynamicResults.Shapes);
    }

    [Fact]
    public void CollisionDataOutsideTheSupportedWorldLimitsIsRejected()
    {
        Assert.Throws<ArgumentException>(() => CompileWorld(
            32f,
            Box("Hardening/Far", 2_000_000f, 0f, 0f, 1f, 1f, 1f)));
        Assert.Throws<InvalidDataException>(() => CompileWorld(
            1f,
            Box("Hardening/Huge", 0f, 0f, 0f, 200f, 1f, 200f)));
        Assert.Throws<InvalidDataException>(() => CompileWorld(
            0.5f,
            Box("Hardening/Small", 0f, 0f, 0f, 1f, 1f, 1f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DynamicCollisionWorld(8192f));
        Assert.Throws<ArgumentException>(() => new DynamicCollisionWorld(1f).Upsert(
            new CollisionBox(
                9,
                CollisionLayers.CharacterMovement,
                new SimulationVector3(0f, 0f, 0f),
                new SimulationVector3(500f, 1f, 500f),
                new SimulationQuaternion(0f, 0f, 0f, 1f))));
    }

    [Theory]
    [InlineData("development-world-1")]
    [InlineData("development-world-2")]
    public void CommittedCollisionManifestsMatchTheirRecomputedRevision(string worldId)
    {
        var manifest = LoadCommittedManifest(worldId);

        Assert.Equal(manifest.Revision, CollisionWorldCompiler.ComputeManifestRevision(manifest));

        // A manifest whose chunk list changed without a new revision no longer matches.
        manifest.Chunks[0].Sha256 = new string('0', 64);
        Assert.NotEqual(manifest.Revision, CollisionWorldCompiler.ComputeManifestRevision(manifest));
    }

    // The collision compiler and the Unity collision bake write the same text, so the
    // committed file does not depend on which of them ran last.
    [Theory]
    [InlineData("development-world-1")]
    [InlineData("development-world-2")]
    public void CommittedCollisionManifestsAreInTheirOneTextForm(string worldId)
    {
        var committed = StrictContentJson.NormalizeLineEndings(File.ReadAllText(CommittedManifestPath(worldId)));

        Assert.Equal(committed, CollisionWorldManifestJson.Serialize(LoadCommittedManifest(worldId)));
    }

    [Fact]
    public void TheCollisionManifestTextIsStable()
    {
        var manifest = new CollisionWorldManifest
        {
            FormatVersion = 3,
            WorldId = "world",
            Revision = "abc",
            ChunkSize = 32f,
            Chunks =
            [
                new CollisionChunkManifestEntry
                {
                    X = -1,
                    Z = 2,
                    ResourceName = "chunk_n1_p2",
                    Sha256 = "def",
                    MinimumX = -32f,
                    MinimumZ = 64f,
                    MaximumX = 0f,
                    MaximumZ = 96.5f
                }
            ]
        };

        var expected = """
            {
                "FormatVersion": 3,
                "WorldId": "world",
                "Revision": "abc",
                "ChunkSize": 32.0,
                "Chunks": [
                    {
                        "X": -1,
                        "Z": 2,
                        "ResourceName": "chunk_n1_p2",
                        "Sha256": "def",
                        "MinimumX": -32.0,
                        "MinimumZ": 64.0,
                        "MaximumX": 0.0,
                        "MaximumZ": 96.5
                    }
                ]
            }

            """;
        Assert.Equal(
            StrictContentJson.NormalizeLineEndings(expected),
            CollisionWorldManifestJson.Serialize(manifest));

        manifest.Chunks = [];
        Assert.Contains(
            "    \"Chunks\": []\n",
            CollisionWorldManifestJson.Serialize(manifest),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ItemCatalogLimitsFitTheRealtimeProtocolLimits()
    {
        Assert.True(ItemCatalogFormat.MaximumIdentifierLength <= RealtimeProtocolLimits.MaximumDefinitionIdLength);
        Assert.True(ItemCatalogFormat.MaximumTagLength <= RealtimeProtocolLimits.MaximumSlotTagLength);
        Assert.True(ItemCatalogFormat.MaximumAcceptedTagsPerSlot <= RealtimeProtocolLimits.MaximumSlotTags);
        Assert.True(
            ItemCatalogFormat.MaximumEquipmentSlotIdLength
            <= RealtimeProtocolLimits.MaximumEquipmentSlotIdLength);

        // A character's stat sheet carries every stat of the stat catalog by its id.
        Assert.True(GearStatIds.All.Length <= RealtimeProtocolLimits.MaximumCharacterStats);
        Assert.All(GearStatIds.All, statId => Assert.True(statId.Length <= RealtimeProtocolLimits.MaximumIdentifierLength));

        // The committed catalog compiles under these limits.
        Assert.NotEmpty(ItemCatalogTestData.Compile().Definitions);
    }

    [Fact]
    public void WorldManifestLimitsFitTheSnapshotRecord()
    {
        Assert.True(WorldManifestFormat.MaximumHorizontalCoordinate <= RealtimeEntitySnapshot.MaximumHorizontalMeters);
        Assert.True(WorldManifestFormat.MaximumVerticalCoordinate <= RealtimeEntitySnapshot.MaximumVerticalMeters);

        // The record carries the edges of that range exactly, in both directions.
        var edge = RealtimeEntitySnapshot.Quantize(
            1,
            -WorldManifestFormat.MaximumHorizontalCoordinate,
            WorldManifestFormat.MaximumVerticalCoordinate,
            WorldManifestFormat.MaximumHorizontalCoordinate,
            0f,
            true);
        Assert.Equal(
            (-WorldManifestFormat.MaximumHorizontalCoordinate, WorldManifestFormat.MaximumVerticalCoordinate, WorldManifestFormat.MaximumHorizontalCoordinate),
            (edge.PositionX, edge.PositionY, edge.PositionZ));
    }

    [Fact]
    public void ItemCatalogRejectsTagsAndEquipmentSlotIdsLongerThanTheProtocolAllows()
    {
        var longId = "a" + new string('b', ItemCatalogFormat.MaximumTagLength);
        var withLongTag = ItemCatalogTestData.LoadFixtureAuthoring();
        withLongTag.Tags = withLongTag.Tags
            .Append(new ItemCatalogIdentityEntry { Id = longId, DisplayName = "Long Tag" })
            .ToArray();
        var withLongSlot = ItemCatalogTestData.LoadFixtureAuthoring();
        withLongSlot.EquipmentSlots = withLongSlot.EquipmentSlots
            .Append(new ItemEquipmentSlotEntry { Id = longId, DisplayName = "Long Slot", MaximumQuantity = 1 })
            .ToArray();

        var tagError = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(withLongTag));
        var slotError = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(withLongSlot));

        Assert.Contains("tags[", tagError.Message, StringComparison.Ordinal);
        Assert.Contains("equipmentSlots[", slotError.Message, StringComparison.Ordinal);
    }

    private static float StepLength(PlayerMovementState from, PlayerMovementState to)
    {
        var deltaX = to.PositionX - from.PositionX;
        var deltaZ = to.PositionZ - from.PositionZ;
        return MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
    }

    private static float DistanceXz(PlayerMovementState state, float x, float z)
    {
        var deltaX = state.PositionX - x;
        var deltaZ = state.PositionZ - z;
        return MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
    }

    private static string CommittedManifestPath(string worldId)
    {
        return Path.Combine(
            ContentLayout.GeneratedCollisionDirectory(RepositoryPaths.Generated, worldId),
            ContentLayout.CollisionManifestFileName);
    }

    private static CollisionWorldManifest LoadCommittedManifest(string worldId)
    {
        return JsonSerializer.Deserialize<CollisionWorldManifest>(
                File.ReadAllText(CommittedManifestPath(worldId)),
                ManifestJsonOptions)
            ?? throw new InvalidDataException("The committed collision manifest is empty.");
    }

    private static ChunkedStaticCollisionWorld CompileWorld(
        float chunkSize,
        params CollisionBoxAuthoringEntry[] boxes)
    {
        var bake = CollisionWorldCompiler.Compile(new CollisionWorldAuthoringDocument
        {
            FormatVersion = CollisionDataFormat.Version,
            WorldId = "hardening-world",
            ChunkSize = chunkSize,
            Boxes = boxes
        });
        return new ChunkedStaticCollisionWorld(
            bake.Manifest.WorldId,
            bake.Manifest.Revision,
            bake.Manifest.ChunkSize,
            bake.Chunks.Select(chunk => CollisionChunkCodec.Decode(chunk.Data)));
    }

    private static CollisionBoxAuthoringEntry Box(
        string sourcePath,
        float centerX,
        float centerY,
        float centerZ,
        float halfExtentX,
        float halfExtentY,
        float halfExtentZ,
        float rotationX = 0f,
        float rotationY = 0f,
        float rotationZ = 0f,
        float rotationW = 1f)
    {
        return new CollisionBoxAuthoringEntry
        {
            SourcePath = sourcePath,
            LayerMask = CollisionLayers.CharacterMovement,
            CenterX = centerX,
            CenterY = centerY,
            CenterZ = centerZ,
            HalfExtentX = halfExtentX,
            HalfExtentY = halfExtentY,
            HalfExtentZ = halfExtentZ,
            RotationX = rotationX,
            RotationY = rotationY,
            RotationZ = rotationZ,
            RotationW = rotationW
        };
    }
}
