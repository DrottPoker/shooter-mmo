using System.Collections.Concurrent;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Moves;

// Empties a Shard Group that will be removed, as docs/GAME_SERVICE_MODULES.md describes under
// Removing A Shard Group. A retiring group is not in the Shard list and nobody begins to play there.
// Only a command of the host calls it, and it may run again and again and be stopped at any time.
internal sealed class ShardGroupEmptying(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ClosedDatabases databases,
    CharacterMoves moves)
{
    // The condition that a group is retiring, for statements of the directory.
    public const string IsRetiringSql = "exists (select 1 from retiring_shard_groups where group_id = @GroupId)";

    // Few enough that the players of the groups notice nothing.
    private const int MovesAtOnce = 8;

    private const int BatchSize = 200;

    // How many characters a line about them names.
    private const int Examples = 5;

    // Why the group cannot be emptied into the targets, or null.
    public async Task<string?> RetireAsync(
        string groupId,
        IReadOnlyCollection<string> targetIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetIds);
        if (targetIds.Contains(groupId, StringComparer.Ordinal))
        {
            return $"{groupId} cannot take its own characters.";
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var retiring = (await connection.QueryAsync<string>(new CommandDefinition(
            """
            insert into retiring_shard_groups (group_id) values (@GroupId) on conflict do nothing;
            select group_id from retiring_shard_groups where group_id = any(@TargetIds) order by group_id;
            """,
            new { GroupId = groupId, TargetIds = targetIds.ToArray() },
            transaction,
            cancellationToken: cancellationToken))).AsList();
        if (retiring.Count > 0)
        {
            return $"{string.Join(", ", retiring)} will be removed too, so no character moves there.";
        }

        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    // Takes the group back into the Shard list. False when it was not retiring.
    public async Task<bool> KeepAsync(string groupId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(
            "delete from retiring_shard_groups where group_id = @GroupId;",
            new { GroupId = groupId },
            cancellationToken: cancellationToken)) == 1;
    }

    // Moves every character that is out of play, each to the next of the targets, and says what is
    // left. The group is empty when nothing is.
    public async Task<EmptyingReport> MoveAsync(
        string groupId,
        IReadOnlyList<string> targetIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetIds);
        if ((await databases.ReadAsync(cancellationToken)).Count > 0)
        {
            return new EmptyingReport(0, ["A database is closed, so no character moves. Run opening-check first."]);
        }

        var targets = targetIds.Select(id => groups.Find(id)!).ToArray();
        var refusals = new ConcurrentDictionary<Guid, string>();
        var moved = 0;
        var turn = 0;
        var isAnswered = true;
        var last = Guid.Empty;
        IReadOnlyList<Guid> characters;
        do
        {
            characters = await ReadMovableAsync(groupId, last, cancellationToken);
            if (characters.Count == 0)
            {
                break;
            }

            last = characters[^1];
            await Parallel.ForEachAsync(
                characters,
                new ParallelOptions { MaxDegreeOfParallelism = MovesAtOnce, CancellationToken = cancellationToken },
                async (characterId, token) =>
                {
                    // One that does not answer would keep every character waiting for as long as a
                    // call may take.
                    if (!Volatile.Read(ref isAnswered))
                    {
                        return;
                    }

                    var first = Interlocked.Increment(ref turn);
                    for (var index = 0; index < targets.Length; index++)
                    {
                        var target = targets[(first + index) % targets.Length];
                        var result = await moves.BringAsync(characterId, target, playId: null, token);
                        if (result.HasArrived)
                        {
                            Interlocked.Increment(ref moved);
                            refusals.TryRemove(characterId, out _);
                            return;
                        }

                        if (result.Outcome == MoveOutcome.Unanswered)
                        {
                            Volatile.Write(ref isAnswered, false);
                            return;
                        }

                        if (result.Refusal is not { } refusal)
                        {
                            return;
                        }

                        refusals[characterId] = $"{target.Id} says {refusal.Code}: {refusal.Message}";
                    }
                });
        }
        while (isAnswered && characters.Count == BatchSize);

        await moves.ConfirmAsync(cancellationToken);
        var left = await ReadLeftAsync(groupId, cancellationToken);
        return new EmptyingReport(moved, [
            .. isAnswered ? Array.Empty<string>() : ["A Shard Group did not answer, so the moves stopped."],
            .. Describe(left, refusals)]);
    }

    // Forgets a group that is empty, stopped and no longer in the settings. Returns what still needs
    // it, and changes nothing then.
    public async Task<IReadOnlyList<string>> RemoveAsync(string groupId, CancellationToken cancellationToken)
    {
        if (groups.Find(groupId) is not null)
        {
            return [$"The settings still name {groupId}. Stop its processes, take it out of the settings of every DirectoryService, and restart them."];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var parameters = new { GroupId = groupId };
        var isRetiring = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select true from retiring_shard_groups where group_id = @GroupId for update;",
            parameters,
            transaction,
            cancellationToken: cancellationToken));
        if (!isRetiring)
        {
            return [$"{groupId} was not emptied. Put it back in the settings and run empty-group."];
        }

        var uses = await connection.QuerySingleAsync<Uses>(new CommandDefinition(
            """
            select (select count(*) from closed_databases) as "Closed",
                   (select count(*) from account_characters where home_group = @GroupId) as "Homes",
                   (select count(*) from account_plays where group_id = @GroupId and ended_at is null) as "Plays",
                   (select count(*) from character_moves where @GroupId in (from_group, to_group)) as "Moves";
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken));
        var problems = new List<string>();
        if (uses.Closed > 0)
        {
            problems.Add("A database is closed. Run opening-check first.");
        }

        if (uses.Homes > 0 || uses.Plays > 0)
        {
            problems.Add($"{uses.Homes} characters live in {groupId} and {uses.Plays} plays are open there. Put it back in the settings and run empty-group.");
        }

        if (uses.Moves > 0)
        {
            problems.Add($"{uses.Moves} moves from or to {groupId} are still remembered. Until Retention:ItemHistory has passed they and the packages of the group are what brings a character back when another database is restored. Put the group back in the settings and wait.");
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            delete from account_notes where group_id = @GroupId;
            delete from shard_group_reports where group_id = @GroupId;
            delete from shard_group_contacts where group_id = @GroupId;
            delete from retiring_shard_groups where group_id = @GroupId;
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return [];
    }

    private async Task<IReadOnlyList<Guid>> ReadMovableAsync(
        string groupId,
        Guid after,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            $"""
            select character.id
            from account_characters character
            where character.home_group = @GroupId
              and character.deleted_at is null
              and character.id > @After
              and not {CharacterHolds.IsHeldSql("character.id")}
              and not exists (
                  select 1 from account_plays play
                  where play.character_id = character.id and play.ended_at is null)
            order by character.id
            limit @BatchSize;
            """,
            new { GroupId = groupId, After = after, BatchSize },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<Left> ReadLeftAsync(string groupId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var results = await connection.QueryMultipleAsync(new CommandDefinition(
            $"""
            select character.id as "Id",
                   {CharacterHolds.IsHeldSql("character.id")} as "IsHeld",
                   exists (
                       select 1 from account_plays play
                       where play.character_id = character.id and play.ended_at is null) as "IsPlaying"
            from account_characters character
            where character.home_group = @GroupId
            order by character.id;

            select count(*)
            from account_plays play
            join account_characters character on character.id = play.character_id
            where play.group_id = @GroupId
              and play.ended_at is null
              and character.home_group is distinct from @GroupId;

            select count(*) from character_moves where ended_at is null and @GroupId in (from_group, to_group);

            select count(*) from character_moves
            where from_group = @GroupId and has_arrived and confirmed_at is null;
            """,
            new { GroupId = groupId },
            cancellationToken: cancellationToken));
        return new Left(
            (await results.ReadAsync<LivingRow>()).AsList(),
            await results.ReadSingleAsync<long>(),
            await results.ReadSingleAsync<long>(),
            await results.ReadSingleAsync<long>());
    }

    private static IEnumerable<string> Describe(Left left, IReadOnlyDictionary<Guid, string> refusals)
    {
        var reasons = left.Living.GroupBy(character =>
            character.IsHeld ? "wait for support, as holds lists them"
            : character.IsPlaying ? "are in play or joined within the last minute"
            : refusals.TryGetValue(character.Id, out var refusal) ? $"were refused, because {refusal}"
            : "did not move");
        foreach (var reason in reasons.OrderBy(reason => reason.Key, StringComparer.Ordinal))
        {
            yield return $"{reason.Count()} characters {reason.Key}: {string.Join(", ", reason.Take(Examples).Select(character => character.Id))}{(reason.Count() > Examples ? ", ..." : "")}";
        }

        if (left.OtherPlays > 0)
        {
            yield return $"{left.OtherPlays} plays there belong to characters that live elsewhere.";
        }

        if (left.OpenMoves > 0)
        {
            yield return $"{left.OpenMoves} moves are under way.";
        }

        if (left.Unconfirmed > 0)
        {
            yield return $"{left.Unconfirmed} packages arrived, and the group has not confirmed that it knows.";
        }
    }

    private sealed record LivingRow(Guid Id, bool IsHeld, bool IsPlaying);

    private sealed record Left(IReadOnlyList<LivingRow> Living, long OtherPlays, long OpenMoves, long Unconfirmed);

    private sealed record Uses(long Closed, long Homes, long Plays, long Moves);
}
