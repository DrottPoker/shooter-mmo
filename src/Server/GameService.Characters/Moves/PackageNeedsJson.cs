using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Characters.Moves;

// The needs of a package as the tables of the moves hold them, which CharacterPackagesSql reads.
internal static class PackageNeedsJson
{
    public static string? Write(PackageNeeds? needs)
    {
        return needs is null ? null : JsonSerializer.Serialize(needs, JsonSerializerOptions.Web);
    }
}
