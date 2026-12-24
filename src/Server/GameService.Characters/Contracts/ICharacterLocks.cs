using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// Row locks on characters for other modules, always in the caller's transaction.
// Placement locks FOR UPDATE to change who plays a character. Item mutations lock FOR
// NO KEY UPDATE, which conflicts with placement but not with each other's key reads.
public interface ICharacterLocks
{
    // Adds the lock of an active character owned by the account, FOR UPDATE, to the caller's batch.
    // Its result is the character id, or null when no such character exists.
    PostgresBatchResult<Guid?> AddLockOwnedActiveForUpdate(
        PostgresBatch batch,
        Guid accountId,
        Guid characterId);

    // Locks the character FOR UPDATE whether or not it is deleted.
    Task LockForUpdateAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);

    // Locks the character FOR KEY SHARE, as a new row that refers to it does. A transaction that
    // writes such a row after it locked something behind the character takes this lock first.
    Task LockForReferenceAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);

    // Locks an active character FOR NO KEY UPDATE and returns its account id, or null
    // when the character does not exist or is deleted.
    Task<Guid?> LockActiveForItemMutationAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);

    // Adds the same lock to the caller's batch, whose result is the account id or null once the
    // batch ran, so the lock can share a round trip with the caller's statements.
    PostgresBatchResult<Guid?> AddLockActiveForItemMutation(PostgresBatch batch, Guid characterId);

    // Adds the lock of the active characters among the ids, FOR NO KEY UPDATE in ascending id
    // order, to the caller's batch, whose result is each locked character's account id.
    PostgresBatchResult<IReadOnlyDictionary<Guid, Guid>> AddLockActiveForItemMutation(
        PostgresBatch batch,
        IReadOnlyCollection<Guid> characterIds);
}
