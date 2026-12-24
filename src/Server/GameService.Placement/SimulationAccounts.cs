using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// The group's copies of the accounts that play there. A join and every later change bring the
// facts from the directory, so play reads and locks these rows instead of the directory's. The row
// of an account is the first that a transaction of play locks: whoever joins with a character of
// the account, or changes what the account may do there, holds it.
internal sealed class SimulationAccounts(
    NpgsqlDataSource dataSource,
    IAccountDirectory directory,
    OwnShardGroup group)
{
    // The columns of SimulationAccountRow, over the copy with the alias account.
    public const string Columns = """
        account.account_created_at as "AccountCreatedAt",
               account.chat_muted_until as "ChatMutedUntil",
               account.chat_mute_reason as "ChatMuteReason",
               account.block_revision as "BlockRevision",
               account.blocked_accounts as "BlockedAccounts"
        """;

    // Facts with a newer revision replace the ones of the copy. The row stays locked also when
    // nothing is written.
    private const string StoreNewerSql = """
        insert into simulation_accounts as stored (
            account_id, account_created_at, chat_muted_until, chat_mute_reason, block_revision, blocked_accounts,
            facts_revision)
        values (
            @AccountId, @CreatedAt, @ChatMutedUntil, @ChatMuteReason, @BlockRevision, @BlockedAccounts, @Revision)
        on conflict (account_id) do update
        set chat_muted_until = excluded.chat_muted_until,
            chat_mute_reason = excluded.chat_mute_reason,
            block_revision = excluded.block_revision,
            blocked_accounts = excluded.blocked_accounts,
            facts_revision = excluded.facts_revision,
            revision = default
        where stored.facts_revision < excluded.facts_revision
        """;

    // Stores the facts that a note brought, which may be older than the ones of the copy.
    public static void AddStoreNewer(PostgresBatch batch, AccountFacts facts)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(facts);
        batch.Execute(StoreNewerSql + ";", facts);
    }

    // Stores the facts that the directory answered to this join. GameService from before the
    // revisions changes facts without raising theirs, so a join also repairs a copy that differs
    // at the same revision.
    public static void AddStoreForJoin(PostgresBatch batch, AccountFacts facts)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(facts);
        batch.Execute(
            $"""
            {StoreNewerSql}
               or (stored.facts_revision = excluded.facts_revision
                   and (stored.chat_muted_until, stored.chat_mute_reason, stored.block_revision, stored.blocked_accounts)
                       is distinct from
                       (excluded.chat_muted_until, excluded.chat_mute_reason, excluded.block_revision, excluded.blocked_accounts));
            """,
            facts);
    }

    // Why the directory says that a login is over, and null while it says nothing. The caller holds
    // the account's copy, so a note about the login either came before, and is seen, or waits.
    public static PostgresBatchResult<string?> AddReadEndedLogin(PostgresBatch batch, Guid accountSessionId)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return batch.QuerySingleOrDefault<string?>(
            "select end_reason from simulation_ended_logins where account_session_id = @AccountSessionId;",
            new { AccountSessionId = accountSessionId });
    }

    // Locks the account's copy and reads it as it is once the lock is held. Null when the group has
    // none yet, which EnsureAsync repairs once the caller's transaction ended.
    public static Task<SimulationAccountRow?> LockAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Connection.QuerySingleOrDefaultAsync<SimulationAccountRow>(new CommandDefinition(
            $"select {Columns} from simulation_accounts account where account.account_id = @AccountId for no key update;",
            new { AccountId = accountId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Fetches the copies that are missing, as those of sessions and tickets from before the
    // directory are. The caller holds no connection. A change of the account that comes between the
    // answer and the insert has stored its own copy, which stays.
    public async Task EnsureAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        var facts = await directory.ReadFactsAsync(group.Id, accountIds, cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await InsertMissingAsync(connection, facts, cancellationToken);
    }

    public static async Task InsertMissingAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<AccountFacts> facts,
        CancellationToken cancellationToken)
    {
        if (facts.Count == 0)
        {
            return;
        }

        var (sql, parameters) = Listed(facts, knownRevisions: null);
        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            {sql}
            insert into simulation_accounts (
                account_id, account_created_at, chat_muted_until, chat_mute_reason, block_revision, blocked_accounts,
                facts_revision)
            select account_id, account_created_at, chat_muted_until, chat_mute_reason, block_revision, blocked_accounts,
                   facts_revision
            from listed
            order by account_id
            on conflict (account_id) do nothing;
            """,
            parameters,
            cancellationToken: cancellationToken));
    }

    // Replaces the copies that differ from what the directory answered, but only those that nobody
    // changed since the revision that the caller read, so an old answer never undoes a newer
    // change. Facts whose filter is not newer than the copy leave the filter as it is.
    public static async Task ReplaceAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<(AccountFacts Facts, long KnownRevision)> changes,
        CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
        {
            return;
        }

        var (sql, parameters) = Listed(
            changes.Select(change => change.Facts).ToArray(),
            changes.Select(change => change.KnownRevision).ToArray());
        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            {sql}, unchanged as materialized (
                select account.account_id
                from simulation_accounts account
                join listed on listed.account_id = account.account_id and listed.known_revision = account.revision
                order by account.account_id
                for no key update of account skip locked
            )
            update simulation_accounts account
            set chat_muted_until = listed.chat_muted_until,
                chat_mute_reason = listed.chat_mute_reason,
                block_revision = greatest(account.block_revision, listed.block_revision),
                blocked_accounts = case
                    when listed.block_revision > account.block_revision then listed.blocked_accounts
                    else account.blocked_accounts
                end,
                facts_revision = listed.facts_revision,
                revision = default
            from unchanged
            join listed on listed.account_id = unchanged.account_id
            where account.account_id = unchanged.account_id;
            """,
            parameters,
            cancellationToken: cancellationToken));
    }

    // The facts as the copies have them, by account id.
    public static Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        NpgsqlConnection connection,
        Guid afterAccountId,
        int maximum,
        CancellationToken cancellationToken)
    {
        return ReadFactsAsync(
            connection,
            "where account.account_id > @After order by account.account_id limit @Maximum",
            new { After = afterAccountId, Maximum = maximum },
            cancellationToken);
    }

    // The same of the given accounts, in no order and without those that have no copy.
    public static Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        return ReadFactsAsync(
            connection,
            "where account.account_id = any(@AccountIds)",
            new { AccountIds = accountIds.ToArray() },
            cancellationToken);
    }

    private static async Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        NpgsqlConnection connection,
        string filterSql,
        object parameters,
        CancellationToken cancellationToken)
    {
        var copies = await connection.QueryAsync<FactsRow>(new CommandDefinition(
            $"""
            select account.account_id as "AccountId", account.facts_revision as "FactsRevision", {Columns}
            from simulation_accounts account
            {filterSql};
            """,
            parameters,
            cancellationToken: cancellationToken));
        return copies
            .Select(copy => new AccountFacts(
                copy.AccountId,
                copy.AccountCreatedAt,
                copy.ChatMutedUntil,
                copy.ChatMuteReason,
                copy.BlockRevision,
                copy.BlockedAccounts,
                copy.FactsRevision))
            .ToArray();
    }

    // The facts as rows. The filters differ in length, so their accounts come as pairs.
    private static (string Sql, object Parameters) Listed(
        IReadOnlyCollection<AccountFacts> facts,
        long[]? knownRevisions)
    {
        var blocked = facts
            .SelectMany(fact => (fact.BlockedAccounts ?? []).Select(blockedId => (fact.AccountId, BlockedId: blockedId)))
            .ToArray();
        const string sql = """
            with blocked as materialized (
                select pair.account_id, array_agg(pair.blocked_id order by pair.position) as blocked_accounts
                from unnest(@BlockingAccountIds::uuid[], @BlockedAccountIds::uuid[]) with ordinality
                    as pair(account_id, blocked_id, position)
                group by pair.account_id
            ), listed as materialized (
                select fact.account_id, fact.account_created_at, fact.chat_muted_until, fact.chat_mute_reason,
                       fact.block_revision, fact.facts_revision, fact.known_revision,
                       case when fact.block_revision > 0
                           then coalesce(blocked.blocked_accounts, array[]::uuid[])
                       end as blocked_accounts
                from unnest(
                    @AccountIds::uuid[], @CreatedAts::timestamptz[], @ChatMutedUntils::timestamptz[],
                    @ChatMuteReasons::text[], @BlockRevisions::bigint[], @FactsRevisions::bigint[],
                    @KnownRevisions::bigint[])
                    as fact(account_id, account_created_at, chat_muted_until, chat_mute_reason,
                            block_revision, facts_revision, known_revision)
                left join blocked on blocked.account_id = fact.account_id
            )
            """;
        return (sql, new
        {
            BlockingAccountIds = blocked.Select(pair => pair.AccountId).ToArray(),
            BlockedAccountIds = blocked.Select(pair => pair.BlockedId).ToArray(),
            AccountIds = facts.Select(fact => fact.AccountId).ToArray(),
            CreatedAts = facts.Select(fact => fact.CreatedAt).ToArray(),
            ChatMutedUntils = facts.Select(fact => fact.ChatMutedUntil).ToArray(),
            ChatMuteReasons = facts.Select(fact => fact.ChatMuteReason).ToArray(),
            BlockRevisions = facts.Select(fact => fact.BlockRevision).ToArray(),
            FactsRevisions = facts.Select(fact => fact.Revision).ToArray(),
            KnownRevisions = knownRevisions ?? new long[facts.Count]
        });
    }

    private sealed class FactsRow : SimulationAccountRow
    {
        public Guid AccountId { get; init; }

        public long FactsRevision { get; init; }
    }
}

// Npgsql describes array columns as System.Array, so Dapper sets properties.
internal class SimulationAccountRow
{
    public DateTime AccountCreatedAt { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public string? ChatMuteReason { get; init; }

    public long BlockRevision { get; init; }

    public Guid[]? BlockedAccounts { get; init; }
}
