using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Plays;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Which characters an account has, their unique names, and where their home is. The group that is a
// character's home has everything else about it.
internal sealed class CharacterService(
    NpgsqlDataSource dataSource,
    AccountsModuleOptions options,
    ShardGroups groups,
    CharacterMoves moves,
    CharacterPreviews previews,
    ILogger<CharacterService> logger)
{
    private const string NoGroupMessage = "No Shard answers right now. Try again in a moment.";

    // How long character select waits for a home before it shows the last preview from there.
    public static readonly TimeSpan PreviewTime = TimeSpan.FromSeconds(2);

    // How long a question that any group can answer waits before it goes to the next one too.
    public static readonly TimeSpan OtherGroupTime = TimeSpan.FromSeconds(2);

    // What character creation offers, from a group that also checks the look that comes of it.
    public async Task<ServiceResult<CharacterAppearanceCatalogResponse>> ReadAppearancesAsync(
        CancellationToken cancellationToken)
    {
        return await AskAnyGroupAsync(
            (group, token) => group.Characters.ReadAppearancesAsync(token), cancellationToken) is { } offered
            ? ServiceResult<CharacterAppearanceCatalogResponse>.Ok(offered)
            : ServiceResult<CharacterAppearanceCatalogResponse>.ServiceUnavailable(
                PlayService.ShardGroupUnavailableCode, NoGroupMessage);
    }

    // Each home answers for its own characters, so the list is right also while they change. A
    // character without a home, and one whose home does not answer, show their last preview.
    public async Task<ServiceResult<IReadOnlyCollection<CharacterResponse>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        CharacterEntry[] entries;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            entries = (await connection.QueryAsync<CharacterEntry>(new CommandDefinition(
                """
                select character.id as "Id", character.name as "Name", character.created_at as "CreatedAt",
                       character.home_group as "HomeGroup", stored.home_number as "PreviewHomeNumber",
                       stored.read_at as "PreviewReadAt", stored.preview::text as "Preview"
                from account_characters character
                left join account_character_previews stored on stored.character_id = character.id
                where character.account_id = @AccountId and character.deleted_at is null
                order by character.created_at, character.id;
                """,
                new { AccountId = accountId },
                cancellationToken: cancellationToken))).ToArray();
        }

        var shown = entries
            .Select(entry => entry.LastPreview)
            .OfType<CharacterPreview>()
            .ToDictionary(preview => preview.CharacterId);
        foreach (var (groupId, current) in await ReadFromHomesAsync(entries, cancellationToken))
        {
            await previews.StoreAsync(groupId, current, cancellationToken);
            foreach (var preview in current)
            {
                shown[preview.CharacterId] = preview;
            }
        }

        foreach (var entry in entries.Where(entry => !shown.ContainsKey(entry.Id)))
        {
            logger.LogWarning(
                "Character {CharacterId} is left out of character select, because its home {GroupId} does not answer and never did.",
                entry.Id,
                entry.HomeGroup);
        }

        return ServiceResult<IReadOnlyCollection<CharacterResponse>>.Ok(entries
            .Where(entry => shown.ContainsKey(entry.Id))
            .Select(entry => ToResponse(entry.Id, entry.Name, entry.CreatedAt, shown[entry.Id]))
            .ToArray());
    }

    // The directory creates the character alone: its name, its look, and no home. The group of its
    // first join gives it a home with what a new character starts with. While there is only one
    // group there is nothing to choose, so the character gets its home at once.
    public async Task<ServiceResult<CharacterResponse>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nameError = CharacterValidation.ValidateName(request.Name);
        if (nameError is not null)
        {
            return ServiceResult<CharacterResponse>.BadRequest("invalid_character_name", nameError);
        }

        var choices = request.Appearance?.Choices?
            .Select(choice => new CharacterLookChoice(choice?.Kind ?? "", choice?.Slot ?? "", choice?.Option ?? ""))
            .ToArray();
        var start = await AskAnyGroupAsync(
            (group, token) => group.Characters.PrepareAsync(request.Appearance?.BodyModel, choices, token),
            cancellationToken);
        if (start is null)
        {
            return ServiceResult<CharacterResponse>.ServiceUnavailable(
                PlayService.ShardGroupUnavailableCode, NoGroupMessage);
        }

        if (start.Error is { } lookError)
        {
            return ServiceResult<CharacterResponse>.BadRequest(lookError.Code, lookError.Message);
        }

        var name = request.Name!.Trim();
        var characterId = Guid.NewGuid();
        var created = await StoreAsync(accountId, characterId, name, start, cancellationToken);
        if (created.Value is not { } createdAt)
        {
            return new ServiceResult<CharacterResponse>(null, created.Error, created.StatusCode);
        }

        var preview = await GiveHomeAsync(characterId, cancellationToken) ?? BirthPreview(characterId, createdAt, start);
        return ServiceResult<CharacterResponse>.Ok(ToResponse(characterId, name, createdAt, preview));
    }

    // Any group knows the looks, so the first answer counts. The next group is asked when one fails or
    // is silent for a while, and the silent one may still answer. Null when none does.
    private async Task<TAnswer?> AskAnyGroupAsync<TAnswer>(
        Func<ShardGroup, CancellationToken, Task<TAnswer>> askAsync,
        CancellationToken cancellationToken)
        where TAnswer : class
    {
        using var others = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waiting = new Queue<ShardGroup>(groups.All);
        var asked = new List<Task<TAnswer?>>();
        try
        {
            while (waiting.Count > 0 || asked.Count > 0)
            {
                if (waiting.TryDequeue(out var group))
                {
                    asked.Add(AskAsync(group));
                }

                var answered = Task.WhenAny(asked);
                if (waiting.Count > 0
                    && await Task.WhenAny(answered, Task.Delay(OtherGroupTime, others.Token)) != answered)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    continue;
                }

                var first = await answered;
                asked.Remove(first);
                if (await first is { } answer)
                {
                    return answer;
                }
            }

            return null;
        }
        finally
        {
            await others.CancelAsync();
        }

        async Task<TAnswer?> AskAsync(ShardGroup group)
        {
            try
            {
                return await askAsync(group, others.Token);
            }
            catch (ShardGroupUnavailableException exception)
            {
                logger.LogWarning(exception, "Shard Group {GroupId} did not answer about the looks of characters.", group.Id);
                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }
    }

    // The creation time of the character, or why it was not created.
    private async Task<ServiceResult<DateTime?>> StoreAsync(
        Guid accountId,
        Guid characterId,
        string name,
        NewCharacterAnswer start,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The count sees every character that another creation of the account committed before
        // this one got the lock, because it is a statement of its own.
        var scope = new PostgresTransactionScope(connection, transaction);
        var admission = new PostgresBatch(scope);
        var account = admission.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, new { AccountId = accountId });
        var characterCount = admission.QuerySingleOrDefault<long>(
            "select count(*) from account_characters where account_id = @AccountId and deleted_at is null;",
            new { AccountId = accountId });
        var isReserved = admission.QuerySingleOrDefault<bool>(
            CharacterHolds.IsReservedSql, new { NormalizedName = name.ToUpperInvariant() });
        await admission.ExecuteAsync(cancellationToken);
        if (account.Value is null)
        {
            return ServiceResult<DateTime?>.NotFound("account_not_found", "Account was not found.");
        }

        if (isReserved.Value)
        {
            return NameTaken();
        }

        if (characterCount.Value >= options.MaxCharactersPerAccount)
        {
            return ServiceResult<DateTime?>.Conflict(
                "character_limit_reached",
                $"Account already has the maximum of {options.MaxCharactersPerAccount} characters.");
        }

        try
        {
            var birth = new PostgresBatch(scope);
            var createdAt = birth.QuerySingleOrDefault<DateTime?>(
                """
                insert into account_characters (id, account_id, name, normalized_name, home_number, birth_look)
                values (@Id, @AccountId, @Name, @NormalizedName, 0, @BirthLook::jsonb)
                returning created_at;
                """,
                new
                {
                    Id = characterId,
                    AccountId = accountId,
                    Name = name,
                    NormalizedName = name.ToUpperInvariant(),
                    BirthLook = JsonSerializer.Serialize(start.Look, JsonSerializerOptions.Web)
                });
            CharacterPreviews.AddStore(birth, [BirthPreview(characterId, DateTime.UtcNow, start)]);
            await birth.ExecuteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<DateTime?>.Ok(createdAt.Value);
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation
            && exception.ConstraintName == "account_characters_normalized_name_key")
        {
            return NameTaken();
        }
    }

    private static ServiceResult<DateTime?> NameTaken()
    {
        return ServiceResult<DateTime?>.Conflict("character_name_taken", "Character name is already taken.");
    }

    // The character exists, so whatever goes wrong here is no failure of its creation: its first
    // join gives it a home, or CharacterMoveHostedService does.
    private async Task<CharacterPreview?> GiveHomeAsync(Guid characterId, CancellationToken cancellationToken)
    {
        if (groups.All is not [var only])
        {
            return null;
        }

        try
        {
            return (await moves.BringAsync(characterId, only, playId: null, cancellationToken)).Preview;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Character {CharacterId} did not get its home at its creation.", characterId);
            return null;
        }
    }

    private async Task<IReadOnlyList<(string GroupId, IReadOnlyList<CharacterPreview> Previews)>> ReadFromHomesAsync(
        IReadOnlyCollection<CharacterEntry> entries,
        CancellationToken cancellationToken)
    {
        return await Task.WhenAll(entries
            .Where(entry => entry.HomeGroup is not null)
            .GroupBy(entry => entry.HomeGroup!, entry => entry.Id, StringComparer.Ordinal)
            .Select(async home => (home.Key, await ReadFromHomeAsync(home.Key, home.ToArray(), cancellationToken))));
    }

    private async Task<IReadOnlyList<CharacterPreview>> ReadFromHomeAsync(
        string groupId,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        if (groups.Find(groupId) is not { } group)
        {
            logger.LogError("Characters live in Shard Group {GroupId}, which does not exist.", groupId);
            return [];
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(PreviewTime);
        try
        {
            return await group.Characters.ReadPreviewsAsync(characterIds, limit.Token);
        }
        catch (Exception exception) when (
            exception is ShardGroupUnavailableException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "Shard Group {GroupId} did not show its characters.", groupId);
            return [];
        }
    }

    private static CharacterPreview BirthPreview(Guid characterId, DateTime createdAt, NewCharacterAnswer start)
    {
        return new CharacterPreview(
            characterId,
            HomeNumber: 0,
            createdAt,
            start.Currency,
            start.Level,
            start.Look.BodyModel,
            start.Look.Choices,
            HeadwearLowered: false,
            Equipment: []);
    }

    private static CharacterResponse ToResponse(Guid id, string name, DateTime createdAt, CharacterPreview preview)
    {
        return new CharacterResponse(id, name, preview.Currency, createdAt, preview.BodyModel, preview.Level)
        {
            Preview = new CharacterPreviewResponse(preview.Choices, preview.HeadwearLowered, preview.Equipment)
        };
    }

    private sealed record CharacterEntry(
        Guid Id,
        string Name,
        DateTime CreatedAt,
        string? HomeGroup,
        long? PreviewHomeNumber,
        DateTime? PreviewReadAt,
        string? Preview)
    {
        public CharacterPreview? LastPreview => Preview is null
            ? null
            : CharacterPreviews.Deserialize(Id, PreviewHomeNumber!.Value, PreviewReadAt!.Value, Preview);
    }
}
