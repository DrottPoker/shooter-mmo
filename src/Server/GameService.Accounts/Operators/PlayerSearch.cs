using Dapper;
using Mmorpg.GameService.Accounts.Moves;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Operators;

internal sealed record PlayerSearchFilter(string? Text, bool Online, bool Banned, Guid? After, int Limit);

// Where a character of an account is in the World. LeftBehind says that its player left and its
// body still stands there.
internal sealed record PlayerPlay(
    Guid CharacterId,
    string CharacterName,
    string GroupId,
    string ShardId,
    string? ShardName,
    DateTime Since,
    bool LeftBehind);

internal sealed record PlayerSummary(
    Guid AccountId,
    string Username,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    AccountBan? Ban,
    DateTime? MutedUntil,
    IReadOnlyList<string> Characters,
    PlayerPlay? Play);

// Next is what After must be for the page that follows, or null on the last page.
internal sealed record PlayerPage(IReadOnlyList<PlayerSummary> Players, Guid? Next);

// The level and the gold are what the directory saw last, at PreviewReadAt. The home, named by
// HomeGroup, has the current ones. A character that never joined has no home.
internal sealed record PlayerCharacter(
    Guid CharacterId,
    string Name,
    DateTime CreatedAt,
    string? HomeGroup,
    int? Level,
    long? Gold,
    DateTime? PreviewReadAt);

internal sealed record PlayerActionRecord(Guid Id, string Action, string Reason, DateTime? Until, DateTime CreatedAt);

internal sealed record PlayerDetail(
    PlayerSummary Player,
    bool IsLoggedIn,
    IReadOnlyList<PlayerCharacter> Characters,
    IReadOnlyList<PlayerActionRecord> Actions);

internal sealed record PlayerTotals(long Accounts, long Characters, long Online, long Banned, long NewAccounts);

// Finds accounts for an operator. The email of an account is matched whole and never returned. A
// search reads the accounts from the newest, so one that matches few of them reads them all, which
// is fine for the few searches of an operator and would not be for a player's.
internal sealed class PlayerSearch(NpgsqlDataSource dataSource)
{
    public const int MaximumLimit = 100;
    public const int MaximumTextLength = 320;
    private const int MaximumActions = 50;

    private const string SummarySql = $"""
        select account.id as "AccountId", account.username as "Username", account.created_at as "CreatedAt",
               (select max(session.created_at) from account_sessions session
                where session.account_id = account.id) as "LastLoginAt",
               ban.reason as "BanReason", ban.banned_at as "BannedAt", ban.banned_until as "BannedUntil",
               case when account.chat_muted_until > now() then account.chat_muted_until end as "MutedUntil",
               array(select character.name from account_characters character
                     where character.account_id = account.id and character.deleted_at is null
                     order by character.created_at, character.id) as "Characters",
               exists (select 1 from account_sessions session
                       where session.account_id = account.id and session.revoked_at is null
                         and session.expires_at > now()) as "IsLoggedIn",
               play.character_id as "PlayCharacterId", play.character_name as "PlayCharacterName",
               play.group_id as "PlayGroupId", play.shard_id as "PlayShardId", play.shard_name as "PlayShardName",
               play.started_at as "PlaySince", play.left_behind_at is not null as "PlayLeftBehind"
        from chosen account
        left join account_bans ban on ban.account_id = account.id and {AccountBans.CountsSql}
        left join lateral (
            select open.*, character.name as character_name
            from account_plays open
            join account_characters character on character.id = open.character_id
            where open.account_id = account.id and open.ended_at is null and open.started_at is not null
            order by open.left_behind_at is not null, open.started_at desc
            limit 1
        ) play on true
        order by account.created_at desc, account.id desc;
        """;

    private const string AccountColumns = "account.id, account.username, account.created_at, account.chat_muted_until";

    public async Task<PlayerPage> FindAsync(PlayerSearchFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var text = string.IsNullOrWhiteSpace(filter.Text) ? null : filter.Text.Trim().ToUpperInvariant();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = (await connection.QueryAsync<SummaryRow>(new CommandDefinition(
            $"""
            with chosen as materialized (
                select {AccountColumns}
                from accounts account
                where (@Text::text is null
                        or strpos(account.normalized_username, @Text) > 0
                        or account.normalized_email = @Text
                        or account.id in (
                            select character.account_id from account_characters character
                            where strpos(character.normalized_name, @Text) > 0 and character.deleted_at is null))
                  and (not @Online or account.id in (
                        select open.account_id from account_plays open
                        where open.ended_at is null and open.started_at is not null))
                  and (not @Banned or account.id in (
                        select ban.account_id from account_bans ban where {AccountBans.CountsSql}))
                  and (@After::uuid is null or (account.created_at, account.id) < (
                        select last.created_at, last.id from accounts last where last.id = @After))
                order by account.created_at desc, account.id desc
                limit @Limit + 1
            )
            {SummarySql}
            """,
            new { Text = text, filter.Online, filter.Banned, filter.After, filter.Limit },
            cancellationToken: cancellationToken))).Select(row => row.ToSummary()).ToArray();
        return rows.Length > filter.Limit
            ? new PlayerPage(rows[..filter.Limit], rows[filter.Limit - 1].AccountId)
            : new PlayerPage(rows, null);
    }

    public async Task<PlayerDetail?> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var reads = await connection.QueryMultipleAsync(new CommandDefinition(
            $"""
            with chosen as (
                select {AccountColumns} from accounts account where account.id = @AccountId
            )
            {SummarySql}

            select character.id as "CharacterId", character.name as "Name", character.created_at as "CreatedAt",
                   character.home_group as "HomeGroup", stored.home_number as "PreviewHomeNumber",
                   stored.read_at as "PreviewReadAt", stored.preview::text as "Preview"
            from account_characters character
            left join account_character_previews stored on stored.character_id = character.id
            where character.account_id = @AccountId and character.deleted_at is null
            order by character.created_at, character.id;

            select id as "Id", action as "Action", reason as "Reason", until as "Until", created_at as "CreatedAt"
            from operator_actions
            where account_id = @AccountId
            order by created_at desc, id
            limit @MaximumActions;
            """,
            new { AccountId = accountId, MaximumActions },
            cancellationToken: cancellationToken));
        var player = await reads.ReadSingleOrDefaultAsync<SummaryRow>();
        var characters = await reads.ReadAsync<CharacterRow>();
        var actions = await reads.ReadAsync<PlayerActionRecord>();
        return player is null
            ? null
            : new PlayerDetail(
                player.ToSummary(),
                player.IsLoggedIn,
                characters.Select(character => character.ToCharacter()).ToArray(),
                actions.ToArray());
    }

    public async Task<PlayerTotals> CountAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleAsync<PlayerTotals>(new CommandDefinition(
            $"""
            select (select count(*) from accounts) as "Accounts",
                   (select count(*) from account_characters where deleted_at is null) as "Characters",
                   (select count(*) from account_plays
                    where ended_at is null and started_at is not null and left_behind_at is null) as "Online",
                   (select count(*) from account_bans ban where {AccountBans.CountsSql}) as "Banned",
                   (select count(*) from accounts where created_at > now() - interval '24 hours') as "NewAccounts";
            """,
            cancellationToken: cancellationToken));
    }

    // Npgsql describes array columns as System.Array, so Dapper sets properties instead of calling
    // the constructor of a record.
    private sealed class SummaryRow
    {
        public Guid AccountId { get; init; }

        public string Username { get; init; } = string.Empty;

        public DateTime CreatedAt { get; init; }

        public DateTime? LastLoginAt { get; init; }

        public string? BanReason { get; init; }

        public DateTime? BannedAt { get; init; }

        public DateTime? BannedUntil { get; init; }

        public DateTime? MutedUntil { get; init; }

        public string[] Characters { get; init; } = [];

        public bool IsLoggedIn { get; init; }

        public Guid? PlayCharacterId { get; init; }

        public string? PlayCharacterName { get; init; }

        public string? PlayGroupId { get; init; }

        public string? PlayShardId { get; init; }

        public string? PlayShardName { get; init; }

        public DateTime? PlaySince { get; init; }

        public bool? PlayLeftBehind { get; init; }

        public PlayerSummary ToSummary()
        {
            return new PlayerSummary(
                AccountId,
                Username,
                CreatedAt,
                LastLoginAt,
                BannedAt is { } bannedAt ? new AccountBan(BanReason!, bannedAt, BannedUntil) : null,
                MutedUntil,
                Characters,
                PlayCharacterId is { } characterId
                    ? new PlayerPlay(
                        characterId,
                        PlayCharacterName!,
                        PlayGroupId!,
                        PlayShardId!,
                        PlayShardName,
                        PlaySince!.Value,
                        PlayLeftBehind == true)
                    : null);
        }
    }

    private sealed record CharacterRow(
        Guid CharacterId,
        string Name,
        DateTime CreatedAt,
        string? HomeGroup,
        long? PreviewHomeNumber,
        DateTime? PreviewReadAt,
        string? Preview)
    {
        public PlayerCharacter ToCharacter()
        {
            var preview = Preview is null
                ? null
                : CharacterPreviews.Deserialize(CharacterId, PreviewHomeNumber!.Value, PreviewReadAt!.Value, Preview);
            return new PlayerCharacter(
                CharacterId, Name, CreatedAt, HomeGroup, preview?.Level, preview?.Currency, PreviewReadAt);
        }
    }
}
