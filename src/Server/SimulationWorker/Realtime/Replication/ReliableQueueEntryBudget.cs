namespace Mmorpg.SimulationWorker.Realtime;

// How many reliable packets the changes of a connection's view may queue now, which keeps the
// interest manager free of the transport. The count is the reliable packets that wait in the
// peer's queues, the number that the peer supervisor judges against
// Admission:MaxReliableQueuedPackets, and what enters and leaves the view and the states of what
// comes into detail may fill the queue only up to a high-water mark.
//
// The mark is half of the limit: 512 of 1,024. The other half is for everything else that is
// reliable at that time: the join's own messages, the combat events and far states of the same
// tick, and the answers to what the player does. A mark of three quarters would leave 256 packets,
// one burst, for all of it; a quarter would hold one burst under the mark and no more, so a client
// that is slightly behind would never get a whole one.
internal sealed class ReliableQueueEntryBudget(RealtimePeerRegistry peers, int highWater)
{
    // The reliable packets that one entity entering a view costs: its spawn and, for a combatant,
    // its combatant state.
    public const int PacketsPerEntry = 2;

    // The share of Admission:MaxReliableQueuedPackets that the view may fill, as a divisor: half.
    public const int HighWaterDivisor = 2;

    // The smallest Admission:MaxReliableQueuedPackets whose mark holds one whole burst of entries:
    // 512 for a mark of 256 packets, the 128 entities of a burst at 2 packets each.
    public const int MinimumQueueLimit =
        HighWaterDivisor * PacketsPerEntry * SimulationInterestManager.MaximumEnteredPerRefresh;

    // The mark for a queue limit.
    public static int HighWaterOf(int maxReliableQueuedPackets)
    {
        return maxReliableQueuedPackets / HighWaterDivisor;
    }

    // The packets that fit in the queue below the mark when it holds queued packets: none at or
    // over the mark.
    public static int RoomFor(int queued, int highWater)
    {
        return Math.Max(0, highWater - queued);
    }

    // The packets that the changes of the connection's view may queue now; without a bound for a
    // connection without a peer, which has no queue to fill.
    public int PacketRoom(int connectionId)
    {
        if (!peers.TryGetContext(connectionId, out var context)
            || !peers.TryGetCurrentPeer(context, out var peer))
        {
            return int.MaxValue;
        }

        return RoomFor(RealtimeReliableChannels.QueuedPackets(peer), highWater);
    }
}
