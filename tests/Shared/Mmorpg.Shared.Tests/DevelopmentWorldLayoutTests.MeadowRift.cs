using Mmorpg.GameSimulation;

namespace Mmorpg.Shared.Tests;

public sealed partial class DevelopmentWorldLayoutTests
{
    // One planned click per crossing. In order from north to south: chasm, spring,
    // raised river bridge, ford. Check the actual walk across the middle of each.
    [Theory]
    [InlineData(17f, 33f, 1741f, 4f, 25f, 4f, 0f)]
    [InlineData(35f, 53f, 1747f, 4f, 43f, 3.5f, 0.15f)]
    [InlineData(33f, 53f, 1721f, 2f, 43f, 2.5f, 0f)]
    [InlineData(33f, 55f, 1711f, 2f, 43f, 1f, 0.65f)]
    public void MeadowRiftCrossingsFollowTheirDeckOrBed(float from, float to, float z, float floor, float middle, float height, float depth)
    {
        var world = DevelopmentWorld2.Value;
        var start = new SimulationVector3(from, floor, z);
        var (plan, _) = AssertReached(TestWorld, world, "rift crossing", start, new SimulationVector3(to, floor, z));
        var crossed = false;
        var buffer = new CollisionQueryBuffer();
        FollowEveryTick(SettingsFor(TestWorld), start, plan, state =>
        {
            if (MathF.Abs(state.PositionX - middle) < 0.2f)
            {
                crossed = true;
                Assert.InRange(state.PositionZ, z - 1f, z + 1f);
                Assert.Equal(height, state.PositionY, 2);
                Assert.Equal(depth > 0f, WaterRules.TryGetDepth(world, state.Position, buffer, out var actual));
                Assert.Equal(depth, actual, 2);
            }
        });
        Assert.True(crossed);
    }

    [Theory]
    [InlineData(5.5f, 1717f, 15f, 4f, 1735f)]
    [InlineData(82.5f, 1721f, 73f, 4f, 1735f)]
    [InlineData(82.5f, 1721f, 63f, 4f, 1693f)]
    [InlineData(5.5f, 1717f, 31f, 2f, 1695f)]
    public void MeadowRiftRoutesReachBothGalleriesAndTheSink(float fromX, float fromZ, float x, float y, float z)
    {
        AssertReached(TestWorld, DevelopmentWorld2.Value, "rift gallery", new SimulationVector3(fromX, 2f, fromZ), new SimulationVector3(x, y, z));
    }

    // The openings are 77 m apart, beyond the planner's 64 m search. Cross in two clicks.
    [Theory]
    [InlineData(5.5f, 1717f, 82.5f, 1721f)]
    [InlineData(82.5f, 1721f, 5.5f, 1717f)]
    public void MeadowRiftConnectsTheOpeningsOverTheBridge(float x, float z, float toX, float toZ)
    {
        var world = DevelopmentWorld2.Value;
        var (_, deck) = AssertReached(TestWorld, world, "river bridge", new SimulationVector3(x, 2f, z), new SimulationVector3(43f, 2.5f, 1721f));
        AssertReached(TestWorld, world, "other opening", deck.Position, new SimulationVector3(toX, 2f, toZ));
    }
}
