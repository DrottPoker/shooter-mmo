using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;

namespace Mmorpg.GameService.Accounts.Opening;

// What the directory has about a character. LastNumber is the highest home number that it gave or
// spent. IsBornAtHome says that the character never left the home that its first move gave it, so
// its birth is all that it can be made of again.
internal sealed record DirectoryEntry(
    Guid CharacterId,
    string? HomeGroup,
    long HomeNumber,
    long LastNumber,
    long? PreviewNumber,
    bool IsBornAtHome,
    OpenMove? Open);

// What one group knows about it.
internal sealed record GroupEvidence(string GroupId, CharacterEvidence Character)
{
    // The character lives there, or left in a package that the group keeps.
    public bool HasCharacter =>
        Character.LivingNumber is not null || Character.Packages.Any(package => package.Role == PackageRole.Sealed);
}

// A home that the opening check found: the rows of the character, or the package that left it.
internal sealed record FoundHome(string GroupId, long Number, PackageEvidence? Package = null);

// The move that the check starts: with the package of an earlier move, or without one the birth.
internal sealed record NewMove(Guid MoveId, Guid? PackageMoveId, string ToGroup);

// How the directory's entry becomes right. Without a home the character has none. Ended is the open
// move that is over, and HasArrived whether the character came where it led or further.
internal sealed record EntryCorrection(
    FoundHome? Home,
    long HighestNumber,
    OpenMove? Ended,
    bool HasArrived,
    NewMove? Start = null);

// What the check does about one character, and what it cannot do anything about.
internal sealed record CharacterVerdict
{
    public static CharacterVerdict Right { get; } = new();

    // The older homes, whose groups forget the character.
    public IReadOnlyList<FoundHome> SetAside { get; init; } = [];

    // The packages that nobody needs any more, which their groups can delete in time.
    public IReadOnlyList<FoundHome> Superseded { get; init; } = [];

    // The open move that goes on, or ends where it began.
    public OpenMove? GoOnWith { get; init; }

    public EntryCorrection? Entry { get; init; }

    // The newest home of a character that the directory does not know.
    public FoundHome? Unknown { get; init; }

    // Nobody has the character, and nothing is left to make it of.
    public bool IsMissing { get; init; }

    // Something that no lost seconds explain.
    public string? Contradiction { get; init; }

    public bool IsRight =>
        SetAside.Count == 0 && GoOnWith is null && Entry is null && Unknown is null && !IsMissing && Contradiction is null;
}

// Decides where a character lives when the databases do not agree, as docs/SCALING_DESIGN.md
// describes under Backups And Restores. The highest home number that somebody really has wins. A
// package that left a home is newer than the rows of that home and older than any later home.
internal static class CharacterJudge
{
    public static CharacterVerdict Judge(
        DirectoryEntry? entry,
        IReadOnlyCollection<GroupEvidence> evidence,
        IReadOnlySet<string> closed)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(closed);
        var rows = evidence
            .Where(known => known.Character.LivingNumber is not null)
            .Select(known => new FoundHome(known.GroupId, known.Character.LivingNumber!.Value))
            .ToArray();
        var packages = evidence
            .SelectMany(known => known.Character.Packages
                .Where(package => package.Role == PackageRole.Sealed)
                .Select(package => new FoundHome(known.GroupId, package.HomeNumber, package)))
            .ToArray();
        FoundHome[] homes = [.. rows, .. packages];
        var winner = homes.MaxBy(home => (home.Number, home.Package is not null));
        if (winner is null)
        {
            return entry is null ? CharacterVerdict.Right : JudgeWithoutHome(entry, evidence, closed);
        }

        if (homes.FirstOrDefault(home => home != winner && home.Number == winner.Number) is { } equal)
        {
            return Contradict(
                $"{winner.GroupId} and {equal.GroupId} both have it with home number {winner.Number}");
        }

        var losers = rows.Where(home => home != winner).ToArray();
        if (losers.FirstOrDefault(home => !closed.Contains(home.GroupId)) is { } open)
        {
            return Contradict(
                $"{open.GroupId}, which is not closed, has it with home number {open.Number} and {winner.GroupId} with {winner.Number}");
        }

        if (entry is null)
        {
            return new CharacterVerdict { Unknown = winner };
        }

        var highest = HighestOf(evidence);
        var verdict = winner.Package is { } package
            ? JudgePackage(entry, winner, package, highest)
            : JudgeRows(entry, winner, highest, closed);
        return verdict with
        {
            SetAside = losers,
            Superseded = packages.Where(home => home != winner && !home.Package!.IsSettled).ToArray()
        };
    }

    public static long HighestOf(IReadOnlyCollection<GroupEvidence> evidence)
    {
        return evidence.Select(known => known.Character.HighestNumber).DefaultIfEmpty(0).Max();
    }

    private static CharacterVerdict JudgeRows(
        DirectoryEntry entry,
        FoundHome winner,
        long highest,
        IReadOnlySet<string> closed)
    {
        var move = entry.Open;
        if (move is { HasPackage: false } && move.FromGroup == winner.GroupId && move.FromNumber == winner.Number)
        {
            return new CharacterVerdict { GoOnWith = move };
        }

        if (move is not null && IsUnderWay(move, closed))
        {
            return CharacterVerdict.Right;
        }

        return move is null
            && entry.HomeGroup == winner.GroupId
            && entry.HomeNumber == winner.Number
            && entry.LastNumber >= highest
            && !(entry.PreviewNumber > winner.Number)
                ? CharacterVerdict.Right
                : new CharacterVerdict
                {
                    Entry = new EntryCorrection(winner, highest, move, HasArrived: winner.Number >= move?.ToNumber)
                };
    }

    // The character left and nobody has it since, so its package goes on: where the directory last
    // saw it, or where it was going.
    private static CharacterVerdict JudgePackage(
        DirectoryEntry entry,
        FoundHome winner,
        PackageEvidence package,
        long highest)
    {
        var move = entry.Open;
        if (move is not null && move.SealingMoveId == package.MoveId)
        {
            return new CharacterVerdict { GoOnWith = move };
        }

        var target = entry.HomeNumber > winner.Number ? entry.HomeGroup! : package.ToGroup!;
        return new CharacterVerdict
        {
            Entry = new EntryCorrection(
                winner,
                highest,
                move,
                HasArrived: winner.Number >= move?.ToNumber,
                new NewMove(Guid.NewGuid(), package.MoveId, target))
        };
    }

    // Nobody has the character. One without a home waits for its first join.
    private static CharacterVerdict JudgeWithoutHome(
        DirectoryEntry entry,
        IReadOnlyCollection<GroupEvidence> evidence,
        IReadOnlySet<string> closed)
    {
        var move = entry.Open;
        var highest = HighestOf(evidence);
        if (entry.HomeNumber == 0)
        {
            if (move is not null)
            {
                return IsUnderWay(move, closed) ? CharacterVerdict.Right : new CharacterVerdict { GoOnWith = move };
            }

            return entry.LastNumber >= highest
                ? CharacterVerdict.Right
                : new CharacterVerdict { Entry = new EntryCorrection(Home: null, highest, Ended: null, HasArrived: false) };
        }

        // The home that it leaves writes down that it has nothing, so nothing leaves it later.
        if (move is { HasPackage: false })
        {
            return new CharacterVerdict { GoOnWith = move };
        }

        return entry.IsBornAtHome && evidence.Count == 0
            ? new CharacterVerdict
            {
                Entry = new EntryCorrection(
                    Home: null,
                    highest,
                    move,
                    HasArrived: false,
                    new NewMove(Guid.NewGuid(), PackageMoveId: null, entry.HomeGroup!))
            }
            : new CharacterVerdict { IsMissing = true };
    }

    // The first move of a new character goes on beside the check when neither side of it is closed.
    private static bool IsUnderWay(OpenMove move, IReadOnlySet<string> closed)
    {
        return move.IsFirst && !closed.Contains(ClosedDatabases.Directory) && !closed.Contains(move.ToGroup);
    }

    private static CharacterVerdict Contradict(string why)
    {
        return new CharacterVerdict { Contradiction = why };
    }
}
