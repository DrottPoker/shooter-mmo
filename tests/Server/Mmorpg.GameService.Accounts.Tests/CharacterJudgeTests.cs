using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts.Tests;

// Where the opening check decides that a character lives, for every way in which the directory and
// two groups can disagree about it.
public sealed class CharacterJudgeTests
{
    private const string One = "group-1";

    private const string Two = "group-2";

    private static readonly Guid Hero = Guid.NewGuid();

    private static readonly Guid Move = Guid.NewGuid();

    private static readonly HashSet<string> Nothing = [];

    private static readonly HashSet<string> OneClosed = [One];

    private static readonly HashSet<string> TwoClosed = [Two];

    private static readonly HashSet<string> DirectoryClosed = [ClosedDatabases.Directory];

    [Fact]
    public void ACharacterThatEverybodyAgreesAboutIsRight()
    {
        Assert.True(Judge(At(One, 3), OneClosed, Lives(One, 3)).IsRight);
        Assert.True(Judge(At(Two, 4), DirectoryClosed, Left(One, 3, Two, isSettled: true), Lives(Two, 4)).IsRight);
        Assert.True(Judge(At(null, 0), OneClosed).IsRight);
        Assert.True(Judge(null, OneClosed, Knew(One, 2)).IsRight);
    }

    [Fact]
    public void TheHighestHomeNumberWins()
    {
        var verdict = Judge(At(Two, 4), OneClosed, Lives(One, 3), Lives(Two, 4));

        Assert.Equal([new FoundHome(One, 3)], verdict.SetAside);
        Assert.Null(verdict.Entry);
        Assert.False(verdict.IsRight);
    }

    // The package is as old as the home that it left, and the character lives in a newer one.
    [Fact]
    public void ANewerHomeBeatsAPackage()
    {
        var verdict = Judge(At(Two, 4), TwoClosed, Left(One, 3, Two), Lives(Two, 4));

        Assert.Equal(One, Assert.Single(verdict.Superseded).GroupId);
        Assert.True(verdict.IsRight);
    }

    [Fact]
    public void ADirectoryThatIsBehindLearnsTheHome()
    {
        var entry = At(One, 3) with { LastNumber = 5, PreviewNumber = 3 };
        var verdict = Judge(entry, DirectoryClosed, Left(One, 3, Two, isSettled: true), Lives(Two, 6), Knew(One, 8));

        Assert.Equal(new EntryCorrection(new FoundHome(Two, 6), 8, Ended: null, HasArrived: false), verdict.Entry);
    }

    // A preview of a home that was lost would hide every later one.
    [Fact]
    public void ANewerPreviewThanTheHomeIsCorrected()
    {
        Assert.NotNull(Judge(At(One, 3) with { PreviewNumber = 4 }, OneClosed, Lives(One, 3)).Entry);
    }

    // A directory in which the move is still open, after it ended.
    [Theory]
    [InlineData(4, true)]
    [InlineData(6, true)]
    [InlineData(2, false)]
    public void AnOpenMoveThatIsOverEnds(long livingNumber, bool hasArrived)
    {
        var open = Opened(One, 3, Two, 4);
        var verdict = Judge(At(One, 3) with { LastNumber = 4, Open = open }, DirectoryClosed, Lives(Two, livingNumber));

        Assert.Equal(open, verdict.Entry?.Ended);
        Assert.Equal(hasArrived, verdict.Entry?.HasArrived);
        Assert.Null(verdict.Entry?.Start);
    }

    [Fact]
    public void AnOpenMoveGoesOn()
    {
        var open = Opened(One, 3, Two, 4);
        var entry = At(One, 3) with { LastNumber = 4, Open = open };

        // Not sealed yet, sealed, and with nothing left of it anywhere.
        Assert.Equal(open, Judge(entry, TwoClosed, Lives(One, 3)).GoOnWith);
        Assert.Equal(open, Judge(entry, TwoClosed, Left(One, 3, Two, moveId: Move)).GoOnWith);
        Assert.Equal(open, Judge(entry, OneClosed).GoOnWith);

        // It carries the package of an earlier move.
        var later = Opened(One, 3, Two, 5) with { MoveId = Guid.NewGuid(), PackageMoveId = Move };
        Assert.Equal(later, Judge(entry with { Open = later }, TwoClosed, Left(One, 3, Two, moveId: Move)).GoOnWith);
    }

    // The group forgot that the character came, so its package goes there again.
    [Fact]
    public void APackageThatNobodyHasGoesOn()
    {
        var verdict = Judge(At(Two, 4), TwoClosed, Left(One, 3, Two, isSettled: true, moveId: Move));

        var correction = Assert.IsType<EntryCorrection>(verdict.Entry);
        Assert.Equal((One, 3L), (correction.Home!.GroupId, correction.Home.Number));
        Assert.Equal((Move, Two), (correction.Start!.PackageMoveId, correction.Start.ToGroup));

        // A directory that is behind does not know where the package was going, but its group does.
        verdict = Judge(At(One, 3), DirectoryClosed, Left(One, 3, Two, moveId: Move));
        Assert.Equal(Two, verdict.Entry?.Start?.ToGroup);
    }

    [Fact]
    public void ACharacterThatNeverLeftItsFirstHomeIsBornAgain()
    {
        var verdict = Judge(At(Two, 1) with { IsBornAtHome = true }, TwoClosed);

        Assert.Null(verdict.Entry?.Home);
        Assert.Equal((null, Two), (verdict.Entry?.Start?.PackageMoveId, verdict.Entry?.Start?.ToGroup));
    }

    [Fact]
    public void ACharacterThatIsNowhereIsMissing()
    {
        Assert.True(Judge(At(Two, 4), TwoClosed).IsMissing);
        Assert.True(Judge(At(Two, 4), TwoClosed, Knew(One, 3)).IsMissing);

        // A group that has heard of it knows that it was born and lived on.
        Assert.True(Judge(At(Two, 1) with { IsBornAtHome = true }, TwoClosed, Knew(One, 3)).IsMissing);
    }

    // The first move of a new character needs only the directory and its new home.
    [Fact]
    public void AFirstMoveGoesOnBesideACheckOfAnotherGroup()
    {
        var open = Opened(null, 0, Two, 1);
        var entry = At(null, 0) with { LastNumber = 1, Open = open };

        Assert.True(Judge(entry, OneClosed).IsRight);
        Assert.True(Judge(entry, OneClosed, Lives(Two, 1)).IsRight);
        Assert.Equal(open, Judge(entry, TwoClosed).GoOnWith);
        Assert.Equal(open, Judge(entry, DirectoryClosed).GoOnWith);
        Assert.Equal(open, Judge(entry, TwoClosed, Lives(Two, 1)).Entry?.Ended);
    }

    [Fact]
    public void AnUnknownCharacterIsFoundInItsNewestHome()
    {
        Assert.Equal(
            new FoundHome(Two, 4), Judge(null, DirectoryClosed, Knew(One, 3), Lives(Two, 4)).Unknown);
        Assert.Equal(One, Judge(null, DirectoryClosed, Left(One, 5, Two), Knew(Two, 4)).Unknown?.GroupId);
    }

    // No lost seconds explain these, so nothing is touched.
    [Fact]
    public void WhatCannotBeExplainedIsAContradiction()
    {
        // The same number twice.
        Assert.NotNull(Judge(At(Two, 4), OneClosed, Lives(One, 4), Lives(Two, 4)).Contradiction);
        Assert.NotNull(Judge(At(Two, 4), OneClosed, Left(One, 4, Two), Lives(Two, 4)).Contradiction);

        // An older home in a group that never went back.
        Assert.NotNull(Judge(At(Two, 4), TwoClosed, Lives(One, 3), Lives(Two, 4)).Contradiction);
        Assert.NotNull(Judge(At(Two, 4), Nothing, Lives(One, 3), Lives(Two, 4)).Contradiction);
    }

    private static CharacterVerdict Judge(
        DirectoryEntry? entry,
        HashSet<string> closed,
        params GroupEvidence[] evidence)
    {
        return CharacterJudge.Judge(entry, evidence, closed);
    }

    private static DirectoryEntry At(string? homeGroup, long number)
    {
        return new DirectoryEntry(Hero, homeGroup, number, number, PreviewNumber: null, IsBornAtHome: false, Open: null);
    }

    private static OpenMove Opened(string? from, long fromNumber, string to, long toNumber)
    {
        return new OpenMove(Move, from, fromNumber, to, toNumber, null, Hero, Guid.Empty, "Hero", "HERO", null);
    }

    private static GroupEvidence Lives(string groupId, long number) => Evidence(groupId, number, number);

    // A group where the character was once.
    private static GroupEvidence Knew(string groupId, long highestNumber) => Evidence(groupId, null, highestNumber);

    private static GroupEvidence Left(
        string groupId,
        long number,
        string toGroup,
        bool isSettled = false,
        Guid? moveId = null)
    {
        return Evidence(
            groupId,
            null,
            number,
            new PackageEvidence(moveId ?? Guid.NewGuid(), PackageRole.Sealed, number, toGroup, "checksum", isSettled));
    }

    private static GroupEvidence Evidence(
        string groupId,
        long? livingNumber,
        long highestNumber,
        params PackageEvidence[] packages)
    {
        return new GroupEvidence(
            groupId,
            new CharacterEvidence(
                Hero, Guid.Empty, "Hero", "HERO", DateTime.UnixEpoch, livingNumber, highestNumber, packages));
    }
}
