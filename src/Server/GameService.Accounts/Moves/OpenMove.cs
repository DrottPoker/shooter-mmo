using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Accounts.Moves;

// A move that has not ended, with what the groups must know of the character. FromGroup is null for
// a first move. PackageMoveId is the earlier move whose package this one carries: home after another
// group refused it, or where the opening check sends it.
internal sealed record OpenMove(
    Guid MoveId,
    string? FromGroup,
    long FromNumber,
    string ToGroup,
    long ToNumber,
    Guid? PackageMoveId,
    Guid CharacterId,
    Guid AccountId,
    string Name,
    string NormalizedName,
    string? BirthLook)
{
    public const string Sql = """
        select move.id as "MoveId",
               move.from_group as "FromGroup",
               move.from_number as "FromNumber",
               move.to_group as "ToGroup",
               move.to_number as "ToNumber",
               move.package_move_id as "PackageMoveId",
               character.id as "CharacterId",
               character.account_id as "AccountId",
               character.name as "Name",
               character.normalized_name as "NormalizedName",
               character.birth_look::text as "BirthLook"
        from character_moves move
        join account_characters character on character.id = move.character_id
        where move.ended_at is null
        """;

    public bool IsFirst => FromGroup is null;

    // The character left before this move began, so it has no home until it arrives.
    public bool HasPackage => PackageMoveId is not null;

    // The group sealed the package itself, and the character has nowhere else to go.
    public bool ComesBack => HasPackage && string.Equals(FromGroup, ToGroup, StringComparison.Ordinal);

    // The move that sealed the character, or that will.
    public Guid SealingMoveId => PackageMoveId ?? MoveId;

    public SealOrder ToSealOrder() => new(SealingMoveId, CharacterId, FromNumber, ToGroup);

    public CharacterPackage BirthPackage()
    {
        var look = BirthLook is null
            ? null
            : JsonSerializer.Deserialize<CharacterLook>(BirthLook, JsonSerializerOptions.Web);
        return Contracts.BirthPackage.Create(
            look ?? throw new InvalidOperationException($"Character {CharacterId} has no look."));
    }

    public CharacterArrival ToArrival(CharacterPackage package)
    {
        return new CharacterArrival(
            MoveId, CharacterId, AccountId, Name, NormalizedName, ToNumber, package, ComesBack);
    }
}
