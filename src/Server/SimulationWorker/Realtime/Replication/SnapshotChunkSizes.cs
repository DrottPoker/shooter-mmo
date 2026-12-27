using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Realtime;

// What the chunks of a remote snapshot can cost before they are built. A record's size depends on
// how far its entity id is from the one before it, so the plan budgets with a bound: the ids of a
// view lie between its first and last one, and only so many of the steps between them can be long.
// The bound never undercounts, so a plan stays within its budget.
internal static class SnapshotChunkSizes
{
    // The smallest distance between two ids that needs 1, 2, 3, and 4 bytes beyond the record.
    private static readonly ulong[] IdByteDistances =
    [
        RealtimeProtocol.MaximumDirectEntityIdSteps + 1ul,
        RealtimeProtocol.MaximumDirectEntityIdSteps + 1ul + (1ul << 8),
        RealtimeProtocol.MaximumDirectEntityIdSteps + 1ul + (1ul << 16),
        RealtimeProtocol.MaximumDirectEntityIdSteps + 1ul + (1ul << 24)
    ];

    // The bytes that every chunk holds beside its records: the header, the id of its first record,
    // which has none before it, and at most the room that one more record did not fit.
    private const int ChunkOverheadBytes = RealtimeProtocol.SimulationSnapshotPacketHeaderSize + RealtimeProtocol.MaximumSnapshotIdBytes;
    private const int ChunkRecordBytes = RealtimeProtocol.MaximumUnreliablePacketSize
        - ChunkOverheadBytes
        - RealtimeProtocol.SnapshotRecordSize
        - RealtimeProtocol.MaximumSnapshotIdBytes
        + 1;

    // The most bytes that the chunks of recordCount records take, of entities whose ids lie from
    // firstId to lastId.
    public static int MaximumBytes(int recordCount, ulong firstId, ulong lastId)
    {
        if (recordCount <= 0)
        {
            return 0;
        }

        var records = (long)recordCount * RealtimeProtocol.SnapshotRecordSize;
        foreach (var distance in IdByteDistances)
        {
            records += (long)Math.Min((ulong)recordCount, (lastId - firstId) / distance);
        }

        var chunks = (records + ChunkRecordBytes - 1) / ChunkRecordBytes;
        return checked((int)(records + (chunks * ChunkOverheadBytes)));
    }

    // The most of availableRecords records whose chunks fit byteBudget for certain.
    public static int MaximumRecords(int byteBudget, int availableRecords, ulong firstId, ulong lastId)
    {
        if (availableRecords <= 0 || MaximumBytes(availableRecords, firstId, lastId) <= byteBudget)
        {
            return Math.Max(0, availableRecords);
        }

        var fits = 0;
        var tooMany = availableRecords;
        while (tooMany - fits > 1)
        {
            var middle = fits + ((tooMany - fits) / 2);
            if (MaximumBytes(middle, firstId, lastId) <= byteBudget)
            {
                fits = middle;
            }
            else
            {
                tooMany = middle;
            }
        }

        return fits;
    }
}
