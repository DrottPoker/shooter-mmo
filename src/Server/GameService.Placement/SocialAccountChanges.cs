using Dapper;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement;

// Names the accounts whose session, place in the world, or chat mute changed, so SocialService asks
// about them at once and never has to ask about every connection. A producer adds the note in the
// transaction that makes the change. The rows are the last that a Placement statement locks, and a
// statement that writes several takes them in ascending account id order.
internal static class SocialAccountChanges
{
    // Adds or renews the note of every account that the given query of account ids returns.
    public static string NoteSql(string accountIdsQuery)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountIdsQuery);
        return $"""
            insert into social_account_changes (account_id)
            select distinct changed.account_id
            from ({accountIdsQuery}) changed(account_id)
            order by changed.account_id
            on conflict (account_id) do update set revision = default
            """;
    }

    public static Task NoteAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            NoteSql("select @AccountId::uuid") + ";",
            new { AccountId = accountId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }
}
