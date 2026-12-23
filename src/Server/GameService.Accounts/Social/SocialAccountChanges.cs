using Dapper;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Social;

// Names the accounts whose session, place in the world, or chat mute changed, so SocialService asks
// about them at once and never has to ask about every connection. A producer adds the note in the
// transaction that makes the change. The rows are the last that a transaction locks, and a
// statement that writes several takes them in ascending account id order.
internal static class SocialAccountChanges
{
    // Adds or renews the note of every given account.
    public static Task NoteAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(accountIds);
        return accountIds.Count == 0
            ? Task.CompletedTask
            : scope.Connection.ExecuteAsync(new CommandDefinition(
                """
                insert into social_account_changes (account_id)
                select distinct changed.account_id
                from unnest(@AccountIds::uuid[]) as changed(account_id)
                order by changed.account_id
                on conflict (account_id) do update set revision = default;
                """,
                new { AccountIds = accountIds.ToArray() },
                scope.Transaction,
                cancellationToken: cancellationToken));
    }
}
