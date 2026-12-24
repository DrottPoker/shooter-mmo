using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// The facts of the accounts after the directory went back. A mute or a block from the seconds that
// it lost is still in the groups that heard of it, so the directory takes it from there with its
// revision. What no group heard of comes again from SocialService when the player connects to it.
internal sealed class FactCheck(NpgsqlDataSource dataSource, ShardGroups groups)
{
    // The accounts that a group knows better.
    private const string NewerSql = """
        unnest(@AccountIds::uuid[], @Revisions::bigint[]) as known(account_id, revision)
        join accounts account on account.id = known.account_id and account.facts_revision < known.revision
        """;

    // Whichever group comes first, the facts with the highest revision are left in the end.
    public async Task RunAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        if (!run.IsDirectoryClosed)
        {
            return;
        }

        foreach (var group in groups.All)
        {
            await OpeningRun.ForEachPageAsync(
                after => group.Notes.ReadFactsAsync(after, OpeningRun.PageSize, cancellationToken),
                facts => facts.AccountId,
                page => run.Corrects
                    ? TakeNewerAsync(run, page, cancellationToken)
                    : ReportNewerAsync(run, group, page, cancellationToken));
        }
    }

    private async Task TakeNewerAsync(
        OpeningRun run,
        IReadOnlyList<AccountFacts> page,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        await ClosedDatabases.LockAsync(scope, run.Closings, cancellationToken);
        var newer = (await connection.QueryAsync<Guid>(new CommandDefinition(
            $"select account.id from {NewerSql} order by account.id for no key update of account;",
            ParametersOf(page),
            transaction,
            cancellationToken: cancellationToken))).ToHashSet();

        // The next revision is above every one that a group has seen, also of an account that is gone.
        var batch = new PostgresBatch(scope);
        batch.Query<long>(
            """
            select setval('account_facts_revisions', @Highest)
            from account_facts_revisions
            where last_value <= @Highest;
            """,
            new { Highest = page.Max(facts => facts.Revision) });
        foreach (var facts in page.Where(facts => newer.Contains(facts.AccountId)))
        {
            batch.Execute(
                """
                update accounts
                set chat_muted_until = @ChatMutedUntil,
                    chat_mute_reason = @ChatMuteReason,
                    facts_revision = @Revision
                where id = @AccountId;
                """,
                facts);
            batch.Execute(
                """
                insert into social_block_filters as stored (account_id, revision, blocked)
                select @AccountId, @BlockRevision, @BlockedAccounts::uuid[]
                where @BlockRevision > 0
                on conflict (account_id) do update
                set revision = excluded.revision, blocked = excluded.blocked
                where stored.revision < excluded.revision;
                """,
                facts);
        }

        await batch.ExecuteAsync(cancellationToken);
        await SocialAccountChanges.NoteAsync(scope, newer, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ReportNewerAsync(
        OpeningRun run,
        ShardGroup group,
        IReadOnlyList<AccountFacts> page,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var (newer, last) = await connection.QuerySingleAsync<(int, long)>(new CommandDefinition(
            $"""
            select (select count(*)::integer from {NewerSql}), last_value
            from account_facts_revisions;
            """,
            ParametersOf(page),
            cancellationToken: cancellationToken));
        if (newer > 0)
        {
            run.Report($"{group.Id} has newer facts of {newer} accounts than the directory.");
        }

        if (page.Max(facts => facts.Revision) is var highest && last < highest)
        {
            run.Report($"The next facts would be older than those of {group.Id}, which are at {highest}.");
        }
    }

    private static object ParametersOf(IReadOnlyList<AccountFacts> page)
    {
        return new
        {
            AccountIds = page.Select(facts => facts.AccountId).ToArray(),
            Revisions = page.Select(facts => facts.Revision).ToArray()
        };
    }
}
