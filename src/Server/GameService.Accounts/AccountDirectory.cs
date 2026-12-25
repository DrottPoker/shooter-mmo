using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

internal sealed class AccountDirectory(
    NpgsqlDataSource dataSource,
    AccountsModuleOptions options,
    CharacterPreviews previews)
{
    // The accounts that a group may ask about: one of their characters lives there or plays there.
    private const string IsOfGroupSql = """
        (exists (
            select 1 from account_characters character
            where character.account_id = account.id and character.home_group = @GroupId)
         or exists (
            select 1 from account_plays play
            where play.account_id = account.id and play.group_id = @GroupId and play.ended_at is null))
        """;

    public async Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        if (accountIds.Count == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<AccountFactsRow>(new CommandDefinition(
            $"""
            select {AccountFactsSql.Columns}
            from {AccountFactsSql.From}
            where account.id = any(@AccountIds) and {IsOfGroupSql};
            """,
            new { GroupId = groupId, AccountIds = accountIds.Distinct().ToArray() },
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToFacts()).ToArray();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        if (accountIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<(Guid Id, string Username)>(new CommandDefinition(
            $"select account.id, account.username from accounts account where account.id = any(@AccountIds) and {IsOfGroupSql};",
            new { GroupId = groupId, AccountIds = accountIds.Distinct().ToArray() },
            cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.Id, row => row.Username);
    }

    public async Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
        string groupId,
        IReadOnlyCollection<PlayingLogin> logins,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(logins);
        if (logins.Count == 0)
        {
            return [];
        }

        // Every statement that locks several account sessions locks them in ascending id order. The
        // report skips a session that a login or a logout holds: that one is ending, and the next
        // report sees it. The answer reads every row as it was when the statement began.
        var sql = $"""
            with extended_session as materialized (
                select account_session.id
                from account_sessions account_session
                join accounts account on account.id = account_session.account_id
                where account_session.id = any(@AccountSessionIds)
                  and {IsOfGroupSql}
                  and {AccountSessionActivity.ExtendsSql("account_session")}
                order by account_session.id
                for no key update of account_session skip locked
            ), extended as (
                update account_sessions account_session
                set expires_at = {AccountSessionActivity.EndSql("account_session")}
                from extended_session
                where account_session.id = extended_session.id
            )
            select {AccountFactsSql.Columns},
                   playing.block_revision as "KnownBlockRevision",
                   playing.account_session_id as "AccountSessionId",
                   case
                       when playing.account_session_id is null
                         or (account_session.id is not null and account_session.revoked_at is null) then null
                       else coalesce(account_session.revocation_reason, '{AccountSessionRevocationReason.LegacyRevocation}')
                   end as "EndReason"
            from unnest(@AccountIds::uuid[], @AccountSessionIds::uuid[], @BlockRevisions::bigint[])
                as playing(account_id, account_session_id, block_revision)
            join {AccountFactsSql.From} on account.id = playing.account_id
            left join account_sessions account_session
              on account_session.id = playing.account_session_id
             and account_session.account_id = playing.account_id
            where {IsOfGroupSql};
            """;
        var reported = logins.ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<PlayingLoginRow>(new CommandDefinition(
            sql,
            AccountSessionActivity.EndParameters(options, new
            {
                GroupId = groupId,
                AccountIds = reported.Select(login => login.AccountId).ToArray(),
                AccountSessionIds = reported.Select(login => login.AccountSessionId).ToArray(),
                BlockRevisions = reported.Select(login => login.KnownBlockRevision).ToArray()
            }),
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToAnswer()).ToArray();
    }

    public Task ReportPreviewsAsync(
        string groupId,
        IReadOnlyCollection<CharacterPreview> reported,
        CancellationToken cancellationToken)
    {
        return previews.StoreAsync(groupId, reported, cancellationToken);
    }

    private sealed class PlayingLoginRow : AccountFactsRow
    {
        public long KnownBlockRevision { get; init; }

        public Guid? AccountSessionId { get; init; }

        public string? EndReason { get; init; }

        public PlayingLoginAnswer ToAnswer()
        {
            var facts = ToFacts();
            return new PlayingLoginAnswer(
                AccountId,
                AccountSessionId,
                EndReason,
                facts.BlockRevision > KnownBlockRevision ? facts : facts with { BlockedAccounts = null });
        }
    }
}
