using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Content;

namespace Mmorpg.GameService.Characters;

internal sealed class CharacterAbilityBars : ICharacterAbilityBars
{
    public const string CharacterNotFoundCode = "character_not_found";
    public const string InvalidAbilityBarCode = "invalid_ability_bar";

    public async Task<CharacterAbilityBarState?> ReadAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var slots = await scope.Connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            """
            select bar.slots::text
            from character_ability_bars bar
            join characters character on character.id = bar.character_id
            where bar.character_id = @CharacterId
              and character.deleted_at is null;
            """,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return slots is null ? null : new CharacterAbilityBarState(Deserialize(slots));
    }

    public async Task<CharacterAbilityBarChange> SaveAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        IReadOnlyList<string?> slots,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var error = ShapeError(slots);
        if (error is not null)
        {
            return CharacterAbilityBarChange.Refused(InvalidAbilityBarCode, error);
        }

        if (!await LockActiveCharacterAsync(scope, characterId, cancellationToken))
        {
            return CharacterAbilityBarChange.Refused(CharacterNotFoundCode, "Character was not found.");
        }

        var stored = slots.ToArray();
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into character_ability_bars (character_id, slots)
            values (@CharacterId, @Slots::jsonb)
            on conflict (character_id) do update
            set slots = excluded.slots, updated_at = now();
            """,
            new { CharacterId = characterId, Slots = JsonSerializer.Serialize(stored) },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return CharacterAbilityBarChange.Stored(new CharacterAbilityBarState(stored));
    }

    // Why a bar does not have the stored shape, or null when it does: exactly SlotCount slots,
    // each null or a definition id. Whether an ability exists is the SimulationWorker's check.
    public static string? ShapeError(IReadOnlyList<string?>? slots)
    {
        if (slots is null || slots.Count != CharacterAbilityBarState.SlotCount)
        {
            return $"An ability bar has exactly {CharacterAbilityBarState.SlotCount} slots.";
        }

        for (var index = 0; index < slots.Count; index++)
        {
            var slot = slots[index];
            if (slot is not null && !ContentLayout.IsValidDefinitionId(slot))
            {
                return $"Slot {index + 1} holds no valid ability id.";
            }
        }

        return null;
    }

    private static string?[] Deserialize(string json)
    {
        return JsonSerializer.Deserialize<string?[]>(json) ?? [];
    }

    private static async Task<bool> LockActiveCharacterAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var locked = await scope.Connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            """
            select id
            from characters
            where id = @CharacterId
              and deleted_at is null
            for no key update;
            """,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return locked is not null;
    }
}
