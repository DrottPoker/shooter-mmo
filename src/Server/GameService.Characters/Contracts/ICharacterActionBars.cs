using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// The stored action bar of a character: its slots in order, each an item definition id or null
// for an empty slot. See docs/ABILITY_SYSTEM_DESIGN.md, The Ability Bar And The Action Bar.
public sealed record CharacterActionBarState(IReadOnlyList<string?> Slots)
{
    // The number of slots of every bar.
    public const int SlotCount = 10;
}

// Why a change of a bar was refused, as a stable code with a message, or null when it was stored.
public sealed record CharacterActionBarChange(CharacterActionBarState? ActionBar, string? ErrorCode, string? ErrorMessage)
{
    public static CharacterActionBarChange Stored(CharacterActionBarState actionBar) => new(actionBar, null, null);

    public static CharacterActionBarChange Refused(string code, string message) => new(null, code, message);
}

// Character action bars for other modules, always in the caller's transaction. Characters stores
// the shape of a bar only; the SimulationWorker, which holds the ability catalog, checks that
// every item on it is a consumable.
public interface ICharacterActionBars
{
    // The stored bar of an active character, or null when it never stored one, or does not exist
    // or is deleted. A character without a stored bar has an empty one.
    Task<CharacterActionBarState?> ReadAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);

    // Locks the active character FOR NO KEY UPDATE and stores its whole bar: exactly SlotCount
    // slots, each null or a definition id. The same item may stand in several slots.
    Task<CharacterActionBarChange> SaveAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        IReadOnlyList<string?> slots,
        CancellationToken cancellationToken);
}
