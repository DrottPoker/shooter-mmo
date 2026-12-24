using System.Text.Json;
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
    public async Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);
        if (accountIds.Count == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await AccountFactsSql.ReadAsync(connection, transaction: null, accountIds, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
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
            "select id, username from accounts where id = any(@AccountIds);",
            new { AccountIds = accountIds.Distinct().ToArray() },
            cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.Id, row => row.Username);
    }

    public async Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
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
                where account_session.id = any(@AccountSessionIds)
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
             and account_session.account_id = playing.account_id;
            """;
        var reported = logins.ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<PlayingLoginRow>(new CommandDefinition(
            sql,
            AccountSessionActivity.EndParameters(options, new
            {
                AccountIds = reported.Select(login => login.AccountId).ToArray(),
                AccountSessionIds = reported.Select(login => login.AccountSessionId).ToArray(),
                BlockRevisions = reported.Select(login => login.KnownBlockRevision).ToArray()
            }),
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToAnswer()).ToArray();
    }

    public async Task<IReadOnlyList<CharacterLook>> ReadLooksWithoutHomeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var looks = await connection.QueryAsync<string>(new CommandDefinition(
            """
            select distinct birth_look::text
            from account_characters
            where home_number = 0
              and birth_look is not null
              and deleted_at is null;
            """,
            cancellationToken: cancellationToken));
        return looks
            .Select(look => JsonSerializer.Deserialize<CharacterLook>(look, JsonSerializerOptions.Web)!)
            .ToArray();
    }

    public async Task RegisterCharactersAsync(
        IReadOnlyCollection<RegisteredCharacter> characters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characters);
        if (characters.Count == 0)
        {
            return;
        }

        var entries = characters.OrderBy(character => character.Id).ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // Another process may insert the same entries at the same moment. With a target of the id
        // alone PostgreSQL can still fail on the name of such an entry, so every conflict is
        // passed over here, and the second statement finds a name that belongs to someone else.
        var missing = await connection.QueryFirstOrDefaultAsync<Guid?>(new CommandDefinition(
            """
            insert into account_characters (
                id, account_id, name, normalized_name, home_group, home_number, created_at, deleted_at)
            select registered.id, registered.account_id, registered.name, registered.normalized_name,
                   @HomeGroup, @HomeNumber, registered.created_at, registered.deleted_at
            from unnest(
                @Ids::uuid[], @AccountIds::uuid[], @Names::text[], @NormalizedNames::text[],
                @CreatedAts::timestamptz[], @DeletedAts::timestamptz[])
                as registered(id, account_id, name, normalized_name, created_at, deleted_at)
            order by registered.id
            on conflict do nothing;

            select registered.id
            from unnest(@Ids::uuid[]) as registered(id)
            where not exists (select 1 from account_characters where id = registered.id)
            limit 1;
            """,
            new
            {
                Ids = entries.Select(character => character.Id).ToArray(),
                AccountIds = entries.Select(character => character.AccountId).ToArray(),
                Names = entries.Select(character => character.Name).ToArray(),
                NormalizedNames = entries.Select(character => character.NormalizedName).ToArray(),
                CreatedAts = entries.Select(character => character.CreatedAt).ToArray(),
                DeletedAts = entries.Select(character => character.DeletedAt).ToArray(),
                CharacterHome.HomeGroup,
                CharacterHome.HomeNumber
            },
            cancellationToken: cancellationToken));
        if (missing is not null)
        {
            throw new InvalidOperationException(
                $"Character '{missing}' has no entry in the directory, because its name belongs to another character.");
        }
    }

    public Task ReportPreviewsAsync(
        IReadOnlyCollection<CharacterPreview> reported,
        CancellationToken cancellationToken)
    {
        return previews.StoreAsync(reported, cancellationToken);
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
