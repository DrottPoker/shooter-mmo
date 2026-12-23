using System.Diagnostics.CodeAnalysis;

namespace Mmorpg.Server.Common.Networking;

// The addresses of one service, as one setting names them: one URL, or several separated by
// semicolons when the service runs as several processes that answer for each other.
public static class ServiceAddresses
{
    public const char Separator = ';';

    // Several addresses must be plain origins, because a call keeps its own path and only changes
    // the process it goes to. A single address is taken as it is.
    public static bool TryParse(
        string value,
        [NotNullWhen(true)] out IReadOnlyList<Uri>? addresses,
        [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(value);

        addresses = null;
        var parts = value.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var parsed = new List<Uri>(parts.Length);
        foreach (var part in parts)
        {
            if (!Uri.TryCreate(part, UriKind.Absolute, out var address)
                || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrWhiteSpace(address.Host))
            {
                problem = "must be an absolute HTTP or HTTPS URL, or several separated by semicolons.";
                return false;
            }

            parsed.Add(address);
        }

        if (parsed.Count == 0)
        {
            problem = "must be an absolute HTTP or HTTPS URL, or several separated by semicolons.";
            return false;
        }

        if (parsed.Count > 1)
        {
            if (parsed.Any(address => address.PathAndQuery != "/" || address.Fragment.Length > 0 || address.UserInfo.Length > 0))
            {
                problem = "must name each of several addresses by scheme, host, and port only.";
                return false;
            }

            if (parsed.Distinct().Count() != parsed.Count)
            {
                problem = "must not name the same address twice.";
                return false;
            }
        }

        addresses = parsed;
        problem = null;
        return true;
    }
}
