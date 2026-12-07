using Mmorpg.GameSimulation;

namespace Mmorpg.Shared.Tests;

public sealed class CollisionRaycastTests
{
    private const float WorldSize = 256f;

    [Fact]
    public void ARayFindsTheEntryThatATestOfEveryShapeFinds()
    {
        var shapes = CreateShapes(new Random(4711));
        var world = CreateWorld(shapes);
        var ordered = shapes.OrderBy(shape => shape.StableId).ToArray();
        var random = new Random(1207);
        var buffer = new CollisionQueryBuffer();
        var found = 0;
        var beyondTheFirstStretch = 0;
        for (var ray = 0; ray < 3000; ray++)
        {
            var origin = new SimulationVector3(Next(random, 0f, WorldSize), Next(random, 0.5f, 30f), Next(random, 0f, WorldSize));
            var direction = new SimulationVector3(Next(random, -1f, 1f), Next(random, -1f, 0.2f), Next(random, -1f, 1f));
            var maximumDistance = Next(random, 1f, 400f);

            var expected = TestEveryShape(ordered, origin, direction, maximumDistance, out var expectedHit, out var expectedShape);
            var actual = CollisionRaycast.TryRaycast(
                world,
                origin,
                direction,
                maximumDistance,
                CollisionLayers.CharacterMovement,
                buffer,
                out var hit,
                out var shape);

            Assert.Equal(expected, actual);
            if (!expected)
            {
                Assert.Null(shape);
                continue;
            }

            found++;
            beyondTheFirstStretch += expectedHit.Distance > CollisionRaycast.FirstStretchLength ? 1 : 0;
            Assert.Equal(expectedShape!.StableId, shape.StableId);
            Assert.Equal(expectedHit.Distance, hit.Distance);
            Assert.Equal(expectedHit.Point, hit.Point);
            Assert.Equal(expectedHit.Normal, hit.Normal);
        }

        // The rays must cover both an entry in the first stretch and one in a later stretch.
        Assert.True(beyondTheFirstStretch >= 100, "entries beyond the first stretch: " + beyondTheFirstStretch);
        Assert.True(found - beyondTheFirstStretch >= 100, "entries in the first stretch: " + (found - beyondTheFirstStretch));
    }

    [Fact]
    public void EqualDistancesKeepTheLowerStableIdInALaterStretch()
    {
        // Two triangles in the same place, 40 m along the ray, in its second stretch.
        var shapes = new List<CollisionShape>
        {
            Floor(9, 100f, 100f),
            Floor(4, 100f, 100f),
            Floor(7, 100f, 100f)
        };
        var world = CreateWorld(shapes);

        Assert.True(CollisionRaycast.TryRaycast(
            world,
            new SimulationVector3(100.5f, 40f, 100.5f),
            new SimulationVector3(0f, -1f, 0f),
            200f,
            CollisionLayers.CharacterMovement,
            new CollisionQueryBuffer(),
            out var hit,
            out var shape));
        Assert.Equal(4UL, shape.StableId);
        Assert.Equal(40f, hit.Distance, 4);
    }

    [Fact]
    public void ALongRayAsksOnlyForTheStretchItEntersIn()
    {
        var world = new RecordingWorld(CreateWorld([Floor(1, 100f, 100f)]));

        // The ray slants down and enters the floor after 10 m of its 500 m.
        Assert.True(CollisionRaycast.TryRaycast(
            world,
            new SimulationVector3(100.5f, 6f, 92.5f),
            new SimulationVector3(0f, -0.6f, 0.8f),
            500f,
            CollisionLayers.CharacterMovement,
            new CollisionQueryBuffer(),
            out var hit));
        Assert.Equal(10f, hit.Distance, 4);
        var query = Assert.Single(world.Queries);
        Assert.True(query.Maximum.Z - query.Minimum.Z <= CollisionRaycast.FirstStretchLength + 0.01f);
        Assert.True(query.Maximum.Y - query.Minimum.Y <= CollisionRaycast.FirstStretchLength + 0.01f);
    }

    [Fact]
    public void ARayThatMeetsNothingAsksInStretchesThatDouble()
    {
        var world = new RecordingWorld(CreateWorld([Floor(1, 100f, 100f)]));

        Assert.False(CollisionRaycast.TryRaycast(
            world,
            new SimulationVector3(10f, 5f, 10f),
            new SimulationVector3(1f, 0f, 0f),
            500f,
            CollisionLayers.CharacterMovement,
            new CollisionQueryBuffer(),
            out _,
            out var shape));
        Assert.Null(shape);

        // 16, 32, 64, 128, and 256 m reach 496 m, and the last stretch the remaining 4 m.
        var ends = world.Queries.Select(query => MathF.Round(query.Maximum.X - 10f)).ToArray();
        Assert.Equal([16f, 48f, 112f, 240f, 496f, 500f], ends);
    }

    private static bool TestEveryShape(
        CollisionShape[] ordered,
        SimulationVector3 origin,
        SimulationVector3 direction,
        float maximumDistance,
        out CollisionRayHit hit,
        out CollisionShape? shape)
    {
        hit = default;
        shape = null;
        var normalized = direction.Normalized();
        foreach (var candidateShape in ordered)
        {
            if ((candidateShape.LayerMask & CollisionLayers.CharacterMovement) == 0
                || !candidateShape.TryRaycast(origin, normalized, maximumDistance, out var candidate)
                || candidate.Distance <= 0f
                || (shape != null && candidate.Distance >= hit.Distance))
            {
                continue;
            }

            hit = candidate;
            shape = candidateShape;
        }

        return shape != null;
    }

    // Upward triangles, some of them twice in the same place under two ids, tilted triangles
    // on another layer, and boxes, spread over the world.
    private static List<CollisionShape> CreateShapes(Random random)
    {
        var shapes = new List<CollisionShape>();
        ulong id = 1;
        for (var index = 0; index < 1500; index++)
        {
            var x = Next(random, 0f, WorldSize - 6f);
            var z = Next(random, 0f, WorldSize - 6f);
            var y = Next(random, 0f, 8f);
            var size = Next(random, 0.5f, 6f);
            var layer = index % 5 == 0 ? CollisionLayers.CombatQueries : CollisionLayers.CharacterMovement;
            var copies = index % 7 == 0 ? 2 : 1;
            var rise = Next(random, 0f, 3f);
            for (var copy = 0; copy < copies; copy++)
            {
                shapes.Add(new CollisionTriangle(
                    id++,
                    layer,
                    new SimulationVector3(x, y, z),
                    new SimulationVector3(x, y + rise, z + size),
                    new SimulationVector3(x + size, y, z)));
            }
        }

        for (var index = 0; index < 300; index++)
        {
            shapes.Add(new CollisionBox(
                id++,
                CollisionLayers.CharacterMovement,
                new SimulationVector3(Next(random, 4f, WorldSize - 4f), Next(random, 0f, 6f), Next(random, 4f, WorldSize - 4f)),
                new SimulationVector3(Next(random, 0.2f, 3f), Next(random, 0.2f, 3f), Next(random, 0.2f, 3f)),
                SimulationQuaternion.Identity));
        }

        return shapes;
    }

    // An upward triangle of 2 m whose corner is at the point, at height 0.
    private static CollisionTriangle Floor(ulong id, float x, float z)
    {
        return new CollisionTriangle(
            id,
            CollisionLayers.CharacterMovement,
            new SimulationVector3(x, 0f, z),
            new SimulationVector3(x, 0f, z + 2f),
            new SimulationVector3(x + 2f, 0f, z));
    }

    private static ChunkedStaticCollisionWorld CreateWorld(List<CollisionShape> shapes)
    {
        var chunk = new CollisionChunk(
            0,
            0,
            new CollisionAabb(
                new SimulationVector3(0f, float.MinValue, 0f),
                new SimulationVector3(WorldSize, float.MaxValue, WorldSize)),
            shapes);
        return new ChunkedStaticCollisionWorld("raycast-test", "revision", WorldSize, [chunk]);
    }

    private static float Next(Random random, float minimum, float maximum)
    {
        return minimum + ((float)random.NextDouble() * (maximum - minimum));
    }

    private sealed class RecordingWorld(ICollisionWorld inner) : ICollisionWorld
    {
        public List<CollisionAabb> Queries { get; } = [];

        public void QueryShapes(CollisionAabb bounds, uint layerMask, CollisionQueryBuffer buffer)
        {
            Queries.Add(bounds);
            inner.QueryShapes(bounds, layerMask, buffer);
        }
    }
}
