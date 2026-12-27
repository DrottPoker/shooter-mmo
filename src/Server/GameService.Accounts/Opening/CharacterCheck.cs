using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;

namespace Mmorpg.GameService.Accounts.Opening;

// Compares where the characters live with what every group has of them. CharacterJudge decides, and
// this carries it out one step at a time and looks again after each, so a check that stopped
// halfway goes on where it was.
internal sealed class CharacterCheck(
    ClosedDatabases databases,
    ShardGroups groups,
    DirectoryEntries entries,
    CharacterMoves moves,
    AmountCheck amounts,
    CharacterHolds holds)
{
    // The most steps that a character needs: forget the older rows, correct the entry, and unpack
    // the package, with some room for what play does meanwhile in the groups that are open.
    private const int MaximumRounds = 6;

    public async Task RunAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        await OpeningRun.ForEachPageAsync(
            after => entries.ReadIdsAsync(after, OpeningRun.PageSize, cancellationToken),
            id => id,
            page => CheckAsync(run, page, cancellationToken));
        foreach (var group in groups.All)
        {
            await OpeningRun.ForEachPageAsync(
                after => group.Moves.ReadCharacterIdsAsync(after, OpeningRun.PageSize, cancellationToken),
                id => id,
                async page =>
                {
                    if (await entries.FindUnknownAsync(page, cancellationToken) is { Count: > 0 } unknown)
                    {
                        await CheckAsync(run, unknown, cancellationToken);
                    }
                });
        }
    }

    // The entries are read before the evidence. A character that comes to a group in between is then
    // found there, and never taken for lost.
    private async Task CheckAsync(
        OpeningRun run,
        IReadOnlyList<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        List<CharacterHold> found = [];
        var waiting = characterIds;
        for (var round = 1; waiting.Count > 0; round++)
        {
            var known = await entries.FindAsync(waiting, cancellationToken);
            var evidence = await FindEvidenceAsync(waiting, cancellationToken);
            if (run.Corrects)
            {
                await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
            }

            List<GroupEvidence[]> right = [];
            List<Guid> next = [];
            foreach (var characterId in waiting)
            {
                var entry = known.GetValueOrDefault(characterId);
                var ofCharacter = evidence[characterId].ToArray();
                var verdict = CharacterJudge.Judge(entry, ofCharacter, run.Closed);
                if (run.Corrects)
                {
                    await ForgetSupersededAsync(verdict, cancellationToken);
                }

                // A package that its group cannot take now, or fails at, waits there, as it does while
                // the game is open. The character arrives when the group can take it.
                if (verdict.IsRight || (verdict.GoOnWith is { } move && run.StuckMoves.Contains(move.MoveId)))
                {
                    right.Add(ofCharacter);
                }
                else if (round < MaximumRounds)
                {
                    next.Add(characterId);
                    if (run.Corrects)
                    {
                        await CorrectAsync(run, characterId, entry, ofCharacter, verdict, cancellationToken);
                    }
                }
                else if (HoldOf(run, characterId, entry, ofCharacter, verdict) is { } hold)
                {
                    found.Add(hold);
                }
                else
                {
                    run.Report($"Character {characterId}: {Describe(verdict)}.");
                }
            }

            found.AddRange(await amounts.FindAsync(right, cancellationToken));
            waiting = next;
        }

        await holds.HoldAsync(run, found, cancellationToken);
    }

    private async Task<ILookup<Guid, GroupEvidence>> FindEvidenceAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        var answers = await Task.WhenAll(groups.All.Select(async group =>
            (await group.Moves.FindEvidenceAsync(characterIds, cancellationToken))
                .Select(character => new GroupEvidence(group.Id, character))));
        return answers.SelectMany(answer => answer).ToLookup(known => known.Character.CharacterId);
    }

    // The next step towards the verdict.
    private async Task CorrectAsync(
        OpeningRun run,
        Guid characterId,
        DirectoryEntry? entry,
        GroupEvidence[] evidence,
        CharacterVerdict verdict,
        CancellationToken cancellationToken)
    {
        foreach (var older in verdict.SetAside)
        {
            // A character that is still in play there stays for now.
            var refusal = await Group(older.GroupId).Moves.SetAsideAsync(
                new SealOrder(Guid.NewGuid(), characterId, older.Number, older.GroupId), cancellationToken);
            if (refusal is not null)
            {
                return;
            }
        }

        if (verdict.Unknown is { } home)
        {
            await entries.RegisterAsync(
                evidence.First(known => known.GroupId == home.GroupId).Character,
                home,
                CharacterJudge.HighestOf(evidence),
                cancellationToken);
        }
        else if (verdict.Entry is { } correction)
        {
            await entries.CorrectAsync(entry!, correction, cancellationToken);
        }
        else if (verdict.GoOnWith is { } move)
        {
            await MakeRoomAsync(run, move, cancellationToken);
            var outcome = (await moves.SettleAsync(move, cancellationToken)).Outcome;

            // A failed move of a character that nobody has must end first, because only then the
            // check sees that the character is missing.
            if (outcome == MoveOutcome.Stuck
                || (outcome == MoveOutcome.Failed && (move.IsFirst || evidence.Any(known => known.HasCharacter))))
            {
                run.StuckMoves.Add(move.MoveId);
            }
        }
    }

    // A group that went back can still have an item that the package brings, from when somebody else
    // had it there. That copy is older, and the package could not be unpacked beside it.
    private async Task MakeRoomAsync(OpeningRun run, OpenMove move, CancellationToken cancellationToken)
    {
        if (move.FromGroup is null || !run.Closed.Contains(move.ToGroup))
        {
            return;
        }

        var packages = await Group(move.FromGroup).Items.ReadPackagesAsync([move.SealingMoveId], cancellationToken);
        var arriving = packages
            .SelectMany(package => package.Items)
            .Select(item => new ItemCopy(item.ItemId, item.MoveCount + 1, HasEnded: false))
            .ToArray();
        if (arriving.Length > 0)
        {
            await Group(move.ToGroup).Items.SetAsideOlderAsync(arriving, cancellationToken);
        }
    }

    private async Task ForgetSupersededAsync(CharacterVerdict verdict, CancellationToken cancellationToken)
    {
        foreach (var ofGroup in verdict.Superseded.GroupBy(home => home.GroupId))
        {
            await Group(ofGroup.Key).Moves.ConfirmAsync(
                ofGroup.Select(home => home.Package!.MoveId).ToArray(), cancellationToken);
        }
    }

    private static CharacterHold? HoldOf(
        OpeningRun run,
        Guid characterId,
        DirectoryEntry? entry,
        GroupEvidence[] evidence,
        CharacterVerdict verdict)
    {
        if (verdict.IsMissing)
        {
            return new CharacterHold(
                characterId, run.ClosingId, CharacterHolds.Missing, new { entry!.HomeGroup, entry.HomeNumber });
        }

        if (verdict.Unknown is not { } home)
        {
            return null;
        }

        var character = evidence.First(known => known.GroupId == home.GroupId).Character;
        return new CharacterHold(
            characterId,
            run.ClosingId,
            CharacterHolds.Unknown,
            new { character.AccountId, character.Name, HomeGroup = home.GroupId, HomeNumber = home.Number },
            character.NormalizedName);
    }

    private static string Describe(CharacterVerdict verdict)
    {
        return verdict.Contradiction
            ?? (verdict.SetAside is [var older, ..] ? $"{older.GroupId} still has it with the older home number {older.Number}"
                : verdict.GoOnWith is { } move ? $"its move {move.MoveId} to {move.ToGroup} does not end"
                : "its entry in the directory is not where it lives");
    }

    private ShardGroup Group(string groupId)
    {
        return groups.Find(groupId)
            ?? throw new ShardGroupUnavailableException($"Shard Group {groupId} does not exist.");
    }
}
