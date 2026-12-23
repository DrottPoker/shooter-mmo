using System.Data;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.WorldData.Characters;
using Npgsql;

namespace Mmorpg.GameService.Characters;

// The group's part of a character that the directory creates and lists. The name and the account of
// a characters row are copies of the directory's entry.
internal sealed class GroupCharacters(
    NpgsqlDataSource dataSource,
    ICharacterLifecycleHandler characterLifecycleHandler,
    ICharacterPreviewEquipment previewEquipment,
    CharacterAppearances appearances) : IGroupCharacters
{
    // The default look of the default body model when none is requested, and of the requested body
    // model when it names no choices.
    public NewCharacterLook ResolveLook(string? bodyModel, IReadOnlyList<CharacterAppearanceChoice>? choices)
    {
        var catalog = appearances.Catalog;
        var resolvedBodyModel = string.IsNullOrWhiteSpace(bodyModel) ? catalog.DefaultBodyModel : bodyModel;
        string? error;
        if (choices is null)
        {
            var exists = catalog.HasBodyModel(resolvedBodyModel);
            choices = exists ? catalog.DefaultChoices(resolvedBodyModel) : [];
            error = exists ? null : $"The body model '{resolvedBodyModel}' does not exist.";
        }
        else
        {
            error = catalog.CreationError(resolvedBodyModel, choices);
        }

        return new NewCharacterLook(
            resolvedBodyModel,
            choices,
            error is null ? null : new ErrorResponse(CharacterAppearances.InvalidAppearanceCode, error));
    }

    public async Task<CharacterPreview> CreateAsync(
        PostgresTransactionScope scope,
        NewCharacter character,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(character);
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into characters (id, account_id, name, normalized_name)
            values (@Id, @AccountId, @Name, @NormalizedName);
            """,
            new { character.Id, character.AccountId, character.Name, character.NormalizedName },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await appearances.InsertAsync(scope, character.Id, character.BodyModel, character.Choices, cancellationToken);
        await characterLifecycleHandler.OnCharacterCreatedAsync(
            scope,
            new CharacterCreated(character.Id, character.AccountId),
            cancellationToken);

        // The lifecycle handler may grant the starting balance. What it gives the character to wear
        // shows once character select lists it.
        var (currency, level) = await scope.Connection.QuerySingleAsync<(long Currency, int Level)>(new CommandDefinition(
            "select currency, level from characters where id = @Id;",
            new { character.Id },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return new CharacterPreview(
            character.Id,
            currency,
            level,
            character.BodyModel,
            character.Choices,
            HeadwearLowered: false,
            Equipment: []);
    }

    public async Task<IReadOnlyDictionary<Guid, CharacterPreview>> ReadPreviewsAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characterIds);
        if (characterIds.Count == 0)
        {
            return new Dictionary<Guid, CharacterPreview>();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        // Read both modules from one snapshot, even if a worker saves equipment mid-request.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var rows = (await connection.QueryAsync<PreviewRow>(new CommandDefinition(
            """
            select character.id as "Id", character.currency as "Currency", character.level as "Level",
                   appearance.body_model as "BodyModel", appearance.choices::text as "Choices",
                   appearance.headwear_lowered as "HeadwearLowered"
            from characters character
            join character_appearances appearance on appearance.character_id = character.id
            where character.id = any(@CharacterIds);
            """,
            new { CharacterIds = characterIds.ToArray() },
            transaction,
            cancellationToken: cancellationToken))).AsList();
        var equipment = await previewEquipment.ReadAsync(
            new PostgresTransactionScope(connection, transaction),
            rows.Select(row => row.Id).ToArray(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id, row => new CharacterPreview(
            row.Id,
            row.Currency,
            row.Level,
            row.BodyModel,
            CharacterAppearances.DeserializeChoices(row.Choices),
            row.HeadwearLowered,
            equipment[row.Id].ToArray()));
    }

    private sealed record PreviewRow(
        Guid Id, long Currency, int Level, string BodyModel, string Choices, bool HeadwearLowered);
}
