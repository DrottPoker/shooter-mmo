using Mmorpg.GameService.Items.Transactions;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Contracts;

// The lock facet of an item transaction. Handlers lock the advisory key first, then
// character states, then the corpse row, then the mutation scope.
public sealed class ItemTransactionLocks
{
    private readonly ItemTransactionSession session;
    private readonly ItemActorAuthority authority;
    private readonly CharacterItemStateLocks characterStates;
    private readonly ItemMutationScopeLocks mutationScope;

    internal ItemTransactionLocks(
        ItemTransactionSession session,
        ItemActorAuthority authority,
        CharacterItemStateLocks characterStates,
        ItemMutationScopeLocks mutationScope)
    {
        this.session = session;
        this.authority = authority;
        this.characterStates = characterStates;
        this.mutationScope = mutationScope;
    }

    public Task<IReadOnlyDictionary<Guid, LockedCharacterState>> LockCharacterStatesAsync(
        IEnumerable<CharacterLockRequest> requests,
        CancellationToken cancellationToken)
    {
        return characterStates.LockAsync(session, authority, requests, cancellationToken);
    }

    public Task<LockedCharacterState> LockCharacterStateForIdempotentEventAsync(
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return characterStates.LockForEventAsync(session, authority, characterId, cancellationToken);
    }

    // Only for a character that the operation refers to and does not change.
    public Task LockCharacterReferenceAsync(Guid characterId, CancellationToken cancellationToken)
    {
        return characterStates.LockReferenceAsync(session, characterId, cancellationToken);
    }

    // Locks the characters and then the mutation scope, as the two calls after each other do, in
    // two round trips for a scope without a Bag. addReads adds the handler's reads of the locked
    // state to the last one; it also learns what the discovery found, and its results are the
    // method's. A statement may not write here, because the handler's checks come after it.
    internal async Task<TReads> LockCharacterStatesAndScopeAsync<TReads>(
        IEnumerable<CharacterLockRequest> requests,
        IEnumerable<Guid> itemIds,
        IEnumerable<Guid> containerIds,
        Func<PostgresBatch, ItemMutationScope, TReads> addReads,
        CancellationToken cancellationToken)
    {
        ItemMutationScope? scope = null;
        await characterStates.LockAsync(
            session,
            authority,
            requests,
            cancellationToken,
            batch => scope = mutationScope.AddDiscovery(batch, itemIds, containerIds));
        return await mutationScope.LockAsync(
            new PostgresBatch(session.Scope),
            scope!,
            addReads,
            cancellationToken);
    }

    public Task LockMutationScopeAsync(
        IEnumerable<Guid> itemIds,
        IEnumerable<Guid> containerIds,
        CancellationToken cancellationToken)
    {
        return mutationScope.LockMutationScopeAsync(itemIds, containerIds, cancellationToken);
    }
}
