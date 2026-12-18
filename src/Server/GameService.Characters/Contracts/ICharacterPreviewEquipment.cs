using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// Only the visual identity of a worn item belongs on the account screen.
public sealed record CharacterPreviewItem(string EquipmentSlotId, string DefinitionId);

// Items returns the roster's equipment in the same slot order as the inventory.
public interface ICharacterPreviewEquipment
{
    Task<ILookup<Guid, CharacterPreviewItem>> ReadAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);
}
