using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Config;

// Which Shard Group this is and how it reaches the directory: where its processes answer, and the
// secret of the calls in both directions. Not a record, so nothing that prints the configuration
// prints the secret.
internal sealed class DirectorySettings(string shardGroupId, IReadOnlyList<Uri> serviceAddresses, string secret)
{
    public const string ShardGroupIdKey = "Directory:ShardGroupId";
    public const string ServiceAddressesKey = "Directory:ServiceAddresses";
    public const string SecretKey = "Directory:Secret";

    // The id that the directory's settings have for the group. A game with one group leaves it out.
    public string ShardGroupId { get; } = shardGroupId;

    public IReadOnlyList<Uri> ServiceAddresses { get; } = serviceAddresses;

    public string Secret { get; } = secret;

    // An error names its key and never a value of it.
    public static DirectorySettings Read(IConfiguration configuration, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var shardGroupId = configuration[ShardGroupIdKey] ?? ShardGroups.First;
        ShardGroupIdSetting.Validate(ShardGroupIdKey, shardGroupId, errors);

        // The rule for a secret that the repository publishes differs by environment, which
        // GameServiceConfiguration checks with the others of that kind.
        var secret = configuration[SecretKey];
        ServiceSecretSetting.Validate(SecretKey, secret, isDevelopment: true, errors);
        return new DirectorySettings(
            shardGroupId, ReadAddresses(configuration[ServiceAddressesKey], errors), secret ?? string.Empty);
    }

    public IReadOnlyList<string> ErrorsOutsideDevelopment()
    {
        var errors = new List<string>();
        ServiceSecretSetting.Validate(SecretKey, Secret, isDevelopment: false, errors);
        return errors;
    }

    private static IReadOnlyList<Uri> ReadAddresses(string? value, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{ServiceAddressesKey} is required.");
            return [];
        }

        if (!Server.Common.Networking.ServiceAddresses.TryParse(value, out var addresses, out var problem))
        {
            errors.Add($"{ServiceAddressesKey} {problem}");
            return [];
        }

        return addresses;
    }
}
