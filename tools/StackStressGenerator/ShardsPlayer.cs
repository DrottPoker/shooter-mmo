namespace Mmorpg.Tools.StackStressGenerator;

// The simulation session that a Shard holds for a joined player, on the Shard's lease of
// LeaseEpoch.
internal sealed record ShardsSession(
    Guid Id,
    string Token,
    Guid AccountId,
    Guid CharacterId,
    long BlockRevision,
    long Generation,
    long LeaseEpoch)
{
    private long itemStateRevision;
    private volatile bool hasLeft;

    // Set before its Shard releases it in the middle of a run, so what the Shard sends or hears about
    // it from then on loses nothing.
    public bool HasLeft
    {
        get => hasLeft;
        set => hasLeft = value;
    }

    // The newest one that the Shard has seen; only one operation of a player runs at a time.
    public long ItemStateRevision
    {
        get => Volatile.Read(ref itemStateRevision);
        set => Volatile.Write(ref itemStateRevision, value);
    }
}

// One player: its account, its character, and, once it joined, its session and items.
internal sealed class ShardsPlayer(ShardsAccount account, ShardsSyntheticShard shard)
{
    private volatile ShardsSyntheticShard shard = shard;

    public int Index => account.Index;

    public string AccountToken => account.SessionToken;

    // Where the player plays, or goes to while it moves.
    public ShardsSyntheticShard Shard
    {
        get => shard;
        set => shard = value;
    }

    public Guid CharacterId { get; set; }

    public ShardsSession? Session { get; set; }

    // Null after an operation without a committed answer, until the items are read again.
    public ShardsItemState? Items { get; set; }

    // Nothing in the run spends or earns gold, so it is the same after every move.
    public long Gold { get; set; }

    // Every item operation names the revisions that the one before it left, so a due operation
    // waits here for that answer; the wait is part of its response time. A move to the other group
    // holds it from start to end.
    public SemaphoreSlim ItemGate { get; } = new(1, 1);
}
