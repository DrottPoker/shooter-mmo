using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The start check of the transitions: the worker loads the collision around every arrival and
// does not start while an arrival has no walkable ground.
public sealed class PlaceArrivalCheckTests
{
    [Fact]
    public void StartupChecksBothEndsOfAOneWayTransitionAndLeavesOnlyTheSpawnWindow()
    {
        var config = RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.OneWay)
        });
        using var streamed = new StreamedTestCollision(new SimulationVector3(0f, 0f, -1f));
        var spawnChunks = streamed.Store.LoadedChunkCount;
        var initialReads = streamed.Reads.Count;

        PlaceArrivalCheck.LoadAndRequireGround(config, streamed.Store);

        var reads = streamed.Reads.Skip(initialReads).ToList();
        Assert.Contains(reads, read => read.X == -2 && read.Z == 2);
        Assert.Contains(reads, read => read.X == 3 && read.Z == -3);
        Assert.Equal(spawnChunks, streamed.Store.LoadedChunkCount);
        Assert.True(streamed.Store.IsAreaLoaded(new SimulationVector3(0f, 0f, -1f)));
        Assert.False(streamed.Store.IsAreaLoaded(new SimulationVector3(-6f, 0f, 9f)));
        Assert.Equal(0, streamed.Store.LoadingChunkCount);
    }

    [Fact]
    public void ArrivalsOnWalkableGroundPassTheStartCheck()
    {
        var config = RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.WestAndEast(PlaceTestLayouts.Gate)
        });

        using var streamed = new StreamedTestCollision(new SimulationVector3(0f, 0f, -1f));
        PlaceArrivalCheck.LoadAndRequireGround(config, streamed.Store);
    }

    [Fact]
    public void AnArrivalWithoutWalkableGroundStopsTheWorkerNamingTheTransitionAndTheEnd()
    {
        var config = RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs, PlaceTestLayouts.Broken)
        });

        using var streamed = new StreamedTestCollision(new SimulationVector3(0f, 0f, -1f));
        var exception = Assert.Throws<InvalidOperationException>(
            () => PlaceArrivalCheck.LoadAndRequireGround(config, streamed.Store));

        Assert.Equal(
            "Transition 'test-broken' has no walkable ground at the arrival of end 1 (-6, 10, -9), so no player could go through it to that end.",
            exception.Message);
    }
}
