namespace Mmorpg.GameService.Accounts.Contracts;

// An item that has moved between groups, or its end record. Of all copies of an item the one with
// the highest count is the true one, and with the same count the end record is.
public sealed record ItemCopy(Guid ItemId, int MoveCount, bool HasEnded)
{
    public bool IsNewerThan(ItemCopy other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return MoveCount > other.MoveCount || (MoveCount == other.MoveCount && HasEnded && !other.HasEnded);
    }
}

// An item in a package. Only the quantity of a stack can be followed, because stacks are split and
// merged.
public sealed record PackedItem(Guid ItemId, string DefinitionId, bool IsStack, int Quantity, int MoveCount);

// What a package holds that can be counted.
public sealed record PackageContents(Guid MoveId, long Currency, IReadOnlyList<PackedItem> Items);

// What the opening check asks a group about items. Every method may be repeated. Exactly one
// implementation is registered.
public interface IGroupItems
{
    // The items here that have moved between groups, and the end records of such items: all items
    // first and then all records, each by id. After is the last one of the page before.
    Task<IReadOnlyList<ItemCopy>> ReadMovedAsync(ItemCopy? after, int maximum, CancellationToken cancellationToken);

    // The copies and the end records that the group has of these items, however often they moved.
    Task<IReadOnlyList<ItemCopy>> FindAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken);

    // Takes every copy that is older than the given one out of the game, wherever it lies, and keeps
    // it where support can see it. What lies in a bag that is taken goes to the Recovery Storage of its character.
    // Returns how many copies it took.
    Task<int> SetAsideOlderAsync(IReadOnlyCollection<ItemCopy> items, CancellationToken cancellationToken);

    // What the packages hold that the group keeps for these moves.
    Task<IReadOnlyList<PackageContents>> ReadPackagesAsync(
        IReadOnlyCollection<Guid> moveIds,
        CancellationToken cancellationToken);
}
