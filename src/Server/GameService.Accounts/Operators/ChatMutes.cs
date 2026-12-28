using Dapper;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Operators;

// Sets and lifts the chat mute of an account in the caller's transaction. The worker of the
// account's session and SocialService both refuse a muted player's messages, and both hear of it.
internal sealed class ChatMutes(AccountNotes notes)
{
    // Null when the account does not exist. The update locks the account, as a login does. The caller
    // commits and then sends the notes.
    public async Task<IReadOnlyList<PendingNotes>?> SetAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        ChatMute? mute,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        const string sql = """
            update accounts
            set chat_muted_until = case when @Minutes > 0 then now() + make_interval(mins => @Minutes) end,
                chat_mute_reason = @Reason,
                facts_revision = nextval('account_facts_revisions')
            where id = @AccountId;
            """;
        if (await scope.Connection.ExecuteAsync(new CommandDefinition(
            sql,
            new { AccountId = accountId, Minutes = mute?.Minutes ?? 0, Reason = mute?.ReasonCode },
            scope.Transaction,
            cancellationToken: cancellationToken)) != 1)
        {
            return null;
        }

        var pendingNotes = await notes.AddAsync(scope, accountId, [], cancellationToken);
        await SocialAccountChanges.NoteAsync(scope, [accountId], cancellationToken);
        return pendingNotes;
    }
}

// The reason is a code of at most 48 lowercase letters, digits, and underscores.
internal sealed record ChatMute(int Minutes, string ReasonCode);
