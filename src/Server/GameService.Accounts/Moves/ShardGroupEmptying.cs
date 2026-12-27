using System.Collections.Concurrent;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Moves;

// Empties a Shard Group that will be removed, as docs/GAME_SERVICE_MODULES.md describes under
// Removing A Shard Group. A retiring group is not in the Shard list and nobody begins to play there.
// Only a command of the host calls it, and it may run again and again and be stopped at any time.
internal sealed class ShardGroupEmptying(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ClosedDatabases databases,
    CharacterMoves moves,
    RetentionOptions retention)
{
    // The condition that a group is retiring, for statements of the directory.
    public const string IsRetiringSql = "exists (select 1 from retiring_shard_groups where group_id = @GroupId)";

    // The characters of the group that no account has. Only the hold knows where they live.
    private const string HeldUnknownSql = $"""
        select count(*) from character_holds
        where reason = '{CharacterHolds.Unknown}' and released_at is null and details ->> 'homeGroup' = @GroupId
        """;

    // Few enough that the players of the groups notice nothing.
    private const int MovesAtOnce = 8;

    private const int BatchSize = 200;

    // After so many moves in a row without an answer the others would wait for nothing.
    private const int MaximumUnanswered = MovesAtOnce;

    // A few characters whose move always fails keep nobody else there, but a group that fails at
    // everything would only leave open moves behind.
    private const int MaximumFailed = 100;

    // A group that spoke to a DirectoryService this recently still runs.
    private static readonly TimeSpan QuietTime = TimeSpan.FromMinutes(1);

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
            lock table retiring_shard_groups in share row exclusive mode;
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
        var unanswered = 0;
        var failed = 0;
        var problems = new List<string>();
        var last = Guid.Empty;
        IReadOnlyList<Guid> characters;
        do
        {
            if (await ReadRetiringAsync(targetIds, cancellationToken) is { Count: > 0 } retiring)
            {
                problems.Add($"{string.Join(", ", retiring)} will be removed too, so the moves stopped.");
                break;
            }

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
                    if (HasToStop())
                    {
                        return;
                    }

                    var first = Interlocked.Increment(ref turn);
                    for (var index = 0; index < targets.Length; index++)
                    {
                        var target = targets[(first + index) % targets.Length];
                        var result = await moves.BringAsync(characterId, target, playId: null, token, onlyFrom: groupId);
                        if (result.HasArrived)
                        {
                            Interlocked.Increment(ref moved);
                            Interlocked.Exchange(ref unanswered, 0);
                            Interlocked.Exchange(ref failed, 0);
                            refusals.TryRemove(characterId, out _);
                            return;
                        }

                        if (result.Outcome == MoveOutcome.Failed)
                        {
                            Interlocked.Increment(ref failed);
                            refusals[characterId] = "have a move that a Shard Group fails at, as the log of DirectoryService says";
                            return;
                        }

                        if (result.Outcome == MoveOutcome.Unanswered)
                        {
                            Interlocked.Increment(ref unanswered);
                            refusals[characterId] = "got no answer from a Shard Group about their move";
                            return;
                        }

                        if (result.Refusal is not { } refusal)
                        {
                            return;
                        }

                        refusals[characterId] = $"were refused, because {target.Id} says {refusal.Code}: {refusal.Message}";
                    }
                });
        }
        while (!HasToStop() && characters.Count == BatchSize);

        if (unanswered >= MaximumUnanswered)
        {
            problems.Add("A Shard Group did not answer, so the moves stopped.");
        }
        else if (failed >= MaximumFailed)
        {
            problems.Add($"{MaximumFailed} moves in a row failed, so the moves stopped.");
        }

        await moves.ConfirmAsync(cancellationToken);
        var left = await ReadLeftAsync(groupId, cancellationToken);
        return new EmptyingReport(moved, [.. problems, .. Describe(left, refusals)]);

        bool HasToStop() =>
            Volatile.Read(ref unanswered) >= MaximumUnanswered || Volatile.Read(ref failed) >= MaximumFailed;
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
        var state = await connection.QuerySingleOrDefaultAsync<Removal>(new CommandDefinition(
            $"""
            select retiring.retiring_since as "RetiringSince",
                   (select count(*) from closed_databases) as "Closed",
                   (select count(*) from account_characters where home_group = @GroupId) as "Homes",
                   ({HeldUnknownSql}) as "Unknown",
                   (select count(*) from account_plays where group_id = @GroupId and ended_at is null) as "Plays",
                   (select count(*) from character_moves where @GroupId in (from_group, to_group)) as "Moves",
                   (select max(ended_at) from character_moves where @GroupId in (from_group, to_group)) as "LastMoveAt",
                   (select max(heard_at) > clock_timestamp() - make_interval(secs => @QuietSeconds)
                    from (
                        select reported_at as heard_at from shard_group_reports where group_id = @GroupId
                        union all
                        select heard_at from shard_group_contacts where group_id = @GroupId) heard) as "IsHeard",
                   clock_timestamp() as "Now"
            from retiring_shard_groups retiring
            where retiring.group_id = @GroupId
            for update of retiring;
            """,
            new { GroupId = groupId, QuietSeconds = QuietTime.TotalSeconds },
            transaction,
            cancellationToken: cancellationToken));
        if (state is null)
        {
            return [$"{groupId} was not emptied. Put it back in the settings and run empty-group."];
        }

        var problems = FindReasonsToStay(groupId, state).ToArray();
        if (problems.Length > 0)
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

    private IEnumerable<string> FindReasonsToStay(string groupId, Removal state)
    {
        if (state.Closed > 0)
        {
            yield return "A database is closed. Run opening-check first.";
        }

        if (state.IsHeard == true)
        {
            yield return $"{groupId} spoke to a DirectoryService within the last minute. Stop its processes, and restart every DirectoryService without the group in its settings.";
        }

        if (state.Homes + state.Unknown + state.Plays > 0)
        {
            yield return $"{state.Homes + state.Unknown} characters live in {groupId} and {state.Plays} plays are open there. Put it back in the settings and run empty-group.";
        }

        // As long as a backup of another database may be restored. The moves say when the last
        // character left, unless the directory came back without them.
        var end = (state.LastMoveAt is { } last && last > state.RetiringSince ? last : state.RetiringSince)
            + retention.ItemHistory;
        if (state.Moves > 0 || end > state.Now)
        {
            yield return $"The packages of {groupId} are what brings a character back when another database is restored. Keep its database, and run the command again after {end:yyyy-MM-dd HH:mm} UTC.";
        }
    }

    private async Task<IReadOnlyList<string>> ReadRetiringAsync(
        IReadOnlyCollection<string> groupIds,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<string>(new CommandDefinition(
            "select group_id from retiring_shard_groups where group_id = any(@GroupIds) order by group_id;",
            new { GroupIds = groupIds.ToArray() },
            cancellationToken: cancellationToken))).AsList();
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
                   character.deleted_at is not null as "IsDeleted",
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

            {HeldUnknownSql};
            """,
            new { GroupId = groupId },
            cancellationToken: cancellationToken));
        return new Left(
            (await results.ReadAsync<LivingRow>()).AsList(),
            await results.ReadSingleAsync<long>(),
            await results.ReadSingleAsync<long>(),
            await results.ReadSingleAsync<long>(),
            await results.ReadSingleAsync<long>());
    }

    private static IEnumerable<string> Describe(Left left, IReadOnlyDictionary<Guid, string> refusals)
    {
        var reasons = left.Living.GroupBy(character =>
            character.IsDeleted ? "are deleted, and nothing moves or removes them"
            : character.IsHeld ? "wait for support, as holds lists them"
            : character.IsPlaying ? "are in play or joined within the last minute"
            : refusals.TryGetValue(character.Id, out var refusal) ? refusal
            : "did not move");
        foreach (var reason in reasons.OrderBy(reason => reason.Key, StringComparer.Ordinal))
        {
            yield return $"{reason.Count()} characters {reason.Key}: {string.Join(", ", reason.Take(Examples).Select(character => character.Id))}{(reason.Count() > Examples ? ", ..." : "")}";
        }

        if (left.Unknown > 0)
        {
            yield return $"{left.Unknown} characters live there without an account and wait for support, as holds lists them.";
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

    private sealed record LivingRow(Guid Id, bool IsDeleted, bool IsHeld, bool IsPlaying);

    private sealed record Left(IReadOnlyList<LivingRow> Living, long OtherPlays, long OpenMoves, long Unconfirmed, long Unknown);

    private sealed class Removal
    {
        public DateTime RetiringSince { get; init; }

        public long Closed { get; init; }

        public long Homes { get; init; }

        public long Unknown { get; init; }

        public long Plays { get; init; }

        public long Moves { get; init; }

        public DateTime? LastMoveAt { get; init; }

        public bool? IsHeard { get; init; }

        public DateTime Now { get; init; }
    }
}
