using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Characters.Persistence;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters;

internal sealed class CharacterActionBars : ICharacterActionBars
{
    public const string CharacterNotFoundCode = "character_not_found";
    public const string InvalidActionBarCode = "invalid_action_bar";

    public async Task<CharacterActionBarState?> ReadAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var slots = await CharacterSlotBarStorage.ReadAsync(
            scope,
            """
            select bar.slots::text
            from character_action_bars bar
            join characters character on character.id = bar.character_id
            where bar.character_id = @CharacterId
              and character.deleted_at is null;
            """,
            characterId,
            cancellationToken);
        return slots is null ? null : new CharacterActionBarState(slots);
    }

    public async Task<CharacterActionBarChange> SaveAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        IReadOnlyList<string?> slots,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var error = ShapeError(slots);
        if (error is not null)
        {
            return CharacterActionBarChange.Refused(InvalidActionBarCode, error);
        }

        var stored = await CharacterSlotBarStorage.SaveAsync(
            scope,
            """
            insert into character_action_bars (character_id, slots)
            values (@CharacterId, @Slots::jsonb)
            on conflict (character_id) do update
            set slots = excluded.slots, updated_at = now();
            """,
            characterId,
            slots,
            cancellationToken);
        return stored is null
            ? CharacterActionBarChange.Refused(CharacterNotFoundCode, "Character was not found.")
            : CharacterActionBarChange.Stored(new CharacterActionBarState(stored));
    }

    // Why a bar does not have the stored shape, or null when it does: exactly SlotCount slots,
    // each null or a definition id. Whether an item is a consumable is the SimulationWorker's check.
    public static string? ShapeError(IReadOnlyList<string?>? slots)
    {
        return CharacterSlotBarStorage.ShapeError(slots, CharacterActionBarState.SlotCount, "An action bar", "item");
    }
}
