using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The start check of the transitions: the worker loads the collision around every arrival and
// does not start while an arrival has no walkable ground.
public sealed class PlaceArrivalCheckTests
{
    [Fact]
    public void TheCollisionLoadsBeforeStartAroundEveryArrivalInTransitionAndEndOrder()
    {
        var places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs, PlaceTestLayouts.Broken);

        Assert.Equal(
            [
                new SimulationVector3(6f, 0f, -9f),
                new SimulationVector3(-6f, 0f, 9f),
                new SimulationVector3(6f, 0f, 9f),
                new SimulationVector3(-6f, 10f, -9f)
            ],
            PlaceArrivalCheck.Positions(places));
    }

    [Fact]
    public void ArrivalsOnWalkableGroundPassTheStartCheck()
    {
        var config = RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.WestAndEast(PlaceTestLayouts.Gate)
        });

        PlaceArrivalCheck.RequireGround(config, CollisionTestWorldFactory.Create());
    }

    [Fact]
    public void AnArrivalWithoutWalkableGroundStopsTheWorkerNamingTheTransitionAndTheEnd()
    {
        var config = RealtimeServerHarness.CreateConfig(27015, new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs, PlaceTestLayouts.Broken)
        });

        var exception = Assert.Throws<InvalidOperationException>(
            () => PlaceArrivalCheck.RequireGround(config, CollisionTestWorldFactory.Create()));

        Assert.Equal(
            "Transition 'test-broken' has no walkable ground at the arrival of end 1 (-6, 10, -9), so no player could go through it to that end.",
            exception.Message);
    }
}
