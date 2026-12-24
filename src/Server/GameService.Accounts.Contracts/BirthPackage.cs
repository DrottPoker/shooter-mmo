using System.Text.Json;

namespace Mmorpg.GameService.Accounts.Contracts;

// The package of a character's first move, which the directory makes from the look that the
// character was created with.
public static class BirthPackage
{
    public const int Format = 1;

    public static CharacterPackage Create(CharacterLook look)
    {
        ArgumentNullException.ThrowIfNull(look);
        return CharacterPackage.Create(
            CharacterPackageKind.Birth,
            Format,
            JsonSerializer.Serialize(look, JsonSerializerOptions.Web));
    }

    public static CharacterLook Read(CharacterPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return JsonSerializer.Deserialize<CharacterLook>(package.Content, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The birth package is empty.");
    }
}
