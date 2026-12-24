using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// Compares every item that has moved between groups with its copies in the others. The copy with the
// highest count is the true one, and the older ones are set aside, wherever they lie.
internal sealed class ItemCheck(
    NpgsqlDataSource dataSource,
    ClosedDatabases databases,
    ShardGroups groups,
    CharacterHolds holds)
{
    public async Task RunAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var group in groups.All)
        {
            var others = groups.All.Where(other => other != group && run.Compares(group, other)).ToArray();
            if (others.Length == 0)
            {
                continue;
            }

            ItemCopy? last = null;
            IReadOnlyList<ItemCopy> page;
            do
            {
                page = await group.Items.ReadMovedAsync(last, OpeningRun.PageSize, cancellationToken);
                foreach (var other in others)
                {
                    await CompareAsync(run, page, group, other, cancellationToken);
                }

                last = page.Count == 0 ? null : page[^1];
            }
            while (page.Count == OpeningRun.PageSize);
        }

        await CompareArrivedAsync(run, cancellationToken);
        await CompareWaitingAsync(run, cancellationToken);
    }

    // A package that the check unpacked can bring an older copy to a group that never was closed.
    private async Task CompareArrivedAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var arrived in await ReadArrivedAsync(cancellationToken))
        {
            if (run.Closed.Contains(arrived.ToGroup)
                || groups.Find(arrived.ToGroup) is not { } holder
                || groups.Find(arrived.FromGroup) is not { } source)
            {
                continue;
            }

            var itemIds = (await source.Items.ReadPackagesAsync([arrived.PackageMoveId], cancellationToken))
                .SelectMany(package => package.Items)
                .Select(item => item.ItemId)
                .ToArray();
            foreach (var other in groups.All.Where(_ => itemIds.Length > 0))
            {
                await CompareAsync(
                    run, await other.Items.FindAsync(itemIds, cancellationToken), other, holder, cancellationToken);
            }
        }
    }

    // A package that no group can take now arrives after the opening, when nobody compares its items
    // any more. So no group may have an older copy of one, and a character whose package has the
    // older copy itself is held, and its package stays where it is.
    private async Task CompareWaitingAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var waiting in await ReadWaitingAsync(run.StuckMoves, cancellationToken))
        {
            if (groups.Find(waiting.FromGroup) is not { } source)
            {
                continue;
            }

            var arriving = (await source.Items.ReadPackagesAsync([waiting.PackageMoveId], cancellationToken))
                .SelectMany(package => package.Items)
                .ToDictionary(item => item.ItemId, item => new ItemCopy(item.ItemId, item.MoveCount + 1, HasEnded: false));
            List<object> newer = [];
            foreach (var other in groups.All.Where(_ => arriving.Count > 0))
            {
                var copies = await other.Items.FindAsync(arriving.Keys, cancellationToken);
                newer.AddRange(copies
                    .Where(copy => !arriving[copy.ItemId].IsNewerThan(copy))
                    .Select(copy => new { copy.ItemId, copy.MoveCount, copy.HasEnded, GroupId = other.Id }));
                var older = copies
                    .Where(copy => !copy.HasEnded && arriving[copy.ItemId].IsNewerThan(copy))
                    .Select(copy => arriving[copy.ItemId])
                    .ToArray();
                await SetAsideOlderAsync(run, other, older, $"package {waiting.PackageMoveId}", cancellationToken);
            }

            if (newer.Count > 0)
            {
                await holds.HoldAsync(
                    run,
                    [new CharacterHold(
                        waiting.CharacterId, run.ClosingId, CharacterHolds.PackageOutdated, new { waiting.PackageMoveId, newer })],
                    cancellationToken);
            }
        }
    }

    private async Task CompareAsync(
        OpeningRun run,
        IReadOnlyList<ItemCopy> copies,
        ShardGroup group,
        ShardGroup other,
        CancellationToken cancellationToken)
    {
        // Of its own copies a group compares the living ones with the ones that ended.
        var ofItem = copies
            .Where(copy => copy.HasEnded || group != other)
            .GroupBy(copy => copy.ItemId)
            .ToDictionary(
                ofOne => ofOne.Key,
                ofOne => ofOne.MaxBy(copy => (copy.MoveCount, copy.HasEnded))!);
        if (ofItem.Count == 0)
        {
            return;
        }

        var living = (await other.Items.FindAsync(ofItem.Keys, cancellationToken))
            .Where(copy => !copy.HasEnded)
            .ToArray();
        foreach (var equal in living.Where(copy => copy == ofItem[copy.ItemId]))
        {
            run.Report($"Item {equal.ItemId} is both in {group.Id} and {other.Id}, moved {equal.MoveCount} times.");
        }

        var newer = living
            .Where(copy => ofItem[copy.ItemId].IsNewerThan(copy))
            .Select(copy => ofItem[copy.ItemId])
            .ToArray();
        await SetAsideOlderAsync(run, other, newer, group.Id, cancellationToken);
    }

    // The group has an older copy of each of these.
    private async Task SetAsideOlderAsync(
        OpeningRun run,
        ShardGroup group,
        IReadOnlyCollection<ItemCopy> newer,
        string newerPlace,
        CancellationToken cancellationToken)
    {
        if (newer.Count == 0)
        {
            return;
        }

        if (run.Corrects)
        {
            await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
            await group.Items.SetAsideOlderAsync(newer, cancellationToken);
            return;
        }

        foreach (var item in newer)
        {
            run.Report($"{group.Id} has an older copy of item {item.ItemId} than {newerPlace}.");
        }
    }

    private async Task<IReadOnlyList<MovedPackage>> ReadWaitingAsync(
        IEnumerable<Guid> moveIds,
        CancellationToken cancellationToken)
    {
        var stuck = moveIds.ToArray();
        if (stuck.Length == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<MovedPackage>(new CommandDefinition(
            """
            select character_id as "CharacterId", from_group as "FromGroup", to_group as "ToGroup",
                   coalesce(package_move_id, id) as "PackageMoveId"
            from character_moves
            where id = any(@Stuck) and ended_at is null and from_group is not null
            order by id;
            """,
            new { Stuck = stuck },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<MovedPackage>> ReadArrivedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<MovedPackage>(new CommandDefinition(
            """
            select character_id as "CharacterId", from_group as "FromGroup", to_group as "ToGroup",
                   coalesce(package_move_id, id) as "PackageMoveId"
            from character_moves
            where has_arrived
              and from_group is not null
              and ended_at >= (select min(closed_at) from closed_databases)
            order by ended_at, id;
            """,
            cancellationToken: cancellationToken))).AsList();
    }

    private sealed record MovedPackage(Guid CharacterId, string FromGroup, string ToGroup, Guid PackageMoveId);
}
