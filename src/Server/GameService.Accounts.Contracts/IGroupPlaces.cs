namespace Mmorpg.GameService.Accounts.Contracts;

// Where the character of a login is in the World, or its body when the player just left it.
public sealed record CharacterPlace(
    Guid AccountSessionId,
    Guid AccountId,
    string CharacterName,
    string ShardId,
    string ShardName);

// What the directory asks a group about who plays there, each question in a transaction of the
// group's own. Exactly one implementation is registered.
public interface IGroupPlaces
{
    // The places of the logins whose simulation session is live, one per login at most. A login
    // with a place is held: the clock does not end it.
    Task<IReadOnlyList<CharacterPlace>> ReadPlacesAsync(
        IReadOnlyCollection<Guid> accountSessionIds,
        CancellationToken cancellationToken);

    // The logins among the given ones that a simulation session or a join ticket still names, live
    // or ended. Retention keeps them, so an ended login can be looked up as long as its history.
    Task<IReadOnlySet<Guid>> FindNamedLoginsAsync(
        IReadOnlyCollection<Guid> accountSessionIds,
        CancellationToken cancellationToken);

    // The ids of the Shards whose worker answers, in order.
    Task<IReadOnlyList<string>> ReadOnlineShardIdsAsync(CancellationToken cancellationToken);
}
