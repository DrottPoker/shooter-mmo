using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.Server.Common.Networking;
using StackExchange.Redis;

namespace Mmorpg.GameService.Platform.Redis;

// The Redis connection of a module that uses it. CommandTimeout is how long the Redis client waits
// for a connection or a command's answer, apart from the readiness probe's timeout; a caller may
// wait less.
public sealed record RedisOptions(string ConnectionString, TimeSpan CommandTimeout)
{
    public const string CommandTimeoutKey = "Redis:CommandTimeoutMilliseconds";
    public const int DefaultCommandTimeoutMilliseconds = 2_000;

    public static RedisOptions Read(IConfiguration configuration, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var connectionString = ConfigurationValidation.RequireConnectionString(configuration, "Redis", errors);
        Validate(connectionString, errors);
        var commandTimeoutMilliseconds = configuration[CommandTimeoutKey] is null
            ? DefaultCommandTimeoutMilliseconds
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                CommandTimeoutKey,
                100,
                60_000,
                errors);
        return new RedisOptions(
            connectionString ?? string.Empty,
            TimeSpan.FromMilliseconds(commandTimeoutMilliseconds));
    }

    // The rule that only the Development environment may break: a real password instead of none or
    // one that the repository publishes.
    public IReadOnlyList<string> ErrorsOutsideDevelopment()
    {
        return ConfigurationValidation.IsPlaceholderPassword(Password(ConnectionString))
            ?
            [
                "ConnectionStrings:Redis has no password or a placeholder one; outside the Development environment Redis needs a real secret in password=."
            ]
            : [];
    }

    private static string? Password(string connectionString)
    {
        try
        {
            return ConfigurationOptions.Parse(connectionString).Password;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static void Validate(string? connectionString, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            RedisConnectionString.ParseRequiredEndpoint(connectionString);
        }
        catch (InvalidOperationException exception)
        {
            errors.Add($"ConnectionStrings:Redis is invalid: {exception.Message}");
        }
    }
}
