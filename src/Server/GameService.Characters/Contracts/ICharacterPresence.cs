using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// Whether somebody still plays a character in this group. Exactly one implementation is registered,
// by the module that owns the plays and the simulation sessions.
public interface ICharacterPresence
{
    // Called while the character is locked, so no play of it can begin meanwhile. True for a
    // session, for a ticket and for a place that is kept.
    Task<bool> IsInPlayAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);
}
