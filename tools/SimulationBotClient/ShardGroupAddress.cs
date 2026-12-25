namespace Mmorpg.Tools.SimulationBotClient;

// Where a tool reaches the service of a Shard's group, by the rule of the Unity client: the
// directory, which the tool is configured with, names it for each Shard, as an address of its own or
// as a path below the configured one. A Shard that names none is reached at the configured address.
public static class ShardGroupAddress
{
    public static Uri Of(Uri configured, string? named)
    {
        ArgumentNullException.ThrowIfNull(configured);
        var text = named?.Trim() ?? string.Empty;
        if (text.StartsWith('/') && !text.StartsWith("//", StringComparison.Ordinal))
        {
            text = configured.ToString().TrimEnd('/') + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var address)
            && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
                ? address
                : configured;
    }

    // A path of the service there. A Uri that is built from two would drop the path of the address.
    public static Uri At(Uri address, string path)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(path);
        return new Uri(address.ToString().TrimEnd('/') + path);
    }
}
