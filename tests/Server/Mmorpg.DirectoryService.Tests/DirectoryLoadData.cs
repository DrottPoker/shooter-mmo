using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.PasswordHashing;
using Mmorpg.GameService.Platform.Security;
using Npgsql;
using NpgsqlTypes;

namespace Mmorpg.DirectoryService.Tests;

internal sealed record DirectoryLoadTable(long Rows, long Bytes);

// The rows of the players, made by the database itself so that hundreds of thousands take seconds.
// Every id and token follows from a player's number, so nothing has to be read back.
internal sealed class DirectoryLoadData(NpgsqlDataSource db)
{
    // One password for everyone, so one hash serves all and each login costs what it does.
    public string Password { get; } = Guid.NewGuid().ToString("N");

    // The same as pg_temp.load_id makes: spread over the index as real ids are, and not in order.
    public static Guid IdOf(string kind, int number) => Guid.ParseExact(
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}-{number}")))[..32], "N");

    public static string TokenOf(int number) => $"seeded-{number:D36}";

    // What character select shows of a character that has played for a while.
    public static CharacterPreview PreviewOf(DirectoryLoadPlayer player, DateTime readAt) => new(
        player.CharacterId, 1, readAt, 1_250 + (player.Number % 10_000), 1 + (player.Number % 20), "human_male",
        [
            new("skin", "", "skin_03"), new("hair", "", "hair_short_02"), new("hair_color", "", "brown"),
            new("face", "", "face_01"), new("beard", "", "beard_none"), new("eyes", "", "eyes_blue")
        ],
        HeadwearLowered: false,
        [
            new("main_hand", "iron_sword"), new("off_hand", "wooden_shield"), new("head", "leather_hood"),
            new("chest", "leather_tunic"), new("hands", "leather_gloves"), new("legs", "leather_trousers"),
            new("feet", "leather_boots"), new("back", "travelers_cloak")
        ]);

    // The first players are in the World, and the others are signed in and out of it.
    public async Task SeedAsync(DirectoryLoadPlayer[] players, int inWorld, int groups, int shardsPerGroup, int historyRows, CancellationToken ct)
    {
        var preview = PreviewOf(players[0], DateTime.UtcNow);
        await RunAsync("""
            create function pg_temp.load_id(kind text, number integer) returns uuid language sql immutable as
            $$ select substr(encode(sha256(convert_to(kind || '-' || number, 'UTF8')), 'hex'), 1, 32)::uuid $$;

            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash, created_at)
            select pg_temp.load_id('account', n), 'player' || n || '@load.test', upper('player' || n || '@load.test'),
                   'Player' || n, upper('Player' || n), @hash, now() - interval '30 days'
            from generate_series(0, @players - 1) n;

            insert into account_sessions (id, account_id, token_hash, created_at, expires_at)
            select pg_temp.load_id('session', n), pg_temp.load_id('account', n),
                   encode(sha256(convert_to('seeded-' || lpad(n::text, 36, '0'), 'UTF8')), 'hex'),
                   now(), now() + interval '14 days'
            from generate_series(0, @players - 1) n;

            insert into account_characters (id, account_id, name, normalized_name, home_group, home_number, created_at)
            select pg_temp.load_id('character', n), pg_temp.load_id('account', n), 'Hero' || n, upper('Hero' || n),
                   'group-' || (n % @groups + 1), 1, now() - interval '30 days'
            from generate_series(0, @players - 1) n;

            insert into account_character_previews (character_id, home_number, read_at, preview)
            select pg_temp.load_id('character', n), 1, now() - interval '1 hour', @preview
            from generate_series(0, @players - 1) n;

            insert into account_plays (id, account_id, character_id, account_session_id, group_id, shard_id, shard_name,
                                       attempt, opened_at, attempted_at, started_at)
            select pg_temp.load_id('play', n), pg_temp.load_id('account', n), pg_temp.load_id('character', n),
                   pg_temp.load_id('session', n), 'group-' || (n % @groups + 1),
                   'shard-' || (n % @groups + 1) || '-' || (n / @groups % @shards + 1),
                   'Shard ' || (n % @groups + 1) || '-' || (n / @groups % @shards + 1),
                   1, now() - interval '20 minutes', now() - interval '20 minutes', now() - interval '20 minutes'
            from generate_series(0, @inWorld - 1) n;
            """, command =>
        {
            command.Parameters.AddWithValue("hash", new BCryptPasswordHashAlgorithm().Hash(Password));
            command.Parameters.AddWithValue("players", players.Length);
            command.Parameters.AddWithValue("inWorld", inWorld);
            command.Parameters.AddWithValue("groups", groups);
            command.Parameters.AddWithValue("shards", shardsPerGroup);
            command.Parameters.AddWithValue("preview", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(new
            {
                preview.Currency,
                preview.Level,
                preview.BodyModel,
                preview.Choices,
                preview.HeadwearLowered,
                preview.Equipment
            }, JsonSerializerOptions.Web));
        }, ct);

        if (historyRows > 0)
        {
            // Over the last 13 days, so the retention of 14 days deletes none during the run.
            await RunAsync("""
                create function pg_temp.load_id(kind text, number integer) returns uuid language sql immutable as
                $$ select substr(encode(sha256(convert_to(kind || '-' || number, 'UTF8')), 'hex'), 1, 32)::uuid $$;

                insert into account_sessions (id, account_id, token_hash, created_at, expires_at, revoked_at, revocation_reason)
                select pg_temp.load_id('old-session', n), pg_temp.load_id('account', n % @players),
                       encode(sha256(convert_to('old-' || n, 'UTF8')), 'hex'),
                       ended - interval '1 hour', ended + interval '14 days', ended, 'logout'
                from (select n, now() - (n + 1) * interval '13 days' / @rows as ended from generate_series(0, @rows - 1) n) old;

                insert into account_plays (id, account_id, character_id, account_session_id, group_id, shard_id, shard_name,
                                           attempt, opened_at, attempted_at, started_at, ended_at)
                select pg_temp.load_id('old-play', n), pg_temp.load_id('account', n % @players),
                       pg_temp.load_id('character', n % @players), pg_temp.load_id('old-session', n),
                       'group-' || (n % @players % @groups + 1), 'shard-' || (n % @players % @groups + 1) || '-1',
                       'Shard ' || (n % @players % @groups + 1) || '-1', 1,
                       ended - interval '1 hour', ended - interval '1 hour', ended - interval '1 hour', ended
                from (select n, now() - (n + 1) * interval '13 days' / @rows as ended from generate_series(0, @rows - 1) n) old;
                """, command =>
            {
                command.Parameters.AddWithValue("players", players.Length);
                command.Parameters.AddWithValue("groups", groups);
                command.Parameters.AddWithValue("rows", historyRows);
            }, ct);
        }

        // Several workers would share more memory than a container has for that.
        await RunAsync("vacuum (analyze, parallel 0);", _ => { }, ct);
        foreach (var player in players)
        {
            player.SessionId = IdOf("session", player.Number);
            player.Token = TokenOf(player.Number);
            if (player.Number < inWorld)
            {
                player.Playing = new DirectoryLoadPlay(
                    IdOf("play", player.Number), 1, player.SessionId, player.Number / groups % shardsPerGroup);
            }
        }
    }

    // A new login for each player without the cost of one, as if it had signed in some time ago.
    public async Task SignInAsync(DirectoryLoadPlayer[] players, CancellationToken ct)
    {
        await SignOutAsync(players, ct);
        foreach (var player in players)
        {
            player.SessionId = Guid.NewGuid();
            player.Token = TokenGenerator.CreateToken();
        }

        await RunAsync("""
            insert into account_sessions (id, account_id, token_hash, expires_at)
            select id, account, token, now() + interval '14 days'
            from unnest(@ids, @accounts, @tokens) as login(id, account, token);
            """, command =>
        {
            command.Parameters.AddWithValue("ids", players.Select(player => player.SessionId).ToArray());
            command.Parameters.AddWithValue("accounts", players.Select(player => player.AccountId).ToArray());
            command.Parameters.AddWithValue("tokens", players.Select(player => TokenGenerator.HashToken(player.Token!)).ToArray());
        }, ct);
    }

    public async Task SignOutAsync(DirectoryLoadPlayer[] players, CancellationToken ct)
    {
        await RunAsync("""
            update account_sessions set revoked_at = now(), revocation_reason = 'logout'
            where account_id = any(@accounts) and revoked_at is null;
            """, command => command.Parameters.AddWithValue("accounts", players.Select(player => player.AccountId).ToArray()), ct);
        foreach (var player in players)
        {
            player.Token = null;
        }
    }

    // The plays that are in the World as the directory sees it.
    public async Task<HashSet<Guid>> ReadPlayingAsync(CancellationToken ct)
    {
        await using var command = db.CreateCommand(
            "select id from account_plays where ended_at is null and started_at is not null and left_behind_at is null");
        command.CommandTimeout = 60;
        await using var rows = await command.ExecuteReaderAsync(ct);
        var plays = new HashSet<Guid>();
        while (await rows.ReadAsync(ct))
        {
            plays.Add(rows.GetGuid(0));
        }

        return plays;
    }

    public async Task<SortedDictionary<string, DirectoryLoadTable>> MeasureTablesAsync(CancellationToken ct)
    {
        var names = new List<string>();
        await using (var command = db.CreateCommand("select tablename::text from pg_tables where schemaname = 'public'"))
        await using (var rows = await command.ExecuteReaderAsync(ct))
        {
            while (await rows.ReadAsync(ct))
            {
                names.Add(rows.GetString(0));
            }
        }

        var tables = new SortedDictionary<string, DirectoryLoadTable>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            await using var command = db.CreateCommand(
                $"select (select count(*) from \"{name}\"), pg_total_relation_size('\"{name}\"'::regclass)");
            command.CommandTimeout = 300;
            await using var rows = await command.ExecuteReaderAsync(ct);
            await rows.ReadAsync(ct);
            tables[name] = new DirectoryLoadTable(rows.GetInt64(0), rows.GetInt64(1));
        }

        return tables;
    }

    private async Task RunAsync(string sql, Action<NpgsqlCommand> set, CancellationToken ct)
    {
        await using var command = db.CreateCommand(sql);
        command.CommandTimeout = 1_800;
        set(command);
        await command.ExecuteNonQueryAsync(ct);
    }
}
