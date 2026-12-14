using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Characters.Persistence;
using Mmorpg.GameService.Platform.Database;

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
        var slots = await CharacterSlotBarStorage.ReadAsync(
            scope,
            """
            select bar.slots::text
            from character_ability_bars bar
            join characters character on character.id = bar.character_id
            where bar.character_id = @CharacterId
              and character.deleted_at is null;
            """,
            characterId,
            cancellationToken);
        return slots is null ? null : new CharacterAbilityBarState(slots);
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

        var stored = await CharacterSlotBarStorage.SaveAsync(
            scope,
            """
            insert into character_ability_bars (character_id, slots)
            values (@CharacterId, @Slots::jsonb)
            on conflict (character_id) do update
            set slots = excluded.slots, updated_at = now();
            """,
            characterId,
            slots,
            cancellationToken);
        return stored is null
            ? CharacterAbilityBarChange.Refused(CharacterNotFoundCode, "Character was not found.")
            : CharacterAbilityBarChange.Stored(new CharacterAbilityBarState(stored));
    }

    // Why a bar does not have the stored shape, or null when it does: exactly SlotCount slots,
    // each null or a definition id. Whether an ability exists is the SimulationWorker's check.
    public static string? ShapeError(IReadOnlyList<string?>? slots)
    {
        return CharacterSlotBarStorage.ShapeError(slots, CharacterAbilityBarState.SlotCount, "An ability bar", "ability");
    }
}
