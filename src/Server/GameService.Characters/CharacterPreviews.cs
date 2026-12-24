using System.Data;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Characters;

internal sealed class CharacterPreviews(
    NpgsqlDataSource dataSource,
    ICharacterPreviewEquipment previewEquipment) : ICharacterPreviews
{
    public async Task<IReadOnlyList<CharacterPreview>> ReadAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        if (characterIds.Count == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // Read both modules from one snapshot, even if a worker saves equipment mid-request.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var previews = await ReadAsync(new PostgresTransactionScope(connection, transaction), characterIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return previews;
    }

    public async Task<IReadOnlyList<CharacterPreview>> ReadAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var rows = (await scope.Connection.QueryAsync<PreviewRow>(new CommandDefinition(
            $"""
            select character.id as "Id", character.home_number as "HomeNumber", clock_timestamp() as "ReadAt",
                   character.currency as "Currency", character.level as "Level",
                   appearance.body_model as "BodyModel", appearance.choices::text as "Choices",
                   appearance.headwear_lowered as "HeadwearLowered"
            from characters character
            join character_appearances appearance on appearance.character_id = character.id
            where character.id = any(@CharacterIds)
              and character.moved_away_at is null;
            """,
            new { CharacterIds = characterIds.ToArray() },
            scope.Transaction,
            cancellationToken: cancellationToken))).AsList();
        var equipment = await previewEquipment.ReadAsync(
            scope,
            rows.Select(row => row.Id).ToArray(),
            cancellationToken);
        return rows.Select(row => new CharacterPreview(
            row.Id,
            row.HomeNumber,
            row.ReadAt,
            row.Currency,
            row.Level,
            row.BodyModel,
            CharacterAppearances.ToContract(CharacterAppearances.DeserializeChoices(row.Choices)),
            row.HeadwearLowered,
            equipment[row.Id].ToArray())).ToArray();
    }

    private sealed record PreviewRow(
        Guid Id,
        long HomeNumber,
        DateTime ReadAt,
        long Currency,
        int Level,
        string BodyModel,
        string Choices,
        bool HeadwearLowered);
}
