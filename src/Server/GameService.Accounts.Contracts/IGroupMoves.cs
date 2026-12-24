using System.Security.Cryptography;
using System.Text;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Contracts;

public enum CharacterPackageKind
{
    // The look of a character that no group has had yet. The group that unpacks it gives the
    // character what a new one starts with.
    Birth,

    // Everything that a character has in the group that sealed it.
    Full
}

// Everything that a character takes along to a group. The checksum is over the exact text, so a
// package that was damaged on its way or in a table is never unpacked.
public sealed record CharacterPackage(CharacterPackageKind Kind, int Format, string Content, string Checksum)
{
    public static CharacterPackage Create(CharacterPackageKind kind, int format, string content)
    {
        return new CharacterPackage(kind, format, content, ChecksumOf(content));
    }

    public bool IsIntact => string.Equals(Checksum, ChecksumOf(Content), StringComparison.Ordinal);

    private static string ChecksumOf(string content)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
    }
}

// What a group must offer before a character can live there: the format of the package, the look,
// and by the name of each catalog the definitions that the character uses, with the fingerprint of
// their structure. Without a fingerprint only the id has to be known.
public sealed record PackageNeeds(
    int Format,
    CharacterLook Look,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> Definitions);

// Takes a character out of play for a move. HomeNumber is the number that the character has in the
// group that seals it.
public sealed record SealOrder(Guid MoveId, Guid CharacterId, long HomeNumber, string ToGroup);

// The package of the sealed character, or why this move will never seal it.
public sealed record SealAnswer(CharacterPackage? Package, ErrorResponse? Refusal = null);

// A character that comes to live in a group. The directory gave the move its id and the character
// its next home number, which no other home of it ever had. ComesBack says that the group sealed
// the package itself and that the character has nowhere else to go.
public sealed record CharacterArrival(
    Guid MoveId,
    Guid CharacterId,
    Guid AccountId,
    string Name,
    string NormalizedName,
    long HomeNumber,
    CharacterPackage Package,
    bool ComesBack = false);

// The character lives in the group now, and Preview shows it, or Refusal says why it never will
// with this move. GroupMoveCodes.Moved says that it arrived and has left again since.
public sealed record ArrivalAnswer(CharacterPreview? Preview, ErrorResponse? Refusal = null);

// The codes of a group's answers that the directory acts on.
public static class GroupMoveCodes
{
    // The move was cancelled before the character was sealed, so the character may move again.
    public const string Cancelled = "character_move_cancelled";

    // The character lives in another group now, or has another home number. Whoever asked for it
    // must look up its home again.
    public const string Moved = "character_moved";
}

// A group's part of the moves of characters. Each method is one transaction with the move's id as
// its key, so it may be repeated, and a repeated call gets the same answer. Exactly one
// implementation is registered.
public interface IGroupMoves
{
    // What the character needs from the group that it moves to. Null when it does not live here with
    // this home number.
    Task<PackageNeeds?> DescribeAsync(Guid characterId, long homeNumber, CancellationToken cancellationToken);

    // Why a character with these needs cannot live here, or null when it can. Asked before the
    // character is sealed, so it stays where it is when the versions of two groups differ.
    Task<ErrorResponse?> CheckAsync(PackageNeeds needs, CancellationToken cancellationToken);

    // Takes the character out of play and packs everything that it has. The group refuses it for a
    // character that is in play or lives elsewhere, and for a move that was cancelled.
    Task<SealAnswer> SealAsync(SealOrder order, CancellationToken cancellationToken);

    // Makes sure that the move never seals the character. A move that did so already answers with
    // the package, which must then arrive.
    Task<SealAnswer> CancelAsync(SealOrder order, CancellationToken cancellationToken);

    // Unpacks the character. A move that the group refused stays refused, except for a character
    // that comes back: nothing is stored then, and the call is repeated until it arrives.
    Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken);

    // Says that the packages of these moves arrived, so the group may forget them in time.
    Task ConfirmAsync(IReadOnlyCollection<Guid> moveIds, CancellationToken cancellationToken);

    // For the opening check: every character that the group has or had, by id.
    Task<IReadOnlyList<Guid>> ReadCharacterIdsAsync(
        Guid afterCharacterId,
        int maximum,
        CancellationToken cancellationToken);

    // What the group knows of the characters, without those that it never had.
    Task<IReadOnlyList<CharacterEvidence>> FindEvidenceAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);

    // Takes a character out of the group whose home is somewhere newer. It is packed as for a move
    // and the package is kept for support, but it goes nowhere. Null when that was done, and
    // otherwise why not.
    Task<ErrorResponse?> SetAsideAsync(SealOrder order, CancellationToken cancellationToken);
}
