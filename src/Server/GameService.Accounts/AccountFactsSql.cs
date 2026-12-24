using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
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
               filter.blocked as "BlockedAccounts",
               account.facts_revision as "Revision"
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

    // Gives the facts of an account that the caller's transaction changes their next revision. The
    // caller holds the account's lock, so the revisions of one account follow its changes.
    public const string AdvanceSql =
        "update accounts set facts_revision = nextval('account_facts_revisions') where id = @AccountId;";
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

    public long Revision { get; init; }

    public AccountFacts ToFacts()
    {
        return new AccountFacts(
            AccountId, CreatedAt, ChatMutedUntil, ChatMuteReason, BlockRevision, BlockedAccounts, Revision);
    }
}
