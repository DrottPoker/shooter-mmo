using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Characters.Moves;

// The group's part of the moves, as docs/GAME_SERVICE_MODULES.md describes under Moves. One row
// decides each move once, in character_departures where the character leaves and in
// character_arrivals where it comes to. Whoever stores the row does the work in the same
// transaction, and everyone after it reads what came of it. When a call comes so late that the row
// is deleted, the home number of the character says what happened. A row that says no is never
// deleted, because nothing else would.
internal sealed class GroupMoves(
    NpgsqlDataSource dataSource,
    ICharacterLifecycleHandler lifecycleHandler,
    ICharacterPresence presence,
    CharacterAppearances appearances,
    CharacterPackages packages,
    ICharacterPreviews previews,
    CharacterEvidenceReader evidence,
    ILogger<GroupMoves> logger) : IGroupMoves
{
    private static readonly ErrorResponse MovedAway = new(
        GroupMoveCodes.Moved,
        "The character does not live here with this home number.");

    private static readonly ErrorResponse InPlay = new(
        "character_already_active",
        "The character is still in play here.");

    private static readonly ErrorResponse Cancelled = new(
        GroupMoveCodes.Cancelled,
        "The move was cancelled before the character was sealed.");

    public async Task<PackageNeeds?> DescribeAsync(
        Guid characterId,
        long homeNumber,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        return await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            $"""
            select exists (
                select 1 from characters
                where id = @CharacterId and home_number = @HomeNumber and {CharactersSql.Active});
            """,
            new { CharacterId = characterId, HomeNumber = homeNumber },
            transaction,
            cancellationToken: cancellationToken))
            ? await packages.ReadNeedsAsync(scope, characterId, cancellationToken)
            : null;
    }

    public async Task<ErrorResponse?> CheckAsync(PackageNeeds needs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(needs);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return await packages.CheckAsync(
            new PostgresTransactionScope(connection, transaction), needs, cancellationToken);
    }

    public Task<SealAnswer> SealAsync(SealOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        return DecideDepartureAsync(order, Departure.Seal, cancellationToken);
    }

    public Task<SealAnswer> CancelAsync(SealOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        return DecideDepartureAsync(order, Departure.Cancel, cancellationToken);
    }

    public async Task<ErrorResponse?> SetAsideAsync(SealOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        return (await DecideDepartureAsync(order, Departure.SetAside, cancellationToken)).Refusal;
    }

    public async Task<IReadOnlyList<Guid>> ReadCharacterIdsAsync(
        Guid afterCharacterId,
        int maximum,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            "select id from characters where id > @After order by id limit @Maximum;",
            new { After = afterCharacterId, Maximum = maximum },
            cancellationToken: cancellationToken))).AsList();
    }

    public Task<IReadOnlyList<CharacterEvidence>> FindEvidenceAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        return evidence.FindAsync(characterIds, cancellationToken);
    }

    public async Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        if (!arrival.Package.IsIntact)
        {
            // Nothing is stored, so the same move can still arrive undamaged.
            throw new InvalidOperationException($"The package of move {arrival.MoveId} is damaged.");
        }

        try
        {
            return await DecideArrivalAsync(arrival, rejection: null, cancellationToken);
        }
        catch (Exception exception) when (arrival.Package.Kind == CharacterPackageKind.Full && IsRejection(exception))
        {
            logger.LogError(
                exception,
                "The package of move {MoveId} of character {CharacterId} cannot be unpacked here.",
                arrival.MoveId,
                arrival.CharacterId);
            return await DecideArrivalAsync(
                arrival,
                new ErrorResponse("character_package_rejected", "The Shard could not unpack the character."),
                cancellationToken);
        }
    }

    public async Task ConfirmAsync(IReadOnlyCollection<Guid> moveIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moveIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            update character_departures
            set settled_at = clock_timestamp()
            where move_id = any(@MoveIds) and settled_at is null;
            """,
            new { MoveIds = moveIds.ToArray() },
            cancellationToken: cancellationToken));
    }

    // The character's row is locked first, as every change of the character locks it, so nothing of
    // it changes while it is packed, and a seal and a cancel of one move come one after the other.
    private async Task<SealAnswer> DecideDepartureAsync(
        SealOrder order,
        Departure departure,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        var locked = batch.QuerySingleOrDefault<LockedCharacterRow>(
            $"""
            select account_id as "AccountId",
                   home_number = @HomeNumber and {CharactersSql.Active} as "LivesHere",
                   level as "Level",
                   experience as "Experience",
                   currency as "Currency",
                   created_at as "CreatedAt"
            from characters
            where id = @CharacterId
            for update;
            """,
            order);
        var decided = batch.QuerySingleOrDefault<DepartureRow>(
            """
            select format as "Format", content as "Content", checksum as "Checksum",
                   refusal_code as "RefusalCode", refusal_reason as "RefusalReason"
            from character_departures
            where move_id = @MoveId;
            """,
            order);
        await batch.ExecuteAsync(cancellationToken);
        if (decided.Value is { } stored)
        {
            return stored.ToAnswer();
        }

        SealAnswer answer;
        PackageNeeds? needs = null;
        if (departure == Departure.Cancel)
        {
            answer = new SealAnswer(null, Cancelled);
        }
        else if (locked.Value is not { LivesHere: true } character)
        {
            answer = new SealAnswer(null, MovedAway);
        }
        else if (await presence.IsInPlayAsync(scope, order.CharacterId, cancellationToken))
        {
            answer = new SealAnswer(null, InPlay);
        }
        else
        {
            var packed = await packages.PackAsync(
                scope,
                new MovingCharacter(order.CharacterId, character.AccountId, order.MoveId),
                new CharacterPackageRow(character.Level, character.Experience, character.Currency, character.CreatedAt),
                cancellationToken);
            needs = packed.Needs;
            answer = new SealAnswer(packed.Seal());
        }

        // Nobody waits for the answer of a character that was not set aside, and it may be tried again.
        if (departure == Departure.SetAside && answer.Refusal is not null)
        {
            return answer;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into character_departures (
                move_id, character_id, home_number, to_group, format, content, checksum, needs,
                refusal_code, refusal_reason, is_set_aside)
            values (
                @MoveId, @CharacterId, @HomeNumber, @ToGroup, @Format, @Content, @Checksum, @Needs::jsonb,
                @RefusalCode, @RefusalReason, @IsSetAside);
            """,
            new
            {
                order.MoveId,
                order.CharacterId,
                order.HomeNumber,
                order.ToGroup,
                answer.Package?.Format,
                answer.Package?.Content,
                answer.Package?.Checksum,
                Needs = PackageNeedsJson.Write(needs),
                RefusalCode = answer.Refusal?.Code,
                RefusalReason = answer.Refusal?.Message,
                IsSetAside = departure == Departure.SetAside
            },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return answer;
    }

    // What went wrong lies in the package and this group, and not in the moment.
    private static bool IsRejection(Exception exception)
    {
        return exception is PackageRejectedException
            || (exception is PostgresException { IsTransient: false } postgres
                && (postgres.SqlState.StartsWith("22", StringComparison.Ordinal)
                    || postgres.SqlState.StartsWith("23", StringComparison.Ordinal)));
    }

    private async Task<ArrivalAnswer> DecideArrivalAsync(
        CharacterArrival arrival,
        ErrorResponse? rejection,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var packed = rejection is null && WhyUnreadable(arrival.Package) is null
            && arrival.Package.Kind == CharacterPackageKind.Full
                ? PackedCharacter.Read(arrival.Package)
                : null;
        var refusal = rejection
            ?? WhyUnreadable(arrival.Package)
            ?? (packed is null
                ? WhyLookIsMissing(arrival)
                : await packages.CheckAsync(scope, packed.Needs, cancellationToken));
        if (refusal is not null && arrival.ComesBack && !await HasArrivedAsync(scope, arrival, cancellationToken))
        {
            return new ArrivalAnswer(null, refusal);
        }

        if (await StoreArrivalAsync(scope, arrival, packed?.Needs, refusal, cancellationToken))
        {
            if (refusal is null && packed is null)
            {
                await CreateAsync(scope, arrival, cancellationToken);
            }
            else if (refusal is null)
            {
                await packages.UnpackAsync(
                    scope,
                    new MovingCharacter(arrival.CharacterId, arrival.AccountId, arrival.MoveId),
                    arrival,
                    packed!,
                    cancellationToken);
            }
        }
        else
        {
            refusal = await ReadRefusalAsync(scope, arrival, cancellationToken);
        }

        // A character that has moved on since then has no preview here, and a newer move told the
        // directory where it is.
        var preview = refusal is null
            ? (await previews.ReadAsync(scope, [arrival.CharacterId], cancellationToken)).SingleOrDefault()
            : null;
        await transaction.CommitAsync(cancellationToken);
        return preview is null
            ? new ArrivalAnswer(null, refusal ?? MovedAway)
            : new ArrivalAnswer(preview);
    }

    // Whether this GameService can read the package at all, or null when it can.
    private static ErrorResponse? WhyUnreadable(CharacterPackage package)
    {
        var format = package.Kind switch
        {
            CharacterPackageKind.Birth => BirthPackage.Format,
            CharacterPackageKind.Full => PackedCharacter.Format,
            _ => -1
        };
        return package.Format == format
            ? null
            : CharacterPackages.NotUpdated($"The Shard cannot read a {package.Kind} package of format {package.Format}.");
    }

    // No start of a service checks the look of a character without a home, so this says who cannot
    // play until the content has the look again.
    private ErrorResponse? WhyLookIsMissing(CharacterArrival arrival)
    {
        var look = BirthPackage.Read(arrival.Package);
        if (appearances.Catalog.StorageError(look.BodyModel, CharacterAppearances.ToCatalog(look.Choices)) is not { } error)
        {
            return null;
        }

        logger.LogError(
            "Character {CharacterId} cannot join its first Shard, because the content of this group lacks its look: {Reason}",
            arrival.CharacterId,
            error);
        return CharacterPackages.NotUpdated(error);
    }

    // False when the move was decided before, or when the character lives here with its number or a
    // later one. A move that is being decided right now is waited for.
    private static async Task<bool> StoreArrivalAsync(
        PostgresTransactionScope scope,
        CharacterArrival arrival,
        PackageNeeds? needs,
        ErrorResponse? refusal,
        CancellationToken cancellationToken)
    {
        return await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into character_arrivals (
                move_id, character_id, home_number, kind, format, content, checksum, needs, refusal_code, refusal_reason)
            select
                @MoveId, @CharacterId, @HomeNumber, @Kind, @Format, @Content, @Checksum, @Needs::jsonb, @RefusalCode, @RefusalReason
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
                Needs = PackageNeedsJson.Write(refusal is null ? needs : null),
                RefusalCode = refusal?.Code,
                RefusalReason = refusal?.Message
            },
            scope.Transaction,
            cancellationToken: cancellationToken)) == 1;
    }

    // Whether the character came to live here with the move or with a later one.
    private static Task<bool> HasArrivedAsync(
        PostgresTransactionScope scope,
        CharacterArrival arrival,
        CancellationToken cancellationToken)
    {
        return scope.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from characters where id = @CharacterId and home_number >= @HomeNumber);",
            arrival,
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Null when the character arrived, also when that was so long ago that no row is left.
    private static async Task<ErrorResponse?> ReadRefusalAsync(
        PostgresTransactionScope scope,
        CharacterArrival arrival,
        CancellationToken cancellationToken)
    {
        var (code, reason) = await scope.Connection.QuerySingleOrDefaultAsync<(string? Code, string? Reason)>(new CommandDefinition(
            "select refusal_code, refusal_reason from character_arrivals where move_id = @MoveId;",
            arrival,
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

    private enum Departure
    {
        Seal,
        Cancel,
        SetAside
    }

    private sealed record LockedCharacterRow(
        Guid AccountId,
        bool LivesHere,
        int Level,
        long Experience,
        long Currency,
        DateTime CreatedAt);

    private sealed record DepartureRow(
        int? Format,
        string? Content,
        string? Checksum,
        string? RefusalCode,
        string? RefusalReason)
    {
        public SealAnswer ToAnswer()
        {
            return Content is null
                ? new SealAnswer(null, new ErrorResponse(RefusalCode!, RefusalReason!))
                : new SealAnswer(new CharacterPackage(CharacterPackageKind.Full, Format!.Value, Content, Checksum!));
        }
    }
}
