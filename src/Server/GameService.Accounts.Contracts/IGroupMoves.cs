using System.Security.Cryptography;
using System.Text;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Contracts;

public enum CharacterPackageKind
{
    // The look of a character that no group has had yet. The group that unpacks it gives the
    // character what a new one starts with.
    Birth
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

// A character that comes to live in a group. The directory gave the move its id and the character
// its next home number, which no other home of it ever had.
public sealed record CharacterArrival(
    Guid MoveId,
    Guid CharacterId,
    Guid AccountId,
    string Name,
    string NormalizedName,
    long HomeNumber,
    CharacterPackage Package);

// The character lives in the group now, and Preview shows it, or Refusal says why it never will
// with this move.
public sealed record ArrivalAnswer(CharacterPreview? Preview, ErrorResponse? Refusal = null);

// A group's part of the moves of characters. Each method is one transaction with the move's id as
// its key, so it may be repeated, and a repeated call gets the same answer. Exactly one
// implementation is registered.
public interface IGroupMoves
{
    // Unpacks the character. A move that the group refused stays refused.
    Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken);
}
