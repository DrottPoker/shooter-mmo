using System.Globalization;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Operators;

// The bans of accounts. A banned account cannot log in, and a ban ends the login that the account
// has, so a ban that counts and a login never exist together. One whose end has passed counts no more.
internal static class AccountBans
{
    public const string BannedCode = "account_banned";

    // The condition on a row of account_bans, over the alias ban, that it counts now.
    public const string CountsSql = "(ban.banned_until is null or ban.banned_until > now())";

    // Locks the account and reads the ban that counts. The two are statements of their own, because
    // only a statement that begins after the lock sees what the holder before it committed.
    public static async Task<AccountBan?> LockAndReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, new { AccountId = accountId });
        var ban = batch.QuerySingleOrDefault<AccountBan>(
            $"""
            select ban.reason as "Reason", ban.banned_at as "BannedAt", ban.banned_until as "BannedUntil"
            from account_bans ban
            where ban.account_id = @AccountId and {CountsSql};
            """,
            new { AccountId = accountId });
        await batch.ExecuteAsync(cancellationToken);
        return ban.Value;
    }
}

// The reason is for the operators, so the message to the player does not name it.
internal sealed record AccountBan(string Reason, DateTime BannedAt, DateTime? BannedUntil)
{
    public string Message => BannedUntil is { } until
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"This account is banned until {until.ToUniversalTime():yyyy-MM-dd HH:mm} UTC.")
        : "This account is banned.";
}
