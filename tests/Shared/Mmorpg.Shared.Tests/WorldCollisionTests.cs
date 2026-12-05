using Mmorpg.GameSimulation;

namespace Mmorpg.Shared.Tests;

public sealed class WorldCollisionTests
{
    private static readonly MovementSimulationSettings MovementSettings = new(
        30,
        5f,
        720f,
        -24f,
        -2f,
        0f,
        -14f,
        14f,
        -14f,
        14f,
        CharacterCollisionSettings.Default);

    // The form that fills reusable sets plans the same chunks as the one that builds new sets, and
    // once the sets have grown it allocates nothing.
    [Fact]
    public void StreamingPlannerFillsReusableSetsWithTheSameChunksWithoutAllocating()
    {
        var planner = new CollisionChunkStreamingPlanner(32f, 2, 3);
        var anchors = new[]
        {
            new SimulationVector3(1f, 0f, 1f),
            new SimulationVector3(-170f, 3f, 40f),
            new SimulationVector3(-170.5f, 3f, 41f)
        };
        var anchorChunks = anchors.Select(planner.ToChunk).ToList();
        var required = new HashSet<CollisionChunkCoordinate>();
        var retained = new HashSet<CollisionChunkCoordinate>();

        planner.FillChunks(anchorChunks, required, retained);

        Assert.Equal(new CollisionChunkCoordinate(-6, 1), anchorChunks[1]);
        Assert.True(planner.GetRequiredChunks(anchors).SetEquals(required));
        Assert.True(planner.GetRetainedChunks(anchors).SetEquals(retained));
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var pass = 0; pass < 100; pass++)
        {
            planner.FillChunks(anchorChunks, required, retained);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(25 + 25, required.Count);
    }

    [Fact]
    public void CompilerProducesDeterministicVersionedChunks()
    {
        var authoring = CreateAuthoring(Ground());

        var first = CollisionWorldCompiler.Compile(authoring);
        var second = CollisionWorldCompiler.Compile(authoring);

        Assert.Equal(4, first.Chunks.Count);
        Assert.Equal(first.Manifest.Revision, second.Manifest.Revision);
        Assert.All(first.Chunks, chunk =>
        {
            Assert.Equal(chunk.ManifestEntry.Sha256, CollisionWorldCompiler.ComputeSha256Hex(chunk.Data));
            var decoded = CollisionChunkCodec.Decode(chunk.Data);
            Assert.Contains(decoded.Shapes, box =>
                box.StableId == CollisionWorldCompiler.StableIdFromPath("Test/Ground"));
        });
    }

    [Fact]
    public void CompilerCanonicalizesNegativeZeroAcrossRuntimes()
    {
        var negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        var positive = CreateAuthoring(Box(
            "Test/CanonicalZero",
            0f,
            0f,
            0f,
            1f,
            1f,
            1f));
        var negative = CreateAuthoring(Box(
            "Test/CanonicalZero",
            negativeZero,
            0f,
            negativeZero,
            1f,
            1f,
            1f,
            negativeZero,
            negativeZero,
            negativeZero));

        var positiveBake = CollisionWorldCompiler.Compile(positive);
        var negativeBake = CollisionWorldCompiler.Compile(negative);

        Assert.Equal(positiveBake.Manifest.Revision, negativeBake.Manifest.Revision);
        Assert.Equal(positiveBake.Chunks.Count, negativeBake.Chunks.Count);
        for (var index = 0; index < positiveBake.Chunks.Count; index++)
        {
            Assert.Equal(positiveBake.Chunks[index].Data, negativeBake.Chunks[index].Data);
        }
    }

    [Fact]
    public void NearUnitQuaternionPreservesAuthoredBitsAcrossRuntimes()
    {
        var authored = new SimulationQuaternion(
            0.005459484f,
            0.15633918f,
            0.034469824f,
            0.9870867f);

        var normalized = authored.Normalized();

        Assert.Equal(
            BitConverter.SingleToInt32Bits(authored.X),
            BitConverter.SingleToInt32Bits(normalized.X));
        Assert.Equal(
            BitConverter.SingleToInt32Bits(authored.Y),
            BitConverter.SingleToInt32Bits(normalized.Y));
        Assert.Equal(
            BitConverter.SingleToInt32Bits(authored.Z),
            BitConverter.SingleToInt32Bits(normalized.Z));
        Assert.Equal(
            BitConverter.SingleToInt32Bits(authored.W),
            BitConverter.SingleToInt32Bits(normalized.W));
    }

    [Fact]
    public void AuthoritativeCapsuleStopsAtWallWithoutTunneling()
    {
        var world = CompileWorld(
            Ground(),
            Box("Test/Wall", 0f, 1.5f, 2f, 4f, 1.5f, 0.25f));
        var state = PlayerMovementSimulation.CreateInitialState(
            MovementSettings,
            world,
            0f,
            0f,
            0f,
            0f);

        for (var tick = 0; tick < 60; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(tick + 1), 0f, 10f),
                MovementSettings,
                PlayerCarryState.Default,
                world);
        }

        Assert.InRange(state.PositionZ, 1.39f, 1.401f);
        Assert.True(state.IsGrounded);
    }

    [Fact]
    public void AuthoritativeCapsuleClimbsWalkableRamp()
    {
        var world = CompileWorld(
            Ground(),
            Box(
                "Test/Ramp",
                0f,
                0.4f,
                -7f,
                2.5f,
                0.25f,
                4f,
                0.10452846f,
                0f,
                0f,
                0.9945219f));
        var state = PlayerMovementSimulation.CreateInitialState(
            MovementSettings,
            world,
            0f,
            0f,
            -2f,
            180f);

        for (var tick = 0; tick < 30; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(tick + 1), 0f, -13f),
                MovementSettings,
                PlayerCarryState.Default,
                world);
        }

        Assert.True(state.PositionZ < -5f);
        Assert.True(state.PositionY > 0.2f);
        Assert.True(state.IsGrounded);
    }

    [Fact]
    public void WalkableRampHoldsIdleCharacterInPlace()
    {
        var world = CompileWorld(
            Ground(),
            Box(
                "Test/Ramp",
                0f,
                0.4f,
                -7f,
                2.5f,
                0.25f,
                4f,
                0.10452846f,
                0f,
                0f,
                0.9945219f));
        var state = PlayerMovementSimulation.CreateInitialState(
            MovementSettings,
            world,
            0f,
            0f,
            -2f,
            180f);

        for (var tick = 0; tick < 18; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(tick + 1), 0f, -13f),
                MovementSettings,
                PlayerCarryState.Default,
                world);
        }

        var restingX = state.PositionX;
        var restingY = state.PositionY;
        var restingZ = state.PositionZ;
        for (var tick = 0; tick < 60; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                new PlayerMovementInput((uint)(tick + 19), (uint)(tick + 19), null),
                MovementSettings,
                PlayerCarryState.Default,
                world);
        }

        Assert.True(state.IsGrounded);
        Assert.InRange(Math.Abs(state.PositionX - restingX), 0f, 0.0001f);
        Assert.InRange(Math.Abs(state.PositionY - restingY), 0f, 0.0001f);
        Assert.InRange(Math.Abs(state.PositionZ - restingZ), 0f, 0.0001f);

        var queryBuffer = new CollisionQueryBuffer();
        Assert.True(KinematicCharacterMotor.TryFindWalkableGroundSurface(
            world,
            MovementSettings.CharacterCollision,
            new SimulationVector3(state.PositionX, state.PositionY, state.PositionZ),
            0f,
            MovementSettings.CharacterCollision.GroundSnapDistance
                + MovementSettings.CharacterCollision.Radius,
            queryBuffer,
            out var surfaceHeight,
            out var groundNormal));
        var expectedSupportHeight = KinematicCharacterMotor.CalculateCapsuleSupportHeight(
            surfaceHeight,
            groundNormal,
            MovementSettings.CharacterCollision.Radius);
        Assert.InRange(Math.Abs(state.PositionY - expectedSupportHeight), 0f, 0.0001f);
        Assert.True(state.PositionY > surfaceHeight);
    }

    [Fact]
    public void RampAboveSlopeLimitIsNotWalkableGround()
    {
        var world = CompileWorld(Box(
            "Test/SteepRamp",
            0f,
            0.4f,
            -7f,
            2.5f,
            0.25f,
            4f,
            0.4617486f,
            0f,
            0f,
            0.8870108f));
        var queryBuffer = new CollisionQueryBuffer();

        var found = KinematicCharacterMotor.TryFindWalkableGroundSurface(
            world,
            MovementSettings.CharacterCollision,
            new SimulationVector3(0f, 2f, -7f),
            0f,
            4f,
            queryBuffer,
            out _,
            out _);

        Assert.False(found);
    }

    [Fact]
    public void AuthoritativeCapsuleClimbsConfiguredSteps()
    {
        var world = CompileWorld(
            Ground(),
            Box("Test/Step01", -8f, 0.15f, -7f, 1f, 0.15f, 1f),
            Box("Test/Step02", -8f, 0.3f, -5.5f, 1f, 0.3f, 1f),
            Box("Test/Step03", -8f, 0.45f, -4f, 1f, 0.45f, 1f));
        var state = PlayerMovementSimulation.CreateInitialState(
            MovementSettings,
            world,
            -8f,
            0f,
            -9f,
            0f);

        for (var tick = 0; tick < 35; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(tick + 1), -8f, 5f),
                MovementSettings,
                PlayerCarryState.Default,
                world);
        }

        Assert.True(
            state.PositionZ > -5f,
            $"Expected the character to climb the steps, actual position was ({state.PositionX}, {state.PositionY}, {state.PositionZ}).");
        Assert.InRange(state.PositionY, 0.89f, 0.901f);
    }

    // A step down must not push the capsule out of the step it leaves, which threw the
    // character forward at up to three times the walk speed.
    [Theory]
    [InlineData(0.33f, 0.5f)]
    [InlineData(0.25f, 0.6f)]
    [InlineData(0.15f, 0.5f)]
    public void StairsAreWalkedAtWalkSpeedInBothDirections(float rise, float tread)
    {
        const int StepCount = 10;
        const float StairsStartZ = -5f;
        var boxes = new List<CollisionBoxAuthoringEntry> { Ground() };
        for (var index = 0; index < StepCount; index++)
        {
            var top = rise * (index + 1);
            boxes.Add(Box(
                $"Test/Stair{index:00}",
                0f,
                top * 0.5f,
                StairsStartZ + (tread * (index + 0.5f)),
                1f,
                top * 0.5f,
                tread * 0.5f));
        }

        var topHeight = rise * StepCount;
        var stairsEndZ = StairsStartZ + (tread * StepCount);
        boxes.Add(Box("Test/Landing", 0f, topHeight * 0.5f, stairsEndZ + 2f, 1f, topHeight * 0.5f, 2f));
        var world = CompileWorld(boxes.ToArray());

        var down = AssertWalksAtWalkSpeed(world, topHeight, stairsEndZ + 1f, StairsStartZ - 2f, -1);
        Assert.Equal(0f, down.PositionY, 3);
        var up = AssertWalksAtWalkSpeed(world, 0f, StairsStartZ - 2f, stairsEndZ + 1f, 1);
        Assert.Equal(topHeight, up.PositionY, 3);
    }

    // The foot of a ramp is ground beside the capsule's axis: the character rests on it
    // instead of being pushed off it.
    [Fact]
    public void ARampIsWalkedDownAtWalkSpeedOntoTheGround()
    {
        var world = CompileWorld(Ground(), Ramp());

        var state = AssertWalksAtWalkSpeed(world, 1.1f, -9f, -1f, -1);

        Assert.Equal(0f, state.PositionY, 3);
    }

    // A wall beside a descent blocks at every height, so it never holds the character up.
    [Fact]
    public void ADescentAlongAWallFollowsTheRamp()
    {
        var world = CompileWorld(
            Ground(),
            Ramp(),
            Box("Test/SideWall", 1.25f, 2f, -7f, 0.25f, 2f, 5f));
        var state = PlayerMovementSimulation.CreateInitialState(MovementSettings, world, 0.5f, 1.1f, -9f, 0f);
        var buffer = new CollisionQueryBuffer();

        for (var tick = 0; tick < 40; tick++)
        {
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(tick + 1), 3f, -2f),
                MovementSettings,
                PlayerCarryState.Default,
                world);

            Assert.True(state.IsGrounded, $"Left the ground at tick {tick}.");
            Assert.True(state.PositionX <= 0.651f, $"Entered the wall at tick {tick}: x = {state.PositionX}.");
            Assert.True(
                KinematicCharacterMotor.TryFindWalkableGround(
                    world,
                    MovementSettings.CharacterCollision,
                    state.Position,
                    0.01f,
                    0.01f,
                    buffer,
                    out _,
                    out _),
                $"Stood off the ground at tick {tick}: ({state.PositionX}, {state.PositionY}, {state.PositionZ}).");
        }

        Assert.True(state.PositionZ > -5f, $"Stopped at z = {state.PositionZ}.");
    }

    [Fact]
    public void DynamicCollisionWorldUpdatesSpatialMemberships()
    {
        var world = new DynamicCollisionWorld(8f);
        var box = Box("Dynamic/Door", 1f, 1f, 1f, 0.5f, 1f, 0.5f).ToCollisionBox();
        world.Upsert(box);
        var buffer = new CollisionQueryBuffer();
        world.QueryShapes(
            new CollisionAabb(
                new SimulationVector3(0f, 0f, 0f),
                new SimulationVector3(2f, 2f, 2f)),
            CollisionLayers.CharacterMovement,
            buffer);
        Assert.Single(buffer.Shapes);

        world.Upsert(Box("Dynamic/Door", 20f, 1f, 20f, 0.5f, 1f, 0.5f).ToCollisionBox());
        buffer.Clear();
        world.QueryShapes(
            new CollisionAabb(
                new SimulationVector3(0f, 0f, 0f),
                new SimulationVector3(2f, 2f, 2f)),
            CollisionLayers.CharacterMovement,
            buffer);
        Assert.Empty(buffer.Shapes);

        Assert.True(world.Remove(box.StableId));
        Assert.Equal(0, world.Count);
    }

    [Fact]
    public void StaticCollisionChunksCanBeLoadedAndUnloadedForStreaming()
    {
        var bake = CollisionWorldCompiler.Compile(CreateAuthoring(Ground()));
        var chunks = bake.Chunks
            .Select(chunk => CollisionChunkCodec.Decode(chunk.Data))
            .ToArray();
        var world = new ChunkedStaticCollisionWorld(
            bake.Manifest.WorldId,
            bake.Manifest.Revision,
            bake.Manifest.ChunkSize,
            chunks);
        var positiveChunk = chunks.Single(chunk => chunk.X == 0 && chunk.Z == 0);
        var queryBounds = new CollisionAabb(
            new SimulationVector3(1f, -1f, 1f),
            new SimulationVector3(2f, 1f, 2f));
        var buffer = new CollisionQueryBuffer();

        Assert.True(world.UnloadChunk(0, 0));
        world.QueryShapes(queryBounds, CollisionLayers.CharacterMovement, buffer);
        Assert.Empty(buffer.Shapes);

        Assert.True(world.TryLoadChunk(positiveChunk));
        buffer.Clear();
        world.QueryShapes(queryBounds, CollisionLayers.CharacterMovement, buffer);
        Assert.Single(buffer.Shapes);
    }

    // Walks straight along Z and checks every tick: grounded, never faster than the walk
    // speed, and the height only changes in the direction of the walk.
    private static PlayerMovementState AssertWalksAtWalkSpeed(
        ChunkedStaticCollisionWorld world,
        float startY,
        float startZ,
        float endZ,
        int heightDirection)
    {
        const float WalkStep = 5f / 30f;
        var state = PlayerMovementSimulation.CreateInitialState(MovementSettings, world, 0f, startY, startZ, 0f);
        var ticks = 0;
        while (MathF.Abs(state.PositionZ - endZ) > 0.01f && ticks < 600)
        {
            var before = state;
            state = PlayerMovementSimulation.Step(
                state,
                Toward((uint)(ticks + 1), 0f, endZ),
                MovementSettings,
                PlayerCarryState.Default,
                world);
            ticks++;
            var at = $"tick {ticks} at ({state.PositionX}, {state.PositionY}, {state.PositionZ})";
            Assert.True(state.IsGrounded, $"Left the ground, {at}.");
            Assert.True(
                MathF.Abs(state.PositionZ - before.PositionZ) <= WalkStep + 0.001f,
                $"Moved {MathF.Abs(state.PositionZ - before.PositionZ)} m in one tick, {at}.");
            Assert.True(
                (state.PositionY - before.PositionY) * heightDirection >= -0.001f,
                $"The height went the wrong way from {before.PositionY}, {at}.");
        }

        var expectedTicks = MathF.Abs(endZ - startZ) / WalkStep;
        Assert.InRange(ticks, expectedTicks - 1f, expectedTicks + 1f);
        return state;
    }

    // A 12 degree ramp that rises toward -Z and meets the ground near Z -4.
    private static CollisionBoxAuthoringEntry Ramp()
    {
        return Box("Test/Ramp", 0f, 0.4f, -7f, 2.5f, 0.25f, 4f, 0.10452846f, 0f, 0f, 0.9945219f);
    }

    // Every tick names the same one-waypoint path, so the character keeps walking to it.
    private static PlayerMovementInput Toward(uint sequence, float x, float z)
    {
        return new PlayerMovementInput(
            sequence,
            sequence,
            new MovementPath(1, [new SimulationVector3(x, 0f, z)]));
    }

    private static ChunkedStaticCollisionWorld CompileWorld(
        params CollisionBoxAuthoringEntry[] boxes)
    {
        var bake = CollisionWorldCompiler.Compile(CreateAuthoring(boxes));
        return new ChunkedStaticCollisionWorld(
            bake.Manifest.WorldId,
            bake.Manifest.Revision,
            bake.Manifest.ChunkSize,
            bake.Chunks.Select(chunk => CollisionChunkCodec.Decode(chunk.Data)));
    }

    private static CollisionWorldAuthoringDocument CreateAuthoring(
        params CollisionBoxAuthoringEntry[] boxes)
    {
        return new CollisionWorldAuthoringDocument
        {
            FormatVersion = CollisionDataFormat.Version,
            WorldId = "development-world-1",
            ChunkSize = 32f,
            Boxes = boxes
        };
    }

    private static CollisionBoxAuthoringEntry Ground()
    {
        return Box("Test/Ground", 0f, -0.25f, 0f, 15f, 0.25f, 15f);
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
