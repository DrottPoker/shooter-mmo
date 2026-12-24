using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.WorldData.Characters;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Which characters an account has, their unique names, and where their home is. The group that is a
// character's home has everything else about it.
internal sealed class CharacterService(
    NpgsqlDataSource dataSource,
    AccountsModuleOptions options,
    IGroupCharacters groupCharacters)
{
    public async Task<ServiceResult<IReadOnlyCollection<CharacterResponse>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        CharacterEntry[] entries;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            entries = (await connection.QueryAsync<CharacterEntry>(new CommandDefinition(
                """
                select id as "Id", name as "Name", created_at as "CreatedAt"
                from account_characters
                where account_id = @AccountId and deleted_at is null
                order by created_at, id;
                """,
                new { AccountId = accountId },
                cancellationToken: cancellationToken))).ToArray();
        }

        if (entries.Length == 0)
        {
            return ServiceResult<IReadOnlyCollection<CharacterResponse>>.Ok([]);
        }

        var previews = await groupCharacters.ReadPreviewsAsync(
            entries.Select(entry => entry.Id).ToArray(),
            cancellationToken);
        return ServiceResult<IReadOnlyCollection<CharacterResponse>>.Ok(entries
            .Where(entry => previews.ContainsKey(entry.Id))
            .Select(entry => ToResponse(entry, previews[entry.Id]))
            .ToArray());
    }

    public async Task<ServiceResult<CharacterResponse>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken)
    {
        var nameError = CharacterValidation.ValidateName(request.Name);
        if (nameError is not null)
        {
            return ServiceResult<CharacterResponse>.BadRequest("invalid_character_name", nameError);
        }

        var look = groupCharacters.ResolveLook(
            request.Appearance?.BodyModel,
            request.Appearance?.Choices?
                .Select(choice => new CharacterAppearanceChoice(choice?.Kind!, choice?.Slot!, choice?.Option!))
                .ToArray());
        if (look.Error is { } lookError)
        {
            return ServiceResult<CharacterResponse>.BadRequest(lookError.Code, lookError.Message);
        }

        var name = request.Name!.Trim();
        var normalizedName = name.ToUpperInvariant();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            // The count sees every character that another creation of the account committed before
            // this one got the lock, because it is a statement of its own.
            var scope = new PostgresTransactionScope(connection, transaction);
            var batch = new PostgresBatch(scope);
            var account = batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, new { AccountId = accountId });
            var characterCount = batch.QuerySingleOrDefault<long>(
                "select count(*) from account_characters where account_id = @AccountId and deleted_at is null;",
                new { AccountId = accountId });
            await batch.ExecuteAsync(cancellationToken);
            if (account.Value is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ServiceResult<CharacterResponse>.NotFound("account_not_found", "Account was not found.");
            }

            if (characterCount.Value >= options.MaxCharactersPerAccount)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ServiceResult<CharacterResponse>.Conflict(
                    "character_limit_reached",
                    $"Account already has the maximum of {options.MaxCharactersPerAccount} characters.");
            }

            // The directory's row decides the name before the group hears of the character.
            var entry = await connection.QuerySingleAsync<CharacterEntry>(new CommandDefinition(
                """
                insert into account_characters (id, account_id, name, normalized_name, home_group, home_number)
                values (@Id, @AccountId, @Name, @NormalizedName, @HomeGroup, @HomeNumber)
                returning id as "Id", name as "Name", created_at as "CreatedAt";
                """,
                new
                {
                    Id = Guid.NewGuid(),
                    AccountId = accountId,
                    Name = name,
                    NormalizedName = normalizedName,
                    CharacterHome.HomeGroup,
                    CharacterHome.HomeNumber
                },
                transaction,
                cancellationToken: cancellationToken));
            var preview = await groupCharacters.CreateAsync(
                scope,
                new NewCharacter(entry.Id, accountId, name, normalizedName, look.BodyModel, look.Choices),
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<CharacterResponse>.Ok(ToResponse(entry, preview));
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation
            && exception.ConstraintName == "account_characters_normalized_name_key")
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<CharacterResponse>.Conflict("character_name_taken", "Character name is already taken.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static CharacterResponse ToResponse(CharacterEntry entry, CharacterPreview preview)
    {
        return new CharacterResponse(
            entry.Id,
            entry.Name,
            preview.Currency,
            entry.CreatedAt,
            preview.BodyModel,
            preview.Level)
        {
            Preview = new CharacterPreviewResponse(preview.Choices, preview.HeadwearLowered, preview.Equipment)
        };
    }

    private sealed record CharacterEntry(Guid Id, string Name, DateTime CreatedAt);
}
