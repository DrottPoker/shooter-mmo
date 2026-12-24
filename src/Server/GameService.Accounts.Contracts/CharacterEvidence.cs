namespace Mmorpg.GameService.Accounts.Contracts;

public enum PackageRole
{
    // The group sealed the character into the package.
    Sealed,

    // The opening check took the character out of the group, because another home of it is newer.
    SetAside,

    // The character came to the group with the package. A birth is no such arrival, and one that is
    // so old that its departure can be deleted is left out.
    Arrived
}

// A package that a group keeps. HomeNumber is the number that the character had when it was sealed
// or set aside, and the one that it got when it arrived. IsSettled says that nobody needs a sealed
// package any more, so it is deleted in time.
public sealed record PackageEvidence(
    Guid MoveId,
    PackageRole Role,
    long HomeNumber,
    string? ToGroup,
    string Checksum,
    bool IsSettled);

// What a group knows of a character that lives there or once did. LivingNumber is its home number
// while it lives there. HighestNumber is the highest one that the group ever heard of for it.
public sealed record CharacterEvidence(
    Guid CharacterId,
    Guid AccountId,
    string Name,
    string NormalizedName,
    DateTime CreatedAt,
    long? LivingNumber,
    long HighestNumber,
    IReadOnlyList<PackageEvidence> Packages);
