using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Reads the facts of accounts that a group keeps a copy of.
internal static class AccountFactsSql
{
    // The columns of AccountFactsRow, over the aliases that From gives the tables.
    public const string Columns = """
        account.id as "AccountId",
               account.created_at as "CreatedAt",
               account.chat_muted_until as "ChatMutedUntil",
               account.chat_mute_reason as "ChatMuteReason",
               coalesce(filter.revision, 0) as "BlockRevision",
               filter.blocked as "BlockedAccounts"
        """;

    public const string From = """
        accounts account
        left join social_block_filters filter on filter.account_id = account.id
        """;

    public const string ReadSql = $"""
        select {Columns}
        from {From}
        where account.id = any(@AccountIds);
        """;

    public static async Task<IReadOnlyList<AccountFacts>> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        var rows = await connection.QueryAsync<AccountFactsRow>(new CommandDefinition(
            ReadSql,
            new { AccountIds = accountIds.Distinct().ToArray() },
            transaction,
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToFacts()).ToArray();
    }

    // Reads the facts that the caller's transaction just changed and hands them to the group.
    public static async Task AnnounceAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        IAccountFactsHandler factsHandler,
        CancellationToken cancellationToken)
    {
        var facts = await ReadAsync(scope.Connection, scope.Transaction, [accountId], cancellationToken);
        await factsHandler.OnAccountFactsChangedAsync(scope, facts.Single(), cancellationToken);
    }
}

// Npgsql describes array columns as System.Array, so Dapper sets properties instead of calling the
// constructor of the record.
internal class AccountFactsRow
{
    public Guid AccountId { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public string? ChatMuteReason { get; init; }

    public long BlockRevision { get; init; }

    public Guid[]? BlockedAccounts { get; init; }

    public AccountFacts ToFacts()
    {
        return new AccountFacts(AccountId, CreatedAt, ChatMutedUntil, ChatMuteReason, BlockRevision, BlockedAccounts);
    }
}
