using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Moves;

// Where the characters live, as docs/GAME_SERVICE_MODULES.md describes under Moves. Every step is a
// transaction of one side with the move's id as its key, so whoever finds an open move can go on
// with it: the join that began it, another one, or ResumeAsync in any process.
internal sealed class CharacterMoves(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ILogger<CharacterMoves> logger)
{
    // How long a move or a character without a home is left to the request that began it.
    public static readonly TimeSpan ResumeAfter = TimeSpan.FromSeconds(10);

    // The most moves to one group that one round resumes.
    private const int BatchSize = 200;

    // How long a character that a group refused waits before a round tries it again.
    private static readonly TimeSpan RetryRefusedAfter = TimeSpan.FromMinutes(5);

    // Gives a character without a home its next number and an open move. The number is spent also
    // when the move is refused, so a late unpack of it can never pass for a newer one.
    private const string StartSql = """
        with numbered as (
            update account_characters character
            set last_move_number = greatest(character.home_number, coalesce(character.last_move_number, 0)) + 1
            where character.id = @CharacterId
              and character.home_number = 0
              and character.birth_look is not null
              and character.deleted_at is null
              and (@PlayId::uuid is null or exists (
                  select 1 from account_plays play
                  where play.id = @PlayId and play.ended_at is null))
              and not exists (
                  select 1 from character_moves move
                  where move.character_id = character.id and move.ended_at is null)
            returning character.id, character.home_group, character.home_number, character.last_move_number
        )
        insert into character_moves (id, character_id, from_group, from_number, to_group, to_number)
        select @MoveId, id, home_group, home_number, @ToGroup, last_move_number
        from numbered
        on conflict do nothing;
        """;

    private const string OpenMoveSql = """
        select move.id as "MoveId",
               move.to_group as "ToGroup",
               move.to_number as "ToNumber",
               character.id as "CharacterId",
               character.account_id as "AccountId",
               character.name as "Name",
               character.normalized_name as "NormalizedName",
               character.birth_look::text as "BirthLook"
        from character_moves move
        join account_characters character on character.id = move.character_id
        where move.ended_at is null
        """;

    // Brings a character without a home to the group, or goes on with the move that is open. A
    // character that has a home stays there. A join names its play, and starts nothing once that
    // play has ended, because then another join chose the Shard.
    public async Task<MoveResult> BringAsync(
        Guid characterId,
        ShardGroup group,
        Guid? playId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(group);
        return await StartAsync(characterId, group.Id, playId, cancellationToken) is { } move
            ? await RunAsync(move, cancellationToken)
            : MoveResult.Settled;
    }

    // Goes on with the moves that nobody finished. While there is only one group, it also gives a
    // home to every character that its creation left without one. Returns how many characters it
    // brought home.
    public async Task<int> ResumeAsync(CancellationToken cancellationToken)
    {
        var arrived = 0;
        foreach (var group in groups.All)
        {
            arrived += await ResumeEachAsync(
                await ReadUnfinishedAsync(group.Id, cancellationToken),
                move => RunAsync(move, cancellationToken),
                cancellationToken);
        }

        if (groups.All is [var only])
        {
            arrived += await ResumeEachAsync(
                await ReadWithoutHomeAsync(cancellationToken),
                characterId => BringAsync(characterId, only, playId: null, cancellationToken),
                cancellationToken);
        }

        return arrived;
    }

    // One that fails never keeps the others waiting. A group that does not answer is asked again in
    // the next round.
    private async Task<int> ResumeEachAsync<T>(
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
                if (result.IsUnanswered)
                {
                    break;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "{Move} could not be resumed.", one);
            }
        }

        return arrived;
    }

    // Starts the move unless one is open, and returns the open one. Null when the character needs
    // none.
    private async Task<OpenMove?> StartAsync(
        Guid characterId,
        string toGroup,
        Guid? playId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        batch.Execute(StartSql, new { MoveId = Guid.NewGuid(), CharacterId = characterId, ToGroup = toGroup, PlayId = playId });
        var open = batch.QuerySingleOrDefault<OpenMove>(
            OpenMoveSql + "\n  and move.character_id = @CharacterId;",
            new { CharacterId = characterId });
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return open.Value;
    }

    // Holds no connection while the group unpacks.
    private async Task<MoveResult> RunAsync(OpenMove move, CancellationToken cancellationToken)
    {
        if (groups.Find(move.ToGroup) is not { } target)
        {
            logger.LogError("Move {MoveId} goes to Shard Group {GroupId}, which does not exist.", move.MoveId, move.ToGroup);
            return MoveResult.Unanswered;
        }

        ArrivalAnswer answer;
        try
        {
            answer = await target.Moves.UnpackAsync(move.ToArrival(), cancellationToken);
        }
        catch (ShardGroupUnavailableException exception)
        {
            logger.LogWarning(exception, "Shard Group {GroupId} did not unpack move {MoveId}.", move.ToGroup, move.MoveId);
            return MoveResult.Unanswered;
        }

        await EndAsync(move, answer.Preview, cancellationToken);
        if (answer.Refusal is { } refusal)
        {
            logger.LogError(
                "Shard Group {GroupId} refused move {MoveId} of character {CharacterId}: {Code}. {Reason}",
                move.ToGroup,
                move.MoveId,
                move.CharacterId,
                refusal.Code,
                refusal.Message);
            return MoveResult.Refused(refusal);
        }

        return MoveResult.Arrived(answer.Preview!);
    }

    // Ends the move, with the character's new home when it arrived. The entry of the character is
    // locked first, as the start of a move locks it.
    private async Task EndAsync(OpenMove move, CharacterPreview? preview, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        batch.QuerySingleOrDefault<Guid?>(
            "select id from account_characters where id = @CharacterId for no key update;",
            new { move.CharacterId });
        batch.Execute(
            """
            with ended as (
                update character_moves
                set ended_at = clock_timestamp(),
                    has_arrived = @HasArrived
                where id = @MoveId and ended_at is null
                returning character_id, to_group, to_number, has_arrived
            )
            update account_characters character
            set home_group = ended.to_group,
                home_number = ended.to_number
            from ended
            where character.id = ended.character_id
              and ended.has_arrived
              and character.home_number < ended.to_number;
            """,
            new { move.MoveId, HasArrived = preview is not null });
        if (preview is not null)
        {
            CharacterPreviews.AddStore(batch, [preview]);
        }

        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<OpenMove>> ReadUnfinishedAsync(string groupId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OpenMove>(new CommandDefinition(
            OpenMoveSql + """

              and move.to_group = @GroupId
              and move.started_at < clock_timestamp() - make_interval(secs => @AgeSeconds)
            order by move.started_at, move.id
            limit @BatchSize;
            """,
            new { GroupId = groupId, AgeSeconds = ResumeAfter.TotalSeconds, BatchSize },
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

    private sealed record OpenMove(
        Guid MoveId,
        string ToGroup,
        long ToNumber,
        Guid CharacterId,
        Guid AccountId,
        string Name,
        string NormalizedName,
        string BirthLook)
    {
        public CharacterArrival ToArrival()
        {
            var look = JsonSerializer.Deserialize<CharacterLook>(BirthLook, JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException($"Character {CharacterId} has no look.");
            return new CharacterArrival(
                MoveId, CharacterId, AccountId, Name, NormalizedName, ToNumber, BirthPackage.Create(look));
        }
    }
}

// How a move went on. Arrived has the preview of the character in its new home, Settled says that
// there was nothing to move, and with neither a preview nor a refusal the group did not answer.
internal sealed record MoveResult(CharacterPreview? Preview, ErrorResponse? Refusal, bool NeedsNoMove)
{
    public static MoveResult Settled { get; } = new(null, null, NeedsNoMove: true);

    public static MoveResult Unanswered { get; } = new(null, null, NeedsNoMove: false);

    public bool HasArrived => Preview is not null;

    public bool IsUnanswered => Preview is null && Refusal is null && !NeedsNoMove;

    public static MoveResult Arrived(CharacterPreview preview) => new(preview, null, NeedsNoMove: false);

    public static MoveResult Refused(ErrorResponse refusal) => new(null, refusal, NeedsNoMove: false);
}
