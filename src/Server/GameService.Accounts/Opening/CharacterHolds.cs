using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// Why a character cannot play. SourceId is the move that it arrived with, or the closing in which
// the check found that nobody has the character or that nobody knows it.
internal sealed record CharacterHold(
    Guid CharacterId,
    Guid SourceId,
    string Reason,
    object Details,
    string? NormalizedName = null)
{
    public bool IsAboutMove => Reason == CharacterHolds.AmountsDiffer;
}

// The characters that wait for support after an opening check found something that it cannot
// decide.
internal sealed class CharacterHolds(NpgsqlDataSource dataSource)
{
    // The text of this code tells the player.
    public const string ClosedCode = "character_closed";

    // Nobody has the character that the directory knows.
    public const string Missing = "character_missing";

    // A group has a character that the directory does not know and cannot take in.
    public const string Unknown = "character_unknown";

    // The character came out of the seconds that its old group lost, with other amounts than that
    // group remembers.
    public const string AmountsDiffer = "amounts_differ";

    // Its package holds an item that somebody has a newer copy of, and no group can take the package
    // now. When one could, nobody would compare them any more.
    public const string PackageOutdated = "package_outdated";

    // The condition that a character is held, for statements of the directory.
    public static string IsHeldSql(string characterIdExpression) => $"""
        exists (
            select 1 from character_holds hold
            where hold.character_id = {characterIdExpression} and hold.released_at is null)
        """;

    // Whether a held character that the directory does not know has the name.
    public const string IsReservedSql = """
        select exists (
            select 1 from character_holds
            where normalized_name = @NormalizedName and released_at is null);
        """;

    // Holds what a pass of the check found, or reports what the audit finds.
    public async Task HoldAsync(
        OpeningRun run,
        IReadOnlyCollection<CharacterHold> found,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Corrects)
        {
            await StoreAsync(found, run.Closings, cancellationToken);
            return;
        }

        foreach (var hold in await FindNewAsync(found, cancellationToken))
        {
            run.Report($"Character {hold.CharacterId} should be held: {hold.Reason}.");
        }
    }

    // Returns those of the holds that are not known yet. One about a move is known also after its
    // release. A character that was lost, found and lost again is held again.
    private async Task<IReadOnlyList<CharacterHold>> FindNewAsync(
        IReadOnlyCollection<CharacterHold> holds,
        CancellationToken cancellationToken)
    {
        if (holds.Count == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await FindNewAsync(connection, transaction: null, holds, cancellationToken);
    }

    // The accounts are locked first, as a join locks its own. So a join either came before, and
    // whoever ends the held plays afterwards finds it, or sees that the character is held.
    public async Task StoreAsync(
        IReadOnlyCollection<CharacterHold> holds,
        IReadOnlyDictionary<string, Guid> closings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(holds);
        if (holds.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ClosedDatabases.LockAsync(
            new PostgresTransactionScope(connection, transaction), closings, cancellationToken);
        holds = await FindNewAsync(connection, transaction, holds, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            select account.id
            from accounts account
            where account.id in (select account_id from account_characters where id = any(@CharacterIds))
            order by account.id
            for no key update;

            insert into character_holds (character_id, source_id, reason, details, normalized_name)
            select held.character_id, held.source_id, held.reason, held.details::jsonb, held.normalized_name
            from unnest(
                @CharacterIds::uuid[], @SourceIds::uuid[], @Reasons::text[], @Details::text[], @Names::text[])
                as held(character_id, source_id, reason, details, normalized_name)
            on conflict (character_id, source_id) do nothing;
            """,
            new
            {
                CharacterIds = holds.Select(hold => hold.CharacterId).ToArray(),
                SourceIds = holds.Select(hold => hold.SourceId).ToArray(),
                Reasons = holds.Select(hold => hold.Reason).ToArray(),
                Details = holds
                    .Select(hold => JsonSerializer.Serialize(hold.Details, JsonSerializerOptions.Web))
                    .ToArray(),
                Names = holds.Select(hold => hold.NormalizedName).ToArray()
            },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    // Lets the character play again once what it was held for is put right. False when it was not
    // held for this.
    public async Task<bool> ReleaseAsync(
        Guid characterId,
        Guid sourceId,
        string note,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            update character_holds
            set released_at = clock_timestamp(), release_note = @Note
            where character_id = @CharacterId and source_id = @SourceId and released_at is null;
            """,
            new { CharacterId = characterId, SourceId = sourceId, Note = note },
            cancellationToken: cancellationToken)) == 1;
    }

    // Every hold that nobody released, the oldest first. A character that the directory does not know
    // has the name that its hold keeps free.
    public async Task<IReadOnlyList<HeldCharacter>> ReadUnreleasedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<HeldCharacter>(new CommandDefinition(
            """
            select hold.character_id as "CharacterId", coalesce(entry.name, hold.normalized_name) as "Name",
                   hold.reason as "Reason", hold.source_id as "SourceId", hold.details::text as "Details"
            from character_holds hold
            left join account_characters entry on entry.id = hold.character_id
            where hold.released_at is null
            order by hold.held_at, hold.character_id, hold.source_id;
            """,
            cancellationToken: cancellationToken))).ToArray();
    }

    private static async Task<IReadOnlyList<CharacterHold>> FindNewAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        IReadOnlyCollection<CharacterHold> holds,
        CancellationToken cancellationToken)
    {
        var known = (await connection.QueryAsync<KnownRow>(new CommandDefinition(
            """
            select character_id as "CharacterId", source_id as "SourceId", reason as "Reason",
                   released_at is not null as "IsReleased"
            from character_holds
            where character_id = any(@CharacterIds);
            """,
            new { CharacterIds = holds.Select(hold => hold.CharacterId).ToArray() },
            transaction,
            cancellationToken: cancellationToken))).ToLookup(row => row.CharacterId);
        return holds
            .Where(hold => !known[hold.CharacterId].Any(row =>
                row.SourceId == hold.SourceId
                || (!hold.IsAboutMove && !row.IsReleased && row.Reason == hold.Reason)))
            .ToArray();
    }

    private sealed record KnownRow(Guid CharacterId, Guid SourceId, string Reason, bool IsReleased);
}
