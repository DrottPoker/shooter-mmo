using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Operator commands only. No moderation endpoint on the player API.
public static class ChatCommandLine
{
    public static async Task<int?> TryRunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length == 0 || args[0] is not ("chat-mute" or "chat-unmute"))
        {
            return null;
        }

        var minutes = 0;
        var mute = args[0] == "chat-mute";
        if (args.Length != (mute ? 4 : 2) || !Guid.TryParse(args[1], out var accountId)
            || (mute && (!int.TryParse(args[2], out minutes) || minutes <= 0
                || args[3].Length is < 1 or > 48
                || args[3].Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '_'))))
        {
            await Console.Error.WriteLineAsync(
                "Usage: chat-mute <account-id> <positive-minutes> <reason_code> | chat-unmute <account-id>");
            return 1;
        }

        if (await services.GetRequiredService<ClosedDatabases>().IsDirectoryClosedAsync(CancellationToken.None))
        {
            await Console.Error.WriteLineAsync("The directory is closed until it has been checked. Try again afterwards.");
            return 1;
        }

        const string sql = """
            update accounts
            set chat_muted_until = case when @Minutes > 0 then now() + make_interval(mins => @Minutes) end,
                chat_mute_reason = @Reason,
                facts_revision = nextval('account_facts_revisions')
            where id = @AccountId;
            """;
        var notes = services.GetRequiredService<AccountNotes>();
        IReadOnlyList<PendingNotes> pendingNotes;
        await using (var connection = await services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            if (await connection.ExecuteAsync(
                sql,
                new { AccountId = accountId, Minutes = minutes, Reason = mute ? args[3] : null },
                transaction) != 1)
            {
                await Console.Error.WriteLineAsync("Account not found.");
                return 1;
            }

            // The worker of the account's session and SocialService both refuse a muted player's
            // messages. The update locked the account, as a login does.
            var scope = new PostgresTransactionScope(connection, transaction);
            pendingNotes = await notes.AddAsync(scope, accountId, [], CancellationToken.None);
            await SocialAccountChanges.NoteAsync(scope, [accountId], CancellationToken.None);
            await transaction.CommitAsync();
        }

        await notes.SendAsync(pendingNotes);
        await Console.Out.WriteLineAsync(mute ? "Chat mute set." : "Chat mute lifted.");
        return 0;
    }
}
