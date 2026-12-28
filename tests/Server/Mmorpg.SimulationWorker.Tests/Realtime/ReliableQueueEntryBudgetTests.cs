using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// How many packets the changes of a connection's view may add to its reliable queue: what the mark
// leaves, half of the limit that disconnects a peer.
public sealed class ReliableQueueEntryBudgetTests
{
    [Fact]
    public void TheMarkIsHalfOfTheLimitAndTheLeastLimitHoldsOneBurstUnderIt()
    {
        Assert.Equal(512, ReliableQueueEntryBudget.HighWaterOf(1_024));
        Assert.Equal(
            2 * ReliableQueueEntryBudget.PacketsPerEntry * SimulationInterestManager.MaximumEnteredPerRefresh,
            ReliableQueueEntryBudget.MinimumQueueLimit);
        Assert.Equal(
            ReliableQueueEntryBudget.PacketsPerEntry * SimulationInterestManager.MaximumEnteredPerRefresh,
            ReliableQueueEntryBudget.RoomFor(0, ReliableQueueEntryBudget.HighWaterOf(ReliableQueueEntryBudget.MinimumQueueLimit)));
    }

    [Theory]
    [InlineData(0, 512, 512)]
    [InlineData(256, 512, 256)]
    [InlineData(257, 512, 255)]
    [InlineData(300, 512, 212)]
    [InlineData(511, 512, 1)]
    [InlineData(512, 512, 0)]
    [InlineData(900, 512, 0)]
    [InlineData(0, 100, 100)]
    public void TheRoomIsWhatTheMarkLeaves(int queued, int mark, int expected)
    {
        Assert.Equal(expected, ReliableQueueEntryBudget.RoomFor(queued, mark));
    }

    // The room is read from the peer's queues of every reliable channel together, the number that
    // the peer supervisor judges, and a connection without a peer has no queue to fill.
    [Fact]
    public void TheRoomOfAConnectionFollowsTheQueuesOfItsPeer()
    {
        using var fixture = new RealtimeLoopFixture();
        var player = fixture.ConnectPlayer(1);
        var budget = new ReliableQueueEntryBudget(fixture.Registry, ReliableQueueEntryBudget.HighWaterOf(1_024));
        Assert.Equal(512, budget.PacketRoom(1));

        player.Peer.QueuedReliablePackets[RealtimeProtocol.WorldChannel] = 200;
        player.Peer.QueuedReliablePackets[RealtimeProtocol.OwnerChannel] = 112;
        Assert.Equal(200, budget.PacketRoom(1));

        player.Peer.QueuedReliablePackets[RealtimeProtocol.WorldChannel] = 600;
        Assert.Equal(0, budget.PacketRoom(1));

        Assert.Equal(int.MaxValue, budget.PacketRoom(99));
    }
}
