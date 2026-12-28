using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.GameService.Platform.Security;

// What a secret between the services must be, on every side that reads it. An error names the key
// and never the value.
public static class ServiceSecretSetting
{
    public static void Validate(string key, string? secret, bool isDevelopment, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (string.IsNullOrWhiteSpace(secret) || secret.Length < ServiceKey.MinimumLength)
        {
            errors.Add($"{key} must be at least {ServiceKey.MinimumLength} characters.");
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
