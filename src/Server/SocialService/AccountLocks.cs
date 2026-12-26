namespace Mmorpg.SocialService;

// A lock for each account that somebody works with right now. Accounts never share one: whoever has the
// first of two locks waits for the second, so with shared locks a short wait for the database spread to
// players who had nothing to do with each other, and grew to seconds.
internal sealed class AccountLocks
{
    private sealed class Entry
    {
        public SemaphoreSlim Turn { get; } = new(1);
        public int Users { get; set; }
    }

    private readonly Dictionary<Guid, Entry> entries = [];

    internal int Count
    {
        get
        {
            lock (entries)
            {
                return entries.Count;
            }
        }
    }

    // Always in the same order, so two callers with the same two accounts cannot wait for each other.
    public async Task RunAsync(Guid first, Guid second, Func<Task> work, CancellationToken ct)
    {
        var (low, high) = first.CompareTo(second) <= 0 ? (first, second) : (second, first);
        var one = await EnterAsync(low, ct);
        try
        {
            var other = low == high ? null : await EnterAsync(high, ct);
            try
            {
                await work();
            }
            finally
            {
                if (other is not null)
                {
                    other.Turn.Release();
                    Leave(high, other);
                }
            }
        }
        finally
        {
            one.Turn.Release();
            Leave(low, one);
        }
    }

    private async Task<Entry> EnterAsync(Guid account, CancellationToken ct)
    {
        Entry? entry;
        lock (entries)
        {
            if (!entries.TryGetValue(account, out entry))
            {
                entries.Add(account, entry = new Entry());
            }

            entry.Users++;
        }

        try
        {
            await entry.Turn.WaitAsync(ct);
            return entry;
        }
        catch
        {
            Leave(account, entry);
            throw;
        }
    }

    private void Leave(Guid account, Entry entry)
    {
        lock (entries)
        {
            if (--entry.Users == 0)
            {
                entries.Remove(account);
            }
        }
    }
}
