using Mmorpg.GameService.Accounts.PasswordHashing;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Redis;

namespace Mmorpg.GameService.Accounts;

// An account session ends at the earlier of its last activity plus SessionIdleLifetime and its
// login plus SessionMaximumLifetime, unless a character of it is in the World.
public sealed record AccountsModuleOptions(
    TimeSpan SessionIdleLifetime,
    TimeSpan SessionMaximumLifetime,
    int AuthenticationPermitLimit,
    TimeSpan AuthenticationRateLimitWindow,
    int MaxCharactersPerAccount,
    RedisOptions Redis)
{
    public const string SessionIdleLifetimeDaysKey = "Auth:SessionIdleLifetimeDays";
    public const string SessionMaximumLifetimeDaysKey = "Auth:SessionMaximumLifetimeDays";
    public const string RemovedSessionLifetimeHoursKey = "Auth:SessionLifetimeHours";

    // Read by its own factory after the core settings are valid.
    public RedisAccelerationOptions RedisAcceleration { get; init; } = RedisAccelerationOptions.Disabled;

    // The password hashing lane; optional settings with defaults.
    public PasswordHashingOptions PasswordHashing { get; init; } = PasswordHashingOptions.Default;

    public static AccountsModuleOptions ReadCore(
        IConfiguration configuration,
        ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var redis = RedisOptions.Read(configuration, errors);
        var sessionIdleLifetimeDays = ConfigurationValidation.ValidateIntRange(
            configuration,
            SessionIdleLifetimeDaysKey,
            1,
            365,
            errors);
        var sessionMaximumLifetimeDays = ConfigurationValidation.ValidateIntRange(
            configuration,
            SessionMaximumLifetimeDaysKey,
            1,
            3_650,
            errors);
        if (sessionMaximumLifetimeDays < sessionIdleLifetimeDays)
        {
            errors.Add($"{SessionMaximumLifetimeDaysKey} must be at least {SessionIdleLifetimeDaysKey}.");
        }

        // A removed key fails the start instead of being ignored: a deployment that still sets
        // it would believe its logins end after that many hours.
        if (configuration[RemovedSessionLifetimeHoursKey] is not null)
        {
            errors.Add(
                $"{RemovedSessionLifetimeHoursKey} was removed; {SessionIdleLifetimeDaysKey} and {SessionMaximumLifetimeDaysKey} set how long a login lasts.");
        }

        var authenticationPermitLimit = ConfigurationValidation.ValidateIntRange(
            configuration,
            "RateLimiting:Authentication:PermitLimit",
            1,
            1_000,
            errors);
        var authenticationWindowSeconds = ConfigurationValidation.ValidateIntRange(
            configuration,
            "RateLimiting:Authentication:WindowSeconds",
            1,
            3_600,
            errors);
        var maxCharactersPerAccount = ConfigurationValidation.ValidatePositiveInt(
            configuration,
            "Game:MaxCharactersPerAccount",
            errors);
        var passwordHashing = PasswordHashingOptions.Read(configuration, errors);

        return new AccountsModuleOptions(
            TimeSpan.FromDays(sessionIdleLifetimeDays),
            TimeSpan.FromDays(sessionMaximumLifetimeDays),
            authenticationPermitLimit,
            TimeSpan.FromSeconds(authenticationWindowSeconds),
            maxCharactersPerAccount,
            redis)
        {
            PasswordHashing = passwordHashing
        };
    }
}
