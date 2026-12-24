using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Accounts.Opening;

// Gold and stacks cannot be followed one by one. A character that left a group in the seconds that
// the group lost may carry what others there have again, or lack what they no longer have. Its
// package is compared with what its old group remembers of it.
internal sealed class AmountCheck(ShardGroups groups)
{
    // The holds of the characters that came with other amounts than their old group remembers.
    public async Task<IReadOnlyList<CharacterHold>> FindAsync(
        IReadOnlyCollection<GroupEvidence[]> characters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characters);
        var arrivals = characters.SelectMany(FindUnexplained).ToArray();
        if (arrivals.Length == 0)
        {
            return [];
        }

        var contents = await ReadAsync(
            arrivals.SelectMany(arrival => new[] { arrival.Package, arrival.Earlier }).OfType<KeptPackage>(),
            cancellationToken);
        return arrivals
            .Select(arrival => (
                arrival.CharacterId,
                arrival.Package.MoveId,
                Difference: Compare(
                    arrival.Earlier is null ? null : contents.GetValueOrDefault(arrival.Earlier),
                    contents.GetValueOrDefault(arrival.Package))))
            .Where(arrival => arrival.Difference is not null)
            .Select(arrival => new CharacterHold(
                arrival.CharacterId, arrival.MoveId, CharacterHolds.AmountsDiffer, arrival.Difference!))
            .ToArray();
    }

    // The arrivals whose package no group remembers to have sealed, each with the state of the
    // character before it that a group still has.
    private static IEnumerable<Arrival> FindUnexplained(GroupEvidence[] character)
    {
        var packages = character
            .SelectMany(known => known.Character.Packages.Select(package => (known.GroupId, Package: package)))
            .ToArray();
        var sealedChecksums = packages
            .Where(kept => kept.Package.Role == PackageRole.Sealed)
            .Select(kept => kept.Package.Checksum)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (groupId, arrived) in packages.Where(kept =>
            kept.Package.Role == PackageRole.Arrived && !sealedChecksums.Contains(kept.Package.Checksum)))
        {
            var earlier = packages
                .Where(kept => kept.Package.Role != PackageRole.Arrived && kept.Package.HomeNumber < arrived.HomeNumber)
                .OrderByDescending(kept => kept.Package.HomeNumber)
                .Select(kept => new KeptPackage(kept.GroupId, kept.Package.MoveId))
                .FirstOrDefault();
            yield return new Arrival(
                character[0].Character.CharacterId, new KeptPackage(groupId, arrived.MoveId), earlier);
        }
    }

    private async Task<IReadOnlyDictionary<KeptPackage, PackageContents>> ReadAsync(
        IEnumerable<KeptPackage> packages,
        CancellationToken cancellationToken)
    {
        var contents = new Dictionary<KeptPackage, PackageContents>();
        foreach (var ofGroup in packages.Distinct().GroupBy(package => package.GroupId))
        {
            var group = groups.Find(ofGroup.Key)!;
            var read = await group.Items.ReadPackagesAsync(
                ofGroup.Select(package => package.MoveId).ToArray(), cancellationToken);
            foreach (var package in read)
            {
                contents[new KeptPackage(ofGroup.Key, package.MoveId)] = package;
            }
        }

        return contents;
    }

    // Null when nothing of what counts differs. An item that is no stack may be new, because it can
    // be followed: an older copy of it was set aside.
    internal static object? Compare(PackageContents? earlier, PackageContents? arrived)
    {
        if (earlier is null || arrived is null)
        {
            return new { Before = earlier?.MoveId, Currency = arrived?.Currency, IsUnknown = true };
        }

        PackedItem[] all = [.. earlier.Items, .. arrived.Items];
        var stacks = all
            .Where(item => item.IsStack)
            .Select(item => item.DefinitionId)
            .ToHashSet(StringComparer.Ordinal);
        var differentStacks = stacks
            .Select(definitionId => new
            {
                DefinitionId = definitionId,
                Before = QuantityOf(earlier, definitionId),
                After = QuantityOf(arrived, definitionId)
            })
            .Where(stack => stack.Before != stack.After)
            .OrderBy(stack => stack.DefinitionId, StringComparer.Ordinal)
            .ToArray();
        var arrivedIds = arrived.Items.Select(item => item.ItemId).ToHashSet();
        var missing = earlier.Items
            .Where(item => !stacks.Contains(item.DefinitionId) && !arrivedIds.Contains(item.ItemId))
            .Select(item => new { item.ItemId, item.DefinitionId })
            .ToArray();
        return earlier.Currency == arrived.Currency && differentStacks.Length == 0 && missing.Length == 0
            ? null
            : new
            {
                Before = earlier.MoveId,
                Currency = new { Before = earlier.Currency, After = arrived.Currency },
                Stacks = differentStacks,
                Missing = missing
            };
    }

    private static long QuantityOf(PackageContents package, string definitionId)
    {
        return package.Items
            .Where(item => string.Equals(item.DefinitionId, definitionId, StringComparison.Ordinal))
            .Sum(item => (long)item.Quantity);
    }

    private sealed record KeptPackage(string GroupId, Guid MoveId);

    private sealed record Arrival(Guid CharacterId, KeptPackage Package, KeptPackage? Earlier);
}
