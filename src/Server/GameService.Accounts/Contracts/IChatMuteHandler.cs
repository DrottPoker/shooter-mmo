using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Contracts;

// Lets a higher module react to a chat mute that was set or lifted, inside the transaction that
// changed it, so whoever enforces the mute hears about it. Exactly one implementation is
// registered.
public interface IChatMuteHandler
{
    Task OnChatMuteChangedAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken);
}
