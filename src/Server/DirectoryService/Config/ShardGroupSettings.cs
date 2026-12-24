using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.DirectoryService.Config;

// One Shard Group that the directory serves: the secret of the calls in both directions, where its
// processes answer, and where players reach it when that is not the directory's own address. Not a
// record, so nothing that prints the configuration prints the secret.
//
// Configuration keys ignore case, but the id of a group is compared with its case, so the original
// casing of a key is the id.
internal sealed class ShardGroupSettings(
    string id,
    string secret,
    IReadOnlyList<Uri> serviceAddresses,
    string? publicAddress)
{
    public const string SecretSection = "ServiceAuthentication:ShardGroups";
    public const string Section = "ShardGroups";
    public const string ServiceAddressesKey = "ServiceAddresses";
    public const string PublicAddressKey = "PublicAddress";

    private const int MinimumSecretLength = 32;

    public string Id { get; } = id;

    public string Secret { get; } = secret;

    public IReadOnlyList<Uri> ServiceAddresses { get; } = serviceAddresses;

    public string? PublicAddress { get; } = publicAddress;

    // Every group in the order of its id. An error names its key and never a value.
    public static IReadOnlyList<ShardGroupSettings> Read(
        IConfiguration configuration,
        bool isDevelopment,
        ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var secrets = configuration.GetSection(SecretSection).GetChildren()
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        var groups = configuration.GetSection(Section).GetChildren()
            .ToDictionary(entry => entry.Key, StringComparer.Ordinal);
        var ids = secrets.Keys.Union(groups.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
        {
            errors.Add(
                $"{Section}:<groupId>:{ServiceAddressesKey} and {SecretSection}:<groupId> must name at least one Shard Group.");
        }

        ValidateSecretsDiffer(secrets, errors);

        return [.. ids.Select(id =>
        {
            ValidateId(id, errors);
            return new ShardGroupSettings(
                id,
                ReadSecret(id, secrets, isDevelopment, errors),
                ReadServiceAddresses(id, groups.GetValueOrDefault(id), errors),
                ReadPublicAddress(id, groups.GetValueOrDefault(id), errors));
        })];
    }

    private static void ValidateId(string id, ICollection<string> errors)
    {
        if (!ConfigurationValidation.IsValidIdentifier(id))
        {
            errors.Add($"{Section}:{id} must use a valid Shard Group identifier.");
        }
        else if (id == DirectoryOperations.DirectoryDatabase)
        {
            errors.Add($"{Section}:{id} is the name of the directory's own database, so no Shard Group can have it.");
        }
    }

    // The secret is all that tells one group from another, so with a shared one a group could speak
    // for another.
    private static void ValidateSecretsDiffer(Dictionary<string, string?> secrets, ICollection<string> errors)
    {
        foreach (var shared in secrets
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Value))
            .GroupBy(entry => entry.Value, StringComparer.Ordinal)
            .Where(entries => entries.Count() > 1))
        {
            var keys = shared.Select(entry => $"{SecretSection}:{entry.Key}").Order(StringComparer.Ordinal);
            errors.Add($"{string.Join(" and ", keys)} have the same secret. Every Shard Group needs one of its own.");
        }
    }

    private static string ReadSecret(
        string id,
        Dictionary<string, string?> secrets,
        bool isDevelopment,
        ICollection<string> errors)
    {
        var key = $"{SecretSection}:{id}";
        if (!secrets.TryGetValue(id, out var secret))
        {
            errors.Add($"{key} is required, because {Section}:{id} is configured.");
        }
        else if (string.IsNullOrWhiteSpace(secret) || secret.Length < MinimumSecretLength)
        {
            errors.Add($"{key} must be at least {MinimumSecretLength} characters.");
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

        return secret ?? string.Empty;
    }

    private static IReadOnlyList<Uri> ReadServiceAddresses(
        string id,
        IConfigurationSection? group,
        ICollection<string> errors)
    {
        var key = $"{Section}:{id}:{ServiceAddressesKey}";
        var value = group?[ServiceAddressesKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{key} is required for the Shard Group {id}.");
            return [];
        }

        if (!Server.Common.Networking.ServiceAddresses.TryParse(value, out var addresses, out var problem))
        {
            errors.Add($"{key} {problem}");
            return [];
        }

        return addresses;
    }

    private static string? ReadPublicAddress(string id, IConfigurationSection? group, ICollection<string> errors)
    {
        var value = group?[PublicAddressKey]?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (!IsPublicAddress(value))
        {
            errors.Add(
                $"{Section}:{id}:{PublicAddressKey} must be an absolute HTTP or HTTPS URL without user, query, and fragment, or a path that begins with exactly one '/'.");
        }

        return value;
    }

    // A client takes //host and /\host for another host.
    private static bool IsPublicAddress(string value)
    {
        if (value.Any(character => char.IsWhiteSpace(character) || character is '?' or '#' or '\\'))
        {
            return false;
        }

        return value[0] == '/'
            ? value.Length == 1 || value[1] != '/'
            : Uri.TryCreate(value, UriKind.Absolute, out var address)
                && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
                && address.Host.Length > 0
                && address.UserInfo.Length == 0;
    }
}
