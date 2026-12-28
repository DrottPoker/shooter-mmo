using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Operators;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// Operator commands only. No moderation endpoint on the player API; the operator routes do the same.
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

        IReadOnlyList<PendingNotes>? pendingNotes;
        await using (var connection = await services.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            pendingNotes = await services.GetRequiredService<ChatMutes>().SetAsync(
                new PostgresTransactionScope(connection, transaction),
                accountId,
                mute ? new ChatMute(minutes, args[3]) : null,
                CancellationToken.None);
            if (pendingNotes is null)
            {
                await Console.Error.WriteLineAsync("Account not found.");
                return 1;
            }

            await transaction.CommitAsync();
        }

        await services.GetRequiredService<AccountNotes>().SendAsync(pendingNotes);
        await Console.Out.WriteLineAsync(mute ? "Chat mute set." : "Chat mute lifted.");
        return 0;
    }
}
