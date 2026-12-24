using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// Items returns the roster's equipment in the same slot order as the inventory.
public interface ICharacterPreviewEquipment
{
    Task<ILookup<Guid, CharacterPreviewItem>> ReadAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);
}
