using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Characters;

// The group's part of the moves, as docs/GAME_SERVICE_MODULES.md describes under Moves. The row of
// character_arrivals decides each move once: whoever stores it does the work in the same
// transaction, and everyone after it reads what came of it. When a call comes so late that the row
// is deleted, the home number of the character says that it arrived.
internal sealed class GroupMoves(
    NpgsqlDataSource dataSource,
    ICharacterLifecycleHandler lifecycleHandler,
    CharacterAppearances appearances,
    ICharacterPreviews previews) : IGroupMoves
{
    // The text of this code says that the Shard is being updated.
    private const string UnreadablePackageCode = "shard_not_updated";

    public async Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        if (!arrival.Package.IsIntact)
        {
            // Nothing is stored, so the same move can still arrive undamaged.
            throw new InvalidOperationException($"The package of move {arrival.MoveId} is damaged.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var refusal = WhyUnreadable(arrival.Package);
        if (await StoreAsync(scope, arrival, refusal, cancellationToken))
        {
            if (refusal is null)
            {
                await CreateAsync(scope, arrival, cancellationToken);
            }
        }
        else
        {
            refusal = await ReadRefusalAsync(scope, arrival.MoveId, cancellationToken);
        }

        var preview = refusal is null
            ? (await previews.ReadAsync(scope, [arrival.CharacterId], cancellationToken)).Single()
            : null;
        await transaction.CommitAsync(cancellationToken);
        return new ArrivalAnswer(preview, refusal);
    }

    // Whether this GameService can unpack it at all, or null when it can.
    private ErrorResponse? WhyUnreadable(CharacterPackage package)
    {
        if (package.Kind != CharacterPackageKind.Birth || package.Format != BirthPackage.Format)
        {
            return new ErrorResponse(
                UnreadablePackageCode,
                $"The Shard cannot read a {package.Kind} package of format {package.Format}.");
        }

        var look = BirthPackage.Read(package);
        return appearances.Catalog.StorageError(look.BodyModel, CharacterAppearances.ToCatalog(look.Choices)) is { } error
            ? new ErrorResponse(UnreadablePackageCode, error)
            : null;
    }

    // False when the move was decided before, or when the character lives here with its number or a
    // later one. A move that is being decided right now is waited for.
    private static async Task<bool> StoreAsync(
        PostgresTransactionScope scope,
        CharacterArrival arrival,
        ErrorResponse? refusal,
        CancellationToken cancellationToken)
    {
        return await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into character_arrivals (
                move_id, character_id, home_number, kind, format, content, checksum, refusal_code, refusal_reason)
            select
                @MoveId, @CharacterId, @HomeNumber, @Kind, @Format, @Content, @Checksum, @RefusalCode, @RefusalReason
            where not exists (
                select 1 from characters where id = @CharacterId and home_number >= @HomeNumber)
            on conflict (move_id) do nothing;
            """,
            new
            {
                arrival.MoveId,
                arrival.CharacterId,
                arrival.HomeNumber,
                Kind = arrival.Package.Kind.ToString().ToLowerInvariant(),
                arrival.Package.Format,
                Content = refusal is null ? arrival.Package.Content : null,
                Checksum = refusal is null ? arrival.Package.Checksum : null,
                RefusalCode = refusal?.Code,
                RefusalReason = refusal?.Message
            },
            scope.Transaction,
            cancellationToken: cancellationToken)) == 1;
    }

    // Null when the character arrived, also when that was so long ago that no row is left.
    private static async Task<ErrorResponse?> ReadRefusalAsync(
        PostgresTransactionScope scope,
        Guid moveId,
        CancellationToken cancellationToken)
    {
        var (code, reason) = await scope.Connection.QuerySingleOrDefaultAsync<(string? Code, string? Reason)>(new CommandDefinition(
            "select refusal_code, refusal_reason from character_arrivals where move_id = @MoveId;",
            new { MoveId = moveId },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return code is null ? null : new ErrorResponse(code, reason!);
    }

    // A new character: its row, its look, and what the lifecycle handler gives it to start with.
    private async Task CreateAsync(
        PostgresTransactionScope scope,
        CharacterArrival arrival,
        CancellationToken cancellationToken)
    {
        var look = BirthPackage.Read(arrival.Package);
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into characters (id, account_id, name, normalized_name, home_number)
            values (@CharacterId, @AccountId, @Name, @NormalizedName, @HomeNumber);
            """,
            new
            {
                arrival.CharacterId,
                arrival.AccountId,
                arrival.Name,
                arrival.NormalizedName,
                arrival.HomeNumber
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
        await appearances.InsertAsync(
            scope,
            arrival.CharacterId,
            look.BodyModel,
            CharacterAppearances.ToCatalog(look.Choices),
            cancellationToken);
        await lifecycleHandler.OnCharacterCreatedAsync(
            scope,
            new CharacterCreated(arrival.CharacterId, arrival.AccountId),
            cancellationToken);
    }
}
