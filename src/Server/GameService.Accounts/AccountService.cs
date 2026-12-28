using Dapper;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Accounts.Operators;
using Mmorpg.GameService.Accounts.PasswordHashing;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

internal sealed class AccountService(
    NpgsqlDataSource dataSource,
    SessionService sessionService,
    PasswordHashingLane passwordHashing,
    SessionRevocationBulkhead revocationBulkhead,
    AccountNotes notes,
    ClosedDatabases databases,
    ILogger<AccountService> logger)
{
    public const string AuthBusyCode = "auth_busy";

    public async Task<ServiceResult<AuthResponse>> RegisterAsync(
        RegisterAccountRequest request,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("[AUTH] Validating account registration details.");

        var emailError = AccountValidation.ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return ServiceResult<AuthResponse>.BadRequest("invalid_email", emailError);
        }

        var usernameError = AccountValidation.ValidateUsername(request.Username);
        if (usernameError is not null)
        {
            return ServiceResult<AuthResponse>.BadRequest("invalid_username", usernameError);
        }

        var passwordError = AccountValidation.ValidatePassword(request.Password);
        if (passwordError is not null)
        {
            return ServiceResult<AuthResponse>.BadRequest("invalid_password", passwordError);
        }

        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        var email = request.Email!.Trim();
        var username = request.Username!.Trim();
        var normalizedEmail = email.ToUpperInvariant();
        var normalizedUsername = username.ToUpperInvariant();
        var hashing = await passwordHashing.HashAsync(request.Password!, cancellationToken);
        if (hashing.Refused)
        {
            return Busy<AuthResponse>(hashing.RetryAfter!.Value);
        }

        var passwordHash = hashing.Value;
        var accountId = Guid.NewGuid();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        var existingAccount = await FindExistingAccountAsync(
            connection,
            normalizedEmail,
            normalizedUsername,
            cancellationToken);

        if (existingAccount == "email")
        {
            return ServiceResult<AuthResponse>.Conflict("email_already_used", "Email is already registered.");
        }

        if (existingAccount == "username")
        {
            return ServiceResult<AuthResponse>.Conflict("username_already_used", "Username is already taken.");
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            const string insertAccountSql = """
                insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
                values (@Id, @Email, @NormalizedEmail, @Username, @NormalizedUsername, @PasswordHash);
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                insertAccountSql,
                new
                {
                    Id = accountId,
                    Email = email,
                    NormalizedEmail = normalizedEmail,
                    Username = username,
                    NormalizedUsername = normalizedUsername,
                    PasswordHash = passwordHash
                },
                transaction,
                cancellationToken: cancellationToken));

            var session = await sessionService.CreateSessionAsync(
                connection,
                transaction,
                accountId,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            await sessionService.TryCacheSessionAsync(
                accountId,
                username,
                session.SessionId,
                session.Token,
                session.ExpiresAt,
                cancellationToken);

            logger.LogInformation(
                "[AUTH] Account {AccountId} with username {Username} registered and logged in.",
                accountId,
                username);

            return ServiceResult<AuthResponse>.Ok(new AuthResponse(
                accountId,
                username,
                session.SessionId,
                session.Token,
                session.ExpiresAt));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<AuthResponse>.Conflict("account_already_exists", "Email or username is already used.");
        }
    }

    public async Task<ServiceResult<AuthResponse>> LoginAsync(
        LoginAccountRequest request,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("[AUTH] Validating login credentials.");

        if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrWhiteSpace(request.Password))
        {
            return ServiceResult<AuthResponse>.BadRequest("invalid_login", "Login and password are required.");
        }

        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        var normalizedLogin = request.Login.Trim().ToUpperInvariant();

        const string sql = """
            select id as "Id", username as "Username", password_hash as "PasswordHash"
            from accounts
            where normalized_email = @Login or normalized_username = @Login;
            """;

        AccountLoginRow? account;
        await using (var lookupConnection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            account = await lookupConnection.QuerySingleOrDefaultAsync<AccountLoginRow>(
                new CommandDefinition(sql, new { Login = normalizedLogin }, cancellationToken: cancellationToken));
        }

        // The pooled connection is released before the CPU-bound hash check. An unknown login
        // is verified against the lane's unknown-account hash, so it costs the same and is
        // refused the same way as a known one.
        var verification = await passwordHashing.VerifyAsync(
            request.Password,
            account?.PasswordHash,
            cancellationToken);
        if (verification.Refused)
        {
            return Busy<AuthResponse>(verification.RetryAfter!.Value);
        }

        if (account is null || !verification.Value)
        {
            logger.LogWarning("[AUTH] Login rejected because the supplied credentials were invalid.");
            return ServiceResult<AuthResponse>.Unauthorized("invalid_credentials", "Login or password is incorrect.");
        }

        // The revocation writes the tombstones of the replaced sessions to Redis inside the
        // transaction, so the slot that bounds how many callers may be in that section is taken
        // before the connection. It is given back with the connection, before the wait for the group.
        using var revocationSlot = await revocationBulkhead.TryEnterAsync(cancellationToken);
        if (revocationSlot is null)
        {
            return Busy<AuthResponse>(SessionRevocationBulkhead.RetryAfter);
        }

        (Guid SessionId, string Token, DateTime ExpiresAt, int ReplacedSessionCount, IReadOnlyList<PendingNotes> Notes) session;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            // Under the account's lock, so a ban either is read here or ends the login that this makes.
            if (await AccountBans.LockAndReadAsync(connection, transaction, account.Id, cancellationToken) is { } ban)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogWarning("[AUTH] Login rejected because account {AccountId} is banned.", account.Id);
                return ServiceResult<AuthResponse>.Forbidden(AccountBans.BannedCode, ban.Message);
            }

            try
            {
                session = await sessionService.ReplaceSessionAsync(
                    connection,
                    transaction,
                    account.Id,
                    cancellationToken);
            }
            catch (SessionCacheInvalidationUnavailableException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ServiceResult<AuthResponse>.ServiceUnavailable(
                    "session_cache_invalidation_unavailable",
                    "Login could not replace the active session safely because the distributed session cache is unavailable.");
            }

            await transaction.CommitAsync(cancellationToken);
        }

        revocationSlot.Dispose();

        // The old login is over in the directory, and its character hears of it now.
        await notes.SendAsync(session.Notes);
        await sessionService.TryCacheSessionAsync(
            account.Id,
            account.Username,
            session.SessionId,
            session.Token,
            session.ExpiresAt,
            cancellationToken);

        logger.LogInformation(
            "[AUTH] Account {AccountId} with username {Username} logged in and replaced {ReplacedSessionCount} previous active sessions.",
            account.Id,
            account.Username,
            session.ReplacedSessionCount);

        return ServiceResult<AuthResponse>.Ok(new AuthResponse(
            account.Id,
            account.Username,
            session.SessionId,
            session.Token,
            session.ExpiresAt));
    }

    public async Task<ServiceResult<AccountProfileResponse>> GetProfileAsync(
        Guid accountId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select id as "AccountId", email as "Email", username as "Username", created_at as "CreatedAt"
            from accounts
            where id = @AccountId;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var profile = await connection.QuerySingleOrDefaultAsync<AccountProfileResponse>(
            new CommandDefinition(sql, new { AccountId = accountId }, cancellationToken: cancellationToken));

        return profile is null
            ? ServiceResult<AccountProfileResponse>.NotFound("account_not_found", "Account was not found.")
            : ServiceResult<AccountProfileResponse>.Ok(profile);
    }

    // Too many passwords are being hashed; the caller tries again after Retry-After.
    private static ServiceResult<T> Busy<T>(TimeSpan retryAfter)
    {
        return ServiceResult<T>.ServiceUnavailable(
            AuthBusyCode,
            "Too many logins and registrations are being processed. Try again after the Retry-After interval.",
            retryAfter);
    }

    private static async Task<string?> FindExistingAccountAsync(
        NpgsqlConnection connection,
        string normalizedEmail,
        string normalizedUsername,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select
                case
                    when normalized_email = @NormalizedEmail then 'email'
                    when normalized_username = @NormalizedUsername then 'username'
                end
            from accounts
            where normalized_email = @NormalizedEmail or normalized_username = @NormalizedUsername
            limit 1;
            """;

        return await connection.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(
                sql,
                new { NormalizedEmail = normalizedEmail, NormalizedUsername = normalizedUsername },
                cancellationToken: cancellationToken));
    }

    private sealed record AccountLoginRow(Guid Id, string Username, string PasswordHash);
}
