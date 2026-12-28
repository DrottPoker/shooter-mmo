using Mmorpg.Server.Common.Configuration;

namespace Mmorpg.GameService.Platform.Security;

// The secret of a caller that is no player and no Shard Group. Without one its routes answer
// nobody. The local initializer may run after the service, so in Development a missing key is
// looked for in the .env file until it is there. Once configured, the key stays fixed for the
// lifetime of the host, like every other credential.
public class ServiceKey(
    string setting,
    string? configured,
    bool development,
    TimeProvider clock,
    params string[] searchRoots)
{
    public const int MinimumLength = 32;

    private readonly Lock gate = new();
    private DateTimeOffset retryAt;
    private volatile string? key = configured;

    public string? Get()
    {
        if (key is null && development)
        {
            TryLoadMissingKey();
        }

        return key is { Length: >= MinimumLength } value ? value : null;
    }

    private void TryLoadMissingKey()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (key is not null || now < retryAt)
            {
                return;
            }

            retryAt = now.AddSeconds(1);
            try
            {
                using var local = new ConfigurationManager();
                local.AddOptionalDotEnvFile(searchRoots);
                if (local[setting] is { Length: >= MinimumLength } candidate)
                {
                    key = candidate;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A missing, locked or incomplete file leaves only the routes of this caller off.
            }
        }
    }
}
