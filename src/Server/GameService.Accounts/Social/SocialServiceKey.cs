using Mmorpg.GameService.Platform.Security;

namespace Mmorpg.GameService.Accounts.Social;

internal sealed class SocialServiceKey(string? configured, bool development, TimeProvider clock, params string[] searchRoots)
    : ServiceKey(Setting, configured, development, clock, searchRoots)
{
    public const string Setting = "Social:ServiceKey";
}
