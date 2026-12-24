using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Contracts;

// A character was inserted in the caller's transaction.
public sealed record CharacterCreated(Guid CharacterId, Guid AccountId);

// Lets a higher module create its own per-character state in the transaction that brings a new
// character to its first home, so a character never exists there without it. Exactly one
// implementation is registered.
public interface ICharacterLifecycleHandler
{
    // The balance that OnCharacterCreatedAsync gives a new character. Opens its own connection.
    Task<long> ReadStartingCurrencyAsync(CancellationToken cancellationToken);

    Task OnCharacterCreatedAsync(
        PostgresTransactionScope scope,
        CharacterCreated characterCreated,
        CancellationToken cancellationToken);
}
