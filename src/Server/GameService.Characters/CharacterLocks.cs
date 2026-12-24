using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters;

internal sealed class CharacterLocks : ICharacterLocks
{
    private const string LockActiveForItemMutationSql =
        $"""
        select account_id
        from characters
        where id = @CharacterId
          and {CharactersSql.Active}
        for no key update;
        """;

    public PostgresBatchResult<Guid?> AddLockOwnedActiveForUpdate(
        PostgresBatch batch,
        Guid accountId,
        Guid characterId)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return batch.QuerySingleOrDefault<Guid?>(
            $"""
            select id
            from characters
            where id = @CharacterId
              and account_id = @AccountId
              and {CharactersSql.Active}
            for update;
            """,
            new { AccountId = accountId, CharacterId = characterId });
    }

    public async Task LockForUpdateAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        await scope.Connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            "select id from characters where id = @CharacterId for update;",
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    public async Task LockForReferenceAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        await scope.Connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            "select id from characters where id = @CharacterId for key share;",
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    public Task<Guid?> LockActiveForItemMutationAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return scope.Connection.QuerySingleOrDefaultAsync<Guid?>(
            new CommandDefinition(
                LockActiveForItemMutationSql,
                new { CharacterId = characterId },
                scope.Transaction,
                cancellationToken: cancellationToken));
    }

    public PostgresBatchResult<Guid?> AddLockActiveForItemMutation(PostgresBatch batch, Guid characterId)
    {
        ArgumentNullException.ThrowIfNull(batch);

        return batch.QuerySingleOrDefault<Guid?>(
            LockActiveForItemMutationSql,
            new { CharacterId = characterId });
    }

    public PostgresBatchResult<IReadOnlyDictionary<Guid, Guid>> AddLockActiveForItemMutation(
        PostgresBatch batch,
        IReadOnlyCollection<Guid> characterIds)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(characterIds);

        // Ascending id order, so concurrent multi-character mutations never deadlock.
        return batch
            .Query<LockedCharacterRow>(
                $"""
                select
                    id as "CharacterId",
                    account_id as "AccountId"
                from characters
                where id = any(@CharacterIds)
                  and {CharactersSql.Active}
                order by id
                for no key update;
                """,
                new { CharacterIds = characterIds.ToArray() })
            .Select(rows => (IReadOnlyDictionary<Guid, Guid>)rows
                .ToDictionary(row => row.CharacterId, row => row.AccountId));
    }

    private sealed record LockedCharacterRow(Guid CharacterId, Guid AccountId);
}
