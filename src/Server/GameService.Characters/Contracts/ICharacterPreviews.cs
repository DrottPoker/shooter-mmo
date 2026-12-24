using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// What character select shows of the group's characters, for the module that reports it to the
// directory.
public interface ICharacterPreviews
{
    // The previews of those of the characters that live in the group, from one snapshot. Opens its
    // own connection.
    Task<IReadOnlyList<CharacterPreview>> ReadAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);

    // The same in the caller's transaction.
    Task<IReadOnlyList<CharacterPreview>> ReadAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);
}
