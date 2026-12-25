using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.GameService.Accounts.Calls;

// What the secret of a Shard Group must be, on both sides of the calls. An error names the key and
// never the value.
public static class ShardGroupSecretSetting
{
    public const int MinimumLength = 32;

    public static void Validate(string key, string? secret, bool isDevelopment, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (string.IsNullOrWhiteSpace(secret) || secret.Length < MinimumLength)
        {
            errors.Add($"{key} must be at least {MinimumLength} characters.");
        }
        else if (secret.Any(character => character is < '!' or > '~'))
        {
            // It is sent in a header, which takes nothing else.
            errors.Add($"{key} may hold only printable ASCII characters without white space.");
        }
        else if (ConfigurationValidation.IsPlaceholderSecret(secret))
        {
            errors.Add($"{key} still has a placeholder value.");
        }
        else if (!isDevelopment && ConfigurationValidation.IsRepositorySecret(secret))
        {
            errors.Add(
                $"{key} is a secret that the repository publishes; outside the Development environment it needs a real secret.");
        }
    }
}
