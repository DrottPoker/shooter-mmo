using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Telemetry;

namespace Mmorpg.DirectoryService.Config;

// Every validated DirectoryService setting, loaded once before any service is registered. What moved
// here with the directory has the keys that it has in GameService.
internal sealed record DirectoryServiceConfiguration(
    PlatformOptions Platform,
    AccountsModuleOptions Accounts,
    AccountRateLimits AccountRateLimits,
    IReadOnlyList<ShardGroupSettings> ShardGroups,
    ImportSettings Import,
    TelemetryOptions Telemetry)
{
    // One startup error lists every missing or invalid key.
    public static DirectoryServiceConfiguration Load(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var isDevelopment = environment.IsDevelopment();
        var errors = new List<string>();
        var platform = PlatformOptions.Read(DirectoryServiceIdentity.Value, configuration, errors);
        var accounts = AccountsModuleOptions.ReadCore(configuration, errors);
        var accountRateLimits = AccountRateLimits.Read(configuration, errors);
        var redisAcceleration = ReadOwnErrors(
            () => RedisAccelerationOptions.FromConfiguration(configuration), RedisAccelerationOptions.Disabled, errors);
        var telemetry = ReadOwnErrors(
            () => TelemetryOptions.FromConfiguration(configuration), TelemetryOptions.Disabled, errors);
        var shardGroups = ShardGroupSettings.Read(configuration, isDevelopment, errors);
        var import = ImportSettings.Read(configuration, errors);
        OperatorAuthentication.ValidateKey(configuration, isDevelopment, errors);
        errors.AddRange(platform.Retention.WindowErrors(isDevelopment));
        if (!isDevelopment)
        {
            errors.AddRange(platform.ErrorsOutsideDevelopment());
            errors.AddRange(accounts.Redis.ErrorsOutsideDevelopment());
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "DirectoryService configuration is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, errors.Select(error => $"- {error}")));
        }

        return new DirectoryServiceConfiguration(
            platform,
            accounts with { RedisAcceleration = redisAcceleration },
            accountRateLimits,
            shardGroups,
            import,
            telemetry);
    }

    // An option set that reports its own errors, one on each line.
    private static T ReadOwnErrors<T>(Func<T> read, T whenInvalid, List<string> errors)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException exception)
        {
            errors.AddRange(exception.Message.Split(
                '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return whenInvalid;
        }
    }
}
