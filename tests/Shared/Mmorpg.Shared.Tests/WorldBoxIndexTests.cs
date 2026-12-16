using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Shared.Tests;

public sealed class WorldBoxIndexTests
{
    [Fact]
    public void IndicesKeepManifestOrderAndInclusiveEdgesAtCapacity()
    {
        var places = new WorldPlaceDocument[WorldManifestFormat.MaximumPlaces];
        var transitions = new WorldTransitionDocument[WorldManifestFormat.MaximumTransitions];
        for (var index = 0; index < transitions.Length; index++)
        {
            // Permute the two axes so neither spatial order resembles the source.
            var x = ((index * 17 % 32) - 16) * 512f;
            var z = ((index / 32 * 23 % 32) - 16) * 512f;
            places[index] = new WorldPlaceDocument
            {
                bounds = new WorldBoundsDocument { minimumX = x, maximumX = x + 64, minimumZ = z, maximumZ = z + 64 }
            };
            transitions[index] = new WorldTransitionDocument
            {
                ends = [End(x, z, 0), index % 3 == 0 ? new WorldTransitionEndDocument { arrivalOnly = true } : End(x, z, 5)]
            };
        }

        var rooms = WorldBoxIndex.Places(places);
        var ways = WorldBoxIndex.Transitions(transitions);
        var nearby = new List<int>();
        for (var index = 0; index < transitions.Length; index++)
        {
            var bounds = places[index].bounds;
            var x = bounds.minimumX;
            var z = bounds.minimumZ;
            Assert.Equal(index, rooms.Find(x, 0, z));
            Assert.Equal(index, rooms.Find(x + 64, 0, z + 64));
            Assert.Equal(-1, rooms.Find(x - 1, 0, z));
            foreach (var y in new[] { -1, 0, 2, 3, 5, 7, 8 })
            {
                var expected = WorldPlaces.TryFindTransitionEnd(transitions, x + 2, y, z + 1, out var transition, out var end);
                Assert.Equal(expected, ways.TryFindTransitionEnd(x + 2, y, z + 1, out var actualTransition, out var actualEnd));
                Assert.Equal((transition, end), (actualTransition, actualEnd));
            }

            nearby.Clear();
            ways.CollectNear(x - 15, z + 16, 15, nearby);
            Assert.Equal(index % 3 == 0 ? 1 : 2, nearby.Count);
            Assert.Contains(index * 2, nearby);
        }
    }

    [Fact]
    public void QueriesAreAllocationFreeAndClickTiesPreferTheFirstSource()
    {
        var areas = new WorldBoxIndex([
            new WorldBoxIndex.Box(1, -2f, 0f, 0f, 2f, -2f, 0f),
            new WorldBoxIndex.Box(0, 0.05f, 2f, 0f, 2f, -2f, 0f)
        ]);
        Assert.Equal(0, areas.Find(0f, 0f, 0f, 0.05f));
        Assert.Equal(1, areas.Find(0f, 0f, 0f));
        var nearby = new List<int>(2);
        areas.CollectNear(0, 0, 1, nearby);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var sum = 0;
        for (var i = 0; i < 10_000; i++)
        {
            nearby.Clear();
            areas.CollectNear(0, 0, 1, nearby);
            sum += areas.Find(0, 0, 0) + nearby.Count;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(30_000, sum);
        Assert.Equal(0, allocated);
    }

    private static WorldTransitionEndDocument End(float x, float z, float y) => new()
    {
        volume = new WorldVolumeDocument
        {
            minimumX = x,
            maximumX = x + 2,
            minimumY = y,
            maximumY = y + 2,
            minimumZ = z,
            maximumZ = z + 1
        }
    };
}
