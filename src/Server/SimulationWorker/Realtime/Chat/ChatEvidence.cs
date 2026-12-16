using Mmorpg.GameProtocol;

namespace Mmorpg.SimulationWorker.Realtime;

// Private to the worker. Only a recipient can resolve an id to a sender.
internal sealed class ChatEvidence(TimeProvider time)
{
    internal sealed class Entry(RealtimeChatMessage message, Guid sender, DateTimeOffset sentAt, long timestamp)
    {
        public RealtimeChatMessage Message { get; } = message;
        public Guid Sender { get; } = sender;
        public DateTimeOffset SentAt { get; } = sentAt;
        public long Timestamp { get; } = timestamp;
        public List<Guid> Recipients { get; } = [];
        public int Bytes => 256 + 2 * (Message.Name.Length + Message.Text.Length) + 16 * Recipients.Capacity;
    }

    private const int MaxEntries = 4096;
    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly Queue<Entry> order = [];
    private readonly Dictionary<Guid, Entry> byId = [];
    private int bytes;

    public Entry Begin(RealtimeChatMessage message, Guid sender)
    {
        var entry = new Entry(message, sender, time.GetUtcNow(), time.GetTimestamp());
        byId.Add(message.MessageId, entry);
        order.Enqueue(entry);
        bytes += entry.Bytes;
        Prune();
        return entry;
    }

    public void Delivered(Entry entry, Guid recipient)
    {
        if (byId.ContainsKey(entry.Message.MessageId))
        {
            var previous = entry.Bytes;
            entry.Recipients.Add(recipient);
            bytes += entry.Bytes - previous;
            if (bytes > MaxBytes)
            {
                Prune();
            }
        }
    }

    public Guid? SenderOf(Guid messageId, Guid recipient)
    {
        Prune();
        return byId.TryGetValue(messageId, out var entry) && entry.Recipients.Contains(recipient)
            ? entry.Sender
            : null;
    }

    public void Prune()
    {
        while (order.TryPeek(out var oldest)
            && (bytes > MaxBytes || order.Count > MaxEntries || time.GetElapsedTime(oldest.Timestamp) >= TimeSpan.FromMinutes(5)))
        {
            byId.Remove(order.Dequeue().Message.MessageId);
            bytes -= oldest.Bytes;
        }
    }

    public void Clear()
    {
        byId.Clear();
        order.Clear();
        bytes = 0;
    }
}
