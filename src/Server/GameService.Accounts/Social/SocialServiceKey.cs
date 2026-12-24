using Mmorpg.Server.Common.Configuration;

namespace Mmorpg.GameService.Accounts.Social;

// The local initializer may run after GameService. Once configured, the key
// stays fixed for the lifetime of the host, like every other credential.
internal sealed class SocialServiceKey(string? configured, bool development, TimeProvider clock, params string[] searchRoots)
{
    public const string Setting = "Social:ServiceKey";

    private readonly Lock gate = new();
    private DateTimeOffset retryAt;
    private volatile string? key = configured;

    public string? Get()
    {
        if (key is null && development)
        {
            TryLoadMissingKey();
        }

        return key is { Length: >= 32 } value ? value : null;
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
                if (local[Setting] is { Length: >= 32 } candidate)
                {
                    key = candidate;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A missing, locked or incomplete file leaves only social access disabled.
            }
        }
    }
}
