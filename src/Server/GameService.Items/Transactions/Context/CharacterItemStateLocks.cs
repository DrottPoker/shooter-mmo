using System.Diagnostics;
using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using static Mmorpg.GameService.Items.ItemTransactionRejection;

namespace Mmorpg.GameService.Items.Transactions;

// Character and character item state locks with their revision, ownership, and
// simulation character checks. Stateless; lock waits are recorded as character_state
// and character_event.
internal sealed class CharacterItemStateLocks(
    ICharacterLocks characterLocks,
    ISimulationPresence simulationPresence,
    ItemOperationsMetrics? operationsMetrics = null)
{
    private readonly ICharacterLocks characterLocks = characterLocks;

    private readonly ISimulationPresence simulationPresence = simulationPresence;

    private readonly ItemOperationsMetrics? operationsMetrics = operationsMetrics;

    public Task LockReferenceAsync(
        ItemTransactionSession session,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return characterLocks.LockForReferenceAsync(session.Scope, characterId, cancellationToken);
    }

    // Locks the active characters through the Characters contract, then their item
    // states, each in ascending id order (S26), and checks offline access (S27). The reads that
    // addReads adds follow the locks in the same round trip; the caller uses their results only
    // when no check rejected.
    public async Task<IReadOnlyDictionary<Guid, LockedCharacterState>> LockAsync(
        ItemTransactionSession session,
        ItemActorAuthority authority,
        IEnumerable<CharacterLockRequest> requests,
        CancellationToken cancellationToken,
        Action<PostgresBatch>? addReads = null)
    {
        var requested = requests
            .GroupBy(request => request.CharacterId)
            .Select(group =>
            {
                var revisions = group
                    .Where(request => request.ExpectedRevision is not null)
                    .Select(request => request.ExpectedRevision!.Value)
                    .Distinct()
                    .ToArray();
                if (revisions.Length > 1)
                {
                    Reject(
                        ItemTransactionErrorCodes.ItemStateConflict,
                        $"Character '{group.Key}' has conflicting expected revisions.");
                }

                return new CharacterLockRequest(
                    group.Key,
                    revisions.Length == 0 ? null : revisions[0]);
            })
            .OrderBy(request => request.CharacterId)
            .ToArray();

        if (requested.Length == 0)
        {
            if (addReads is not null)
            {
                throw new ArgumentException("Reads follow a character lock.", nameof(addReads));
            }

            return new Dictionary<Guid, LockedCharacterState>();
        }

        if (requested.Any(request => request.CharacterId == Guid.Empty))
        {
            Reject(
                ItemTransactionErrorCodes.ItemNotFound,
                "A character id is required.");
        }

        var lockStarted = Stopwatch.GetTimestamp();
        LockedCharacterState[] rows;
        try
        {
            // Characters are locked first and item states second, each in ascending
            // character order, so every multi-character mutation locks in one order. The second
            // statement leaves out a deleted character, whose item state is never locked.
            var characterIds = requested.Select(request => request.CharacterId).ToArray();
            var locks = new PostgresBatch(session.Scope);
            var lockedCharacters = characterLocks.AddLockActiveForItemMutation(locks, characterIds);
            var lockedStates = locks.Query<LockedCharacterState>(
                $"""
                select
                    state.character_id as "CharacterId",
                    state.revision as "Revision",
                    state.carried_weight as "CarriedWeight",
                    state.base_carry_capacity as "BaseCarryCapacity",
                    state.carry_capacity as "CarryCapacity",
                    state.permanent_inventory_container_id as "PermanentInventoryContainerId",
                    state.bank_container_id as "BankContainerId",
                    state.recovery_storage_container_id as "RecoveryStorageContainerId"
                from character_item_states state
                join {CharactersSql.ActiveCharacters} character on character.id = state.character_id
                where state.character_id = any(@CharacterIds)
                order by state.character_id
                for update of state;
                """,
                new { CharacterIds = characterIds });
            addReads?.Invoke(locks);
            await locks.ExecuteAsync(cancellationToken);
            var accountIds = lockedCharacters.Value;
            rows = lockedStates.Value.Where(row => accountIds.ContainsKey(row.CharacterId)).ToArray();
            foreach (var row in rows)
            {
                row.AccountId = accountIds[row.CharacterId];
            }
        }
        finally
        {
            operationsMetrics?.RecordLockWait(
                "character_state",
                Stopwatch.GetElapsedTime(lockStarted));
        }

        if (rows.Length != requested.Length)
        {
            await RejectMovedAwayAsync(
                session, authority, requested.Select(request => request.CharacterId).ToArray(), cancellationToken);
            Reject(
                ItemTransactionErrorCodes.ItemNotFound,
                "One or more character item states were not found.");
        }

        var expectedByCharacter = requested.ToDictionary(request => request.CharacterId);
        foreach (var row in rows)
        {
            authority.EnsureAccountAuthority(row.AccountId);
            var expected = expectedByCharacter[row.CharacterId].ExpectedRevision;
            if (session.Actor.Authority != ItemTransactionAuthority.System && expected is null)
            {
                Reject(
                    ItemTransactionErrorCodes.ItemStateConflict,
                    session.Actor.Authority == ItemTransactionAuthority.SimulationWorker
                        ? "Simulation-authorized item operations require an expected character revision."
                        : "Account-authorized item operations require an expected character revision.");
            }

            if (expected is not null && row.Revision != expected.Value)
            {
                Reject(
                    ItemTransactionErrorCodes.ItemStateConflict,
                    $"Character item state '{row.CharacterId}' changed before the operation committed.");
            }

            if (session.Actor.Authority == ItemTransactionAuthority.SimulationWorker
                && session.Actor.Simulation!.CharacterId != row.CharacterId)
            {
                Reject(
                    ItemTransactionErrorCodes.SimulationSessionInvalid,
                    "The item state does not belong to the active simulation character.");
            }
        }

        if (session.Actor.RequiresOfflineCharacter)
        {
            var activeCharacterId = await simulationPresence.FindActiveCharacterAsync(
                session.Scope,
                requested.Select(request => request.CharacterId).ToArray(),
                cancellationToken);
            if (activeCharacterId is not null)
            {
                Reject(
                    ItemTransactionErrorCodes.OfflineAccessRequired,
                    $"Character '{activeCharacterId}' is owned by an active simulation session.");
            }
        }

        return rows.ToDictionary(row => row.CharacterId);
    }

    // Locks one character and its item state for an idempotent event such as death or a
    // corpse interaction (S28).
    public async Task<LockedCharacterState> LockForEventAsync(
        ItemTransactionSession session,
        ItemActorAuthority authority,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        if (characterId == Guid.Empty)
        {
            Reject(ItemTransactionErrorCodes.ItemNotFound, "A character id is required.");
        }

        var lockStarted = Stopwatch.GetTimestamp();
        LockedCharacterState? row = null;
        try
        {
            // The character is locked before its item state, as in every item mutation.
            var accountId = await characterLocks.LockActiveForItemMutationAsync(
                session.Scope,
                characterId,
                cancellationToken);
            if (accountId is not null)
            {
                row = await session.Connection.QuerySingleOrDefaultAsync<LockedCharacterState>(
                    new CommandDefinition(
                        """
                        select
                            state.character_id as "CharacterId",
                            state.revision as "Revision",
                            state.carried_weight as "CarriedWeight",
                            state.base_carry_capacity as "BaseCarryCapacity",
                            state.carry_capacity as "CarryCapacity",
                            state.permanent_inventory_container_id as "PermanentInventoryContainerId",
                            state.bank_container_id as "BankContainerId",
                            state.recovery_storage_container_id as "RecoveryStorageContainerId"
                        from character_item_states state
                        where state.character_id = @CharacterId
                        for update of state;
                        """,
                        new { CharacterId = characterId },
                        session.Transaction,
                        cancellationToken: cancellationToken));
                if (row is not null)
                {
                    row.AccountId = accountId.Value;
                }
            }
        }
        finally
        {
            operationsMetrics?.RecordLockWait(
                "character_event",
                Stopwatch.GetElapsedTime(lockStarted));
        }
        if (row is null)
        {
            await RejectMovedAwayAsync(session, authority, [characterId], cancellationToken);
            Reject(ItemTransactionErrorCodes.ItemNotFound, "The character item state was not found.");
        }

        authority.EnsureAccountAuthority(row.AccountId);
        if (session.Actor.Authority == ItemTransactionAuthority.SimulationWorker
            && session.Actor.Simulation!.CharacterId != row.CharacterId)
        {
            Reject(
                ItemTransactionErrorCodes.SimulationSessionInvalid,
                "The item state does not belong to the active simulation character.");
        }

        return row;
    }

    // Asked only when a character is not here. Its home number is in no request: every request names
    // a revision of the character or comes from its session, and neither outlives a move.
    private static async Task RejectMovedAwayAsync(
        ItemTransactionSession session,
        ItemActorAuthority authority,
        Guid[] characterIds,
        CancellationToken cancellationToken)
    {
        var movedAway = await session.Connection.QueryFirstOrDefaultAsync<(Guid Id, Guid AccountId)?>(
            new CommandDefinition(
                $"""
                select character.id, character.account_id
                from {CharactersSql.MovedAwayCharacters} character
                where character.id = any(@CharacterIds)
                order by character.id;
                """,
                new { CharacterIds = characterIds },
                session.Transaction,
                cancellationToken: cancellationToken));
        if (movedAway is { } character)
        {
            authority.EnsureAccountAuthority(character.AccountId);
            Reject(ItemTransactionErrorCodes.CharacterMoved, $"Character '{character.Id}' moved to another Shard Group.");
        }
    }
}
