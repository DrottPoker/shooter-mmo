using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Moves;

// Where the characters live, as docs/GAME_SERVICE_MODULES.md describes under Moves. Every step is a
// transaction of one side with the move's id as its key, so whoever finds an open move can go on
// with it: the join that began it, another one, or ResumeAsync in any process. No connection is
// held while a group is asked.
internal sealed class CharacterMoves(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ClosedDatabases databases,
    ILogger<CharacterMoves> logger)
{
    // The text of this code says that the character has moved too often.
    public const string LimitCode = "character_move_limit";

    // How often a character may leave a group within the window. A change of Shard inside a group is
    // no move.
    public const int MaximumMoves = 10;

    // How long a move or a character without a home is left to the request that began it.
    public static readonly TimeSpan ResumeAfter = TimeSpan.FromSeconds(10);

    public static readonly TimeSpan MovesWindow = TimeSpan.FromMinutes(10);

    // The most moves between two groups that one round resumes or confirms at once.
    private const int BatchSize = 200;

    // How often a join looks again, because the character was on its way to another group.
    private const int MaximumRounds = 4;

    // How long a character that a group refused waits before a round tries it again.
    private static readonly TimeSpan RetryRefusedAfter = TimeSpan.FromMinutes(5);

    // The next home number of a character. It is spent also when the move is refused, so a late
    // unpack of it can never pass for a newer one.
    private const string NextNumber = "greatest(character.home_number, coalesce(character.last_move_number, 0)) + 1";

    private const string MayStart = """
        character.id = @CharacterId
          and character.deleted_at is null
          and (@PlayId::uuid is null or exists (
              select 1 from account_plays play
              where play.id = @PlayId and play.ended_at is null))
          and not exists (
              select 1 from character_moves move
              where move.character_id = character.id and move.ended_at is null)
        """;

    // How often the character left a group lately.
    private const string RecentMoves = """
        (select count(*)
         from character_moves recent
         where recent.character_id = @CharacterId
           and recent.from_group is not null
           and recent.package_move_id is null
           and recent.started_at > clock_timestamp() - make_interval(secs => @WindowSeconds))
        """;

    // Gives a character without a home an open move. It comes from the directory alone, so only that
    // and its new home have to be open.
    private const string StartFirstSql = $"""
        with numbered as (
            update account_characters character
            set last_move_number = {NextNumber}
            where {MayStart}
              and character.home_number = 0
              and character.birth_look is not null
              and not exists (
                  select 1 from closed_databases where name in ('{ClosedDatabases.Directory}', @ToGroup))
            returning character.id, character.home_group, character.home_number, character.last_move_number
        )
        insert into character_moves (id, character_id, from_group, from_number, to_group, to_number)
        select @MoveId, id, home_group, home_number, @ToGroup, last_move_number
        from numbered
        on conflict do nothing;
        """;

    // Starts a move from the home that the character was asked about, unless a database is closed.
    private const string StartSql = $"""
        with numbered as (
            update account_characters character
            set last_move_number = {NextNumber}
            where {MayStart}
              and character.home_group = @FromGroup
              and character.home_number = @FromNumber
              and {RecentMoves} < @MaximumMoves
              and not {ClosedDatabases.IsAnyClosedSql}
            returning character.id, character.home_group, character.home_number, character.last_move_number
        )
        insert into character_moves (id, character_id, from_group, from_number, to_group, to_number)
        select @MoveId, id, home_group, home_number, @ToGroup, last_move_number
        from numbered
        on conflict do nothing;
        """;

    private readonly GroupRounds resumes = new();
    private readonly GroupRounds confirmations = new();

    // Brings a character to the group: its first move, a move from another group, or going on with
    // the move that is open. A character that lives there stays. A join names its play, and starts
    // nothing once that play has ended, because then another join chose the Shard. With onlyFrom a
    // character that lives in another group than that one stays too.
    public async Task<MoveResult> BringAsync(
        Guid characterId,
        ShardGroup group,
        Guid? playId,
        CancellationToken cancellationToken,
        string? onlyFrom = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        for (var round = 0; round < MaximumRounds; round++)
        {
            var (home, open) = await FindAsync(characterId, group.Id, playId, cancellationToken);
            if (open is null)
            {
                // Its first move did not start, because a database was closed in this moment, or
                // it ended right now.
                if (home is { IsWanted: true, Number: 0 })
                {
                    continue;
                }

                if (home is not { IsWanted: true }
                    || string.Equals(home.GroupId, group.Id, StringComparison.Ordinal)
                    || (onlyFrom is not null && !string.Equals(home.GroupId, onlyFrom, StringComparison.Ordinal)))
                {
                    return MoveResult.Settled;
                }

                var start = await StartAsync(characterId, home, group, playId, cancellationToken);
                if (start.Result is { } result)
                {
                    return result;
                }

                open = start.Move;
            }

            if (open is null)
            {
                continue;
            }

            // Another group is where the character goes first, if it has left already.
            var isWanted = string.Equals(open.ToGroup, group.Id, StringComparison.Ordinal);
            var ended = isWanted
                ? await FinishAsync(open, package: null, cancellationToken)
                : await SettleAsync(open, cancellationToken);
            if (ended.IsOpen || (isWanted && ended.Outcome != MoveOutcome.Cancelled))
            {
                return ended;
            }
        }

        return MoveResult.Unanswered;
    }

    // Goes on with the moves that nobody finished: a character that left goes where it was going,
    // and one that did not stays. The package of a character that is held waits for support.
    // While there is only one group, this also gives a home to every character that its creation left
    // without one. While a database is closed, the opening check
    // does this. Returns how many characters it brought home.
    public async Task<int> ResumeAsync(CancellationToken cancellationToken)
    {
        if (await databases.IsAnyClosedAsync(cancellationToken))
        {
            return 0;
        }

        // All ways at once, so a group that hangs holds up only its own characters.
        var ways = await ReadUnfinishedWaysAsync(cancellationToken);
        var arrived = (await Task.WhenAll(ways.Select(way =>
            resumes.RunPartAsync(way, () => ResumeWayAsync(way, cancellationToken))))).Sum();
        if (groups.All is [var only])
        {
            arrived += await resumes.RunPartAsync(only.Id, () => GiveHomesAsync(only, cancellationToken));
        }

        return arrived;
    }

    private async Task<int> GiveHomesAsync(ShardGroup only, CancellationToken cancellationToken)
    {
        var (arrived, _) = await ResumeEachAsync(
            await ReadWithoutHomeAsync(cancellationToken),
            characterId => BringAsync(characterId, only, playId: null, cancellationToken),
            cancellationToken);
        return arrived;
    }

    private async Task<int> ResumeWayAsync(Way way, CancellationToken cancellationToken)
    {
        var arrived = 0;
        var isAnswered = true;
        var last = Guid.Empty;
        IReadOnlyList<OpenMove> moves;
        do
        {
            // Each move once, so those that stay open never keep the others waiting.
            moves = await ReadUnfinishedAsync(way, last, cancellationToken);
            if (moves.Count == 0)
            {
                break;
            }

            last = moves[^1].MoveId;
            (var brought, isAnswered) = await ResumeEachAsync(
                moves, move => SettleAsync(move, cancellationToken), cancellationToken);
            arrived += brought;
        }
        while (isAnswered && moves.Count == BatchSize);

        return arrived;
    }

    // Tells every group which of the packages that it sealed have arrived, so it can delete them in
    // time, unless a database is closed. Returns how many it confirmed.
    public async Task<int> ConfirmAsync(CancellationToken cancellationToken)
    {
        if (await databases.IsAnyClosedAsync(cancellationToken))
        {
            return 0;
        }

        return (await Task.WhenAll(groups.All.Select(group =>
            confirmations.RunPartAsync(group.Id, () => ConfirmAsync(group, cancellationToken))))).Sum();
    }

    private async Task<int> ConfirmAsync(ShardGroup group, CancellationToken cancellationToken)
    {
        var confirmed = 0;
        IReadOnlyList<ArrivedMove> arrived;
        do
        {
            arrived = await ReadUnconfirmedAsync(group.Id, cancellationToken);
            if (arrived.Count == 0)
            {
                break;
            }

            try
            {
                await group.Moves.ConfirmAsync(
                    arrived.Select(move => move.PackageMoveId).ToArray(), cancellationToken);
            }
            catch (ShardGroupUnavailableException exception)
            {
                logger.LogWarning(exception, "Shard Group {GroupId} did not confirm its packages.", group.Id);
                break;
            }

            await StoreConfirmedAsync(arrived.Select(move => move.MoveId).ToArray(), cancellationToken);
            confirmed += arrived.Count;
        }
        while (arrived.Count == BatchSize);

        return confirmed;
    }

    // One that fails never keeps the others waiting. A group that does not answer is asked again in
    // the next round.
    private async Task<(int Arrived, bool IsAnswered)> ResumeEachAsync<T>(
        IReadOnlyList<T> waiting,
        Func<T, Task<MoveResult>> resumeAsync,
        CancellationToken cancellationToken)
    {
        var arrived = 0;
        foreach (var one in waiting)
        {
            try
            {
                var result = await resumeAsync(one);
                arrived += result.HasArrived ? 1 : 0;
                if (result.Outcome == MoveOutcome.Unanswered)
                {
                    return (arrived, false);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "{Move} could not be resumed.", one);
            }
        }

        return (arrived, true);
    }

    // Where the character lives and the move that is open. A character without a home gets its
    // first move here, in the same round trip.
    private async Task<(Home? Home, OpenMove? Open)> FindAsync(
        Guid characterId,
        string toGroup,
        Guid? playId,
        CancellationToken cancellationToken)
    {
        var parameters = new { MoveId = Guid.NewGuid(), CharacterId = characterId, ToGroup = toGroup, PlayId = playId };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));

        // Only a character without a home, so a join of any other takes no lock here. The lock comes
        // before the statement that starts the move, as in StartAsync.
        batch.QuerySingleOrDefault<Guid?>(
            "select id from account_characters where id = @CharacterId and home_number = 0 for no key update;", parameters);
        batch.Execute(StartFirstSql, parameters);
        var home = batch.QuerySingleOrDefault<Home>(
            """
            select home_group as "GroupId",
                   home_number as "Number",
                   @PlayId::uuid is null or exists (
                       select 1 from account_plays play
                       where play.id = @PlayId and play.ended_at is null) as "IsWanted"
            from account_characters
            where id = @CharacterId and deleted_at is null;
            """,
            parameters);
        var open = AddReadOpen(batch, characterId);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (home.Value, open.Value);
    }

    // Asks both groups first, so a character that the target cannot take stays where it is. Neither
    // a result nor a move says that somebody else moved it meanwhile.
    private async Task<(MoveResult? Result, OpenMove? Move)> StartAsync(
        Guid characterId,
        Home home,
        ShardGroup target,
        Guid? playId,
        CancellationToken cancellationToken)
    {
        if (groups.Find(home.GroupId!) is not { } source)
        {
            logger.LogError(
                "Character {CharacterId} lives in Shard Group {GroupId}, which does not exist.", characterId, home.GroupId);
            return (MoveResult.Stuck, null);
        }

        var (silence, needs) = await AskAsync(
            source, group => group.Moves.DescribeAsync(characterId, home.Number, cancellationToken));
        if (silence is not null)
        {
            return (silence, null);
        }

        if (needs is null)
        {
            return (null, null);
        }

        (silence, var refusal) = await AskAsync(target, group => group.Moves.CheckAsync(needs, cancellationToken));
        if (silence is not null || refusal is not null)
        {
            return (silence ?? MoveResult.Refused(refusal!), null);
        }

        var parameters = new
        {
            MoveId = Guid.NewGuid(),
            CharacterId = characterId,
            FromGroup = home.GroupId,
            FromNumber = home.Number,
            ToGroup = target.Id,
            PlayId = playId,
            WindowSeconds = MovesWindow.TotalSeconds,
            MaximumMoves
        };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));

        // The end of a play before an arrival locks the character too. A statement that waited for
        // that lock would still see the play as open, so the lock is a statement of its own.
        AddLockEntry(batch, characterId);
        batch.Execute(StartSql, parameters);
        var isLimited = batch.QuerySingleOrDefault<bool>($"select {RecentMoves} >= @MaximumMoves;", parameters);
        var open = AddReadOpen(batch, characterId);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return open.Value is null && isLimited.Value
            ? (MoveResult.Refused(new ErrorResponse(
                LimitCode, "The character has moved between Shard Groups too often. Wait a few minutes.")), null)
            : (null, open.Value);
    }

    // Ends a move whose target nobody wants any more, or that nobody goes on with. A character that
    // left has no home until it arrives, so it goes on. One that did not leave stays where it is.
    public async Task<MoveResult> SettleAsync(OpenMove move, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(move);
        if (move.IsFirst || move.HasPackage)
        {
            return await FinishAsync(move, package: null, cancellationToken);
        }

        var (silence, answer) = await AskAsync(
            groups.Find(move.FromGroup!), group => group.Moves.CancelAsync(move.ToSealOrder(), cancellationToken));
        if (silence is not null)
        {
            return silence;
        }

        if (answer!.Package is { } package)
        {
            return await FinishAsync(move, package, cancellationToken);
        }

        await EndRefusedAsync(move, answer.Refusal!, isSealed: false, cancellationToken);
        return MoveResult.Cancelled;
    }

    // Seals the character unless that is done, unpacks it, and writes down where it lives.
    private async Task<MoveResult> FinishAsync(
        OpenMove move,
        CharacterPackage? package,
        CancellationToken cancellationToken)
    {
        if (move.IsFirst)
        {
            package = move.BirthPackage();
        }

        if (package is null)
        {
            var (noSeal, answer) = await AskAsync(
                groups.Find(move.FromGroup!), group => group.Moves.SealAsync(move.ToSealOrder(), cancellationToken));
            if (noSeal is not null)
            {
                return noSeal;
            }

            if (answer!.Refusal is { } notSealed)
            {
                return await EndUnsealedAsync(move, notSealed, cancellationToken);
            }

            package = answer.Package!;
        }

        var (silence, arrival) = await AskAsync(
            groups.Find(move.ToGroup), group => group.Moves.UnpackAsync(move.ToArrival(package), cancellationToken));
        if (silence is not null)
        {
            return silence;
        }

        if (arrival!.Preview is { } preview)
        {
            await EndArrivedAsync(move, preview, cancellationToken);
            return MoveResult.Arrived(preview);
        }

        // The character arrived long ago and has left again, so this is a late call of a move that is
        // over.
        var refusal = arrival.Refusal!;
        if (refusal.Code == GroupMoveCodes.Moved)
        {
            return MoveResult.Settled;
        }

        logger.LogError(
            "Shard Group {GroupId} refused move {MoveId} of character {CharacterId}: {Code}. {Reason}",
            move.ToGroup,
            move.MoveId,
            move.CharacterId,
            refusal.Code,
            refusal.Message);
        if (move.ComesBack)
        {
            // It has nowhere else to go, so it waits until its group can take it.
            return MoveResult.Stuck;
        }

        // A character that left goes home again, with a move that is open from this moment on. When
        // another process brought it home already, it can be on another way with a newer package.
        var way = await EndRefusedAsync(move, refusal, isSealed: !move.IsFirst, cancellationToken);
        if (way is not null && way.PackageMoveId == move.SealingMoveId)
        {
            var back = await FinishAsync(way, package, cancellationToken);
            if (back.IsOpen)
            {
                return back;
            }
        }

        return MoveResult.Refused(refusal);
    }

    // The source did not seal the character, so it still lives where it did.
    private async Task<MoveResult> EndUnsealedAsync(
        OpenMove move,
        ErrorResponse refusal,
        CancellationToken cancellationToken)
    {
        if (move.HasPackage)
        {
            logger.LogError(
                "Shard Group {GroupId} has no package of move {MoveId} of character {CharacterId}: {Code}. {Reason}",
                move.FromGroup,
                move.PackageMoveId,
                move.CharacterId,
                refusal.Code,
                refusal.Message);
            return MoveResult.Stuck;
        }

        await EndRefusedAsync(move, refusal, isSealed: false, cancellationToken);
        return refusal.Code == GroupMoveCodes.Cancelled ? MoveResult.Cancelled : MoveResult.Refused(refusal);
    }

    // The entry of the character is locked first, as the start of a move locks it.
    private async Task EndArrivedAsync(OpenMove move, CharacterPreview preview, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        AddLockEntry(batch, move.CharacterId);
        batch.Execute(
            """
            with ended as (
                update character_moves
                set ended_at = clock_timestamp(),
                    has_arrived = true
                where id = @MoveId and ended_at is null
                returning character_id, to_group, to_number
            )
            update account_characters character
            set home_group = ended.to_group,
                home_number = ended.to_number
            from ended
            where character.id = ended.character_id
              and character.home_number < ended.to_number;
            """,
            move);
        CharacterPreviews.AddStore(batch, [preview]);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // Ends a move without a new home. The package of a sealed character goes back to where it came
    // from, with a move that starts in the same transaction. Returns the move that is open now.
    private async Task<OpenMove?> EndRefusedAsync(
        OpenMove move,
        ErrorResponse refusal,
        bool isSealed,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        AddLockEntry(batch, move.CharacterId);
        batch.Execute(
            """
            update character_moves
            set ended_at = clock_timestamp(),
                has_arrived = false,
                refusal_code = @RefusalCode
            where id = @MoveId and ended_at is null;
            """,
            new { move.MoveId, RefusalCode = refusal.Code });
        if (isSealed)
        {
            batch.Execute(
                $"""
                with refused as (
                    select move.character_id, move.from_group, move.from_number,
                           coalesce(move.package_move_id, move.id) as package_move_id
                    from character_moves move
                    where move.id = @MoveId
                      and not move.has_arrived
                      and not exists (
                          select 1 from character_moves later
                          where later.character_id = move.character_id and later.to_number > move.to_number)
                ),
                numbered as (
                    update account_characters character
                    set last_move_number = {NextNumber}
                    from refused
                    where character.id = refused.character_id
                    returning character.id, character.last_move_number
                )
                insert into character_moves (
                    id, character_id, from_group, from_number, to_group, to_number, package_move_id)
                select @BackMoveId, numbered.id, refused.from_group, refused.from_number,
                       refused.from_group, numbered.last_move_number, refused.package_move_id
                from refused
                join numbered on numbered.id = refused.character_id;
                """,
                new { move.MoveId, BackMoveId = Guid.NewGuid() });
        }

        var open = AddReadOpen(batch, move.CharacterId);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return open.Value;
    }

    private static void AddLockEntry(PostgresBatch batch, Guid characterId)
    {
        batch.QuerySingleOrDefault<Guid?>(
            "select id from account_characters where id = @CharacterId for no key update;",
            new { CharacterId = characterId });
    }

    private static PostgresBatchResult<OpenMove?> AddReadOpen(PostgresBatch batch, Guid characterId)
    {
        return batch.QuerySingleOrDefault<OpenMove>(
            OpenMove.Sql + "\n  and move.character_id = @CharacterId;",
            new { CharacterId = characterId });
    }

    // Silence is the result of the move when there is no answer, also when the group does not exist,
    // which an operator must put right.
    private async Task<(MoveResult? Silence, T? Answer)> AskAsync<T>(ShardGroup? group, Func<ShardGroup, Task<T>> askAsync)
    {
        if (group is null)
        {
            logger.LogError("A character moves from or to a Shard Group that does not exist.");
            return (MoveResult.Unanswered, default);
        }

        try
        {
            return (null, await askAsync(group));
        }
        catch (ShardGroupUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "Shard Group {GroupId} {Failure} a move.",
                group.Id,
                exception.HasFailed ? "failed at" : "did not answer about");
            return (exception.HasFailed ? MoveResult.Failed : MoveResult.Unanswered, default);
        }
    }

    // Each pair of groups by itself, so a group that is down holds up only its own characters.
    private async Task<IReadOnlyList<Way>> ReadUnfinishedWaysAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Way>(new CommandDefinition(
            $"""
            select distinct move.from_group as "FromGroup", move.to_group as "ToGroup"
            from character_moves move
            where move.ended_at is null
              and move.started_at < clock_timestamp() - make_interval(secs => @AgeSeconds)
              and not {CharacterHolds.IsHeldSql("move.character_id")}
            order by 1, 2;
            """,
            new { AgeSeconds = ResumeAfter.TotalSeconds },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<OpenMove>> ReadUnfinishedAsync(
        Way way,
        Guid after,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OpenMove>(new CommandDefinition(
            OpenMove.Sql + $"""

              and move.from_group is not distinct from @FromGroup
              and move.to_group = @ToGroup
              and move.started_at < clock_timestamp() - make_interval(secs => @AgeSeconds)
              and not {CharacterHolds.IsHeldSql("move.character_id")}
              and move.id > @After
            order by move.id
            limit @BatchSize;
            """,
            new { way.FromGroup, way.ToGroup, After = after, AgeSeconds = ResumeAfter.TotalSeconds, BatchSize },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<Guid>> ReadWithoutHomeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            select character.id
            from account_characters character
            where character.home_number = 0
              and character.birth_look is not null
              and character.deleted_at is null
              and character.created_at < clock_timestamp() - make_interval(secs => @AgeSeconds)
              and not exists (
                  select 1 from character_moves move
                  where move.character_id = character.id
                    and move.started_at > clock_timestamp() - make_interval(secs => @RetrySeconds))
            order by character.created_at
            limit @BatchSize;
            """,
            new { AgeSeconds = ResumeAfter.TotalSeconds, RetrySeconds = RetryRefusedAfter.TotalSeconds, BatchSize },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<ArrivedMove>> ReadUnconfirmedAsync(
        string groupId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<ArrivedMove>(new CommandDefinition(
            """
            select id as "MoveId", coalesce(package_move_id, id) as "PackageMoveId"
            from character_moves
            where from_group = @GroupId and has_arrived and confirmed_at is null
            order by ended_at, id
            limit @BatchSize;
            """,
            new { GroupId = groupId, BatchSize },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task StoreConfirmedAsync(Guid[] moveIds, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "update character_moves set confirmed_at = clock_timestamp() where id = any(@MoveIds);",
            new { MoveIds = moveIds },
            cancellationToken: cancellationToken));
    }

    // IsWanted is false once the play that asked for the move has ended.
    private sealed record Home(string? GroupId, long Number, bool IsWanted);

    private sealed record Way(string? FromGroup, string ToGroup);

    private sealed record ArrivedMove(Guid MoveId, Guid PackageMoveId);
}
