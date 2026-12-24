using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Characters.Moves;

// The text of a full package. The rows of each table are the JSON that the database made of them,
// so nothing is lost on the way through this process. CharacterTableTests pins what a
// format holds.
internal sealed record PackedCharacter(
    int Level,
    long Experience,
    long Currency,
    DateTime CreatedAt,
    PackageNeeds Needs,
    IReadOnlyDictionary<string, JsonElement> Tables)
{
    public const int Format = 1;

    public CharacterPackage Seal()
    {
        return CharacterPackage.Create(
            CharacterPackageKind.Full,
            Format,
            JsonSerializer.Serialize(this, JsonSerializerOptions.Web));
    }

    public static PackedCharacter Read(CharacterPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return JsonSerializer.Deserialize<PackedCharacter>(package.Content, JsonSerializerOptions.Web)
            ?? throw new PackageRejectedException("The package is empty.");
    }
}

// The package does not fit into this group, however often it is tried.
internal sealed class PackageRejectedException : Exception
{
    public PackageRejectedException()
    {
    }

    public PackageRejectedException(string message)
        : base(message)
    {
    }

    public PackageRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
