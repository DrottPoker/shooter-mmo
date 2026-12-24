using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Moves;

// The last preview that the directory got of each character. Its home has the current one, so
// character select asks there first.
internal sealed class CharacterPreviews(NpgsqlDataSource dataSource)
{
    // A preview without news still moves the time, or one that was read before it could come late and
    // count as the newest.
    private const string StoreSql = $"""
        {InsertSql}
        {KeepNewestSql}
        """;

    // What a group says counts only for a character that lives there, as the home that it is now. A
    // move stores the first preview of the new home itself.
    private const string StoreOfHomeSql = $"""
        {InsertSql}
          and character.home_group = @GroupId
          and character.home_number = reported.home_number
        {KeepNewestSql}
        """;

    private const string InsertSql = """
        insert into account_character_previews as stored (character_id, home_number, read_at, preview)
        select reported.character_id, reported.home_number, reported.read_at, reported.preview::jsonb
        from unnest(@CharacterIds::uuid[], @HomeNumbers::bigint[], @ReadAts::timestamptz[], @Previews::text[])
            as reported(character_id, home_number, read_at, preview)
        join account_characters character on character.id = reported.character_id
        """;

    private const string KeepNewestSql = """
        order by reported.character_id
        on conflict (character_id) do update
        set home_number = excluded.home_number,
            read_at = excluded.read_at,
            preview = excluded.preview
        where (stored.home_number, stored.read_at) < (excluded.home_number, excluded.read_at);
        """;

    public async Task StoreAsync(
        string groupId,
        IReadOnlyCollection<CharacterPreview> previews,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(previews);
        if (previews.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        AddStore(batch, StoreOfHomeSql, groupId, previews);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // The store as a statement of the caller's batch. The entries of the characters come before it.
    public static void AddStore(PostgresBatch batch, IReadOnlyCollection<CharacterPreview> previews)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(previews);
        AddStore(batch, StoreSql, groupId: null, previews);
    }

    private static void AddStore(
        PostgresBatch batch,
        string sql,
        string? groupId,
        IReadOnlyCollection<CharacterPreview> previews)
    {
        var newest = previews
            .GroupBy(preview => preview.CharacterId)
            .Select(group => group.MaxBy(preview => (preview.HomeNumber, preview.ReadAt))!)
            .ToArray();
        batch.Execute(
            sql,
            new
            {
                GroupId = groupId,
                CharacterIds = newest.Select(preview => preview.CharacterId).ToArray(),
                HomeNumbers = newest.Select(preview => preview.HomeNumber).ToArray(),
                ReadAts = newest.Select(preview => preview.ReadAt).ToArray(),
                Previews = newest.Select(Serialize).ToArray()
            });
    }

    // What the table keeps of a preview as JSON, beside its columns.
    private static string Serialize(CharacterPreview preview)
    {
        return JsonSerializer.Serialize(
            new StoredPreview(
                preview.Currency,
                preview.Level,
                preview.BodyModel,
                preview.Choices,
                preview.HeadwearLowered,
                preview.Equipment),
            JsonSerializerOptions.Web);
    }

    public static CharacterPreview Deserialize(Guid characterId, long homeNumber, DateTime readAt, string json)
    {
        var stored = JsonSerializer.Deserialize<StoredPreview>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException($"The preview of character {characterId} is empty.");
        return new CharacterPreview(
            characterId,
            homeNumber,
            readAt,
            stored.Currency,
            stored.Level,
            stored.BodyModel,
            stored.Choices,
            stored.HeadwearLowered,
            stored.Equipment);
    }

    private sealed record StoredPreview(
        long Currency,
        int Level,
        string BodyModel,
        IReadOnlyList<CharacterLookChoice> Choices,
        bool HeadwearLowered,
        IReadOnlyList<CharacterPreviewItem> Equipment);
}
