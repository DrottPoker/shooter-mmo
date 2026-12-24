using System.Threading.Channels;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Says that a committed transaction began or ended plays, so the directory hears of them at once
// and not only at the reporter's next round. A signal that is lost with its process costs nothing
// else, because the plays themselves say what is not reported.
internal sealed class SimulationPlaySignal
{
    private readonly Channel<bool> changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Raise()
    {
        changes.Writer.TryWrite(true);
    }

    // Returns at a signal, or when the time is up.
    public async Task WaitAsync(TimeSpan time, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(time);
        try
        {
            await changes.Reader.ReadAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }
}

// Tells the directory how the group's plays stand, until it took each change. Every process of the
// group may report the same play.
internal sealed class SimulationPlayReporter(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options,
    ICharacterPreviews characterPreviews,
    IAccountDirectory accountDirectory,
    IDirectoryPlays directoryPlays)
{
    public const int BatchSize = 500;

    // The columns of a play that PlayRow reads, over simulation_plays with the alias play.
    private const string SelectSql = """
        select play.id as "PlayId",
               play.account_id as "AccountId",
               play.character_id as "CharacterId",
               play.shard_id as "ShardId",
               play.attempt as "Attempt",
               play.revision as "Revision",
               play.started_at is not null as "Started",
               play.ended_at is not null as "Ended",
               simulation_session.account_session_id as "AccountSessionId",
               shard.display_name as "ShardName",
               exists (
                   select 1 from simulation_ended_logins ended
                   where ended.account_session_id = simulation_session.account_session_id) as "LoginHasEnded"
        from simulation_plays play
        left join shards shard on shard.id = play.shard_id
        left join character_simulation_sessions simulation_session
          on simulation_session.account_id = play.account_id
         and simulation_session.released_at is null
         and simulation_session.play_id = play.id
        """;

    // Reports every play whose change the directory has not taken, in the order of the changes, and
    // returns how many it took. What it did not take waits for the next round. The characters whose
    // plays ended are reported first with what character select shows of them, so a report that is
    // lost brings them again. No connection is held while the directory is asked.
    public async Task<int> ReportAsync(CancellationToken cancellationToken)
    {
        var reported = 0;
        var after = 0L;
        while (true)
        {
            var plays = await ReadUnreportedAsync(after, cancellationToken);
            if (plays.Count == 0)
            {
                return reported;
            }

            var previews = await characterPreviews.ReadAsync(
                plays.Where(play => play.Ended).Select(play => play.CharacterId).Distinct().ToArray(),
                cancellationToken);
            if (previews.Count > 0)
            {
                await accountDirectory.ReportPreviewsAsync(options.ShardGroupId, previews, cancellationToken);
            }

            var taken = (await directoryPlays.ReportAsync(
                options.ShardGroupId,
                plays.Select(play => play.ToReport()).ToArray(),
                cancellationToken)).ToHashSet();
            await ConfirmAsync(plays.Where(play => taken.Contains(play.PlayId)).ToArray(), cancellationToken);
            reported += taken.Count;
            if (plays.Count < BatchSize)
            {
                return reported;
            }

            after = plays[^1].Revision;
        }
    }

    // How one play stands, in the caller's transaction.
    public static async Task<PlayReport> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid playId,
        CancellationToken cancellationToken)
    {
        var play = await connection.QuerySingleAsync<PlayRow>(new CommandDefinition(
            SelectSql + "\nwhere play.id = @PlayId;",
            new { PlayId = playId },
            transaction,
            cancellationToken: cancellationToken));
        return play.ToReport();
    }

    // Every play that has not ended, by id.
    public static async Task<IReadOnlyList<PlayReport>> ReadOpenAsync(
        NpgsqlConnection connection,
        Guid after,
        int maximum,
        CancellationToken cancellationToken)
    {
        var plays = await connection.QueryAsync<PlayRow>(new CommandDefinition(
            SelectSql + """

            where play.ended_at is null and play.id > @After
            order by play.id
            limit @Maximum;
            """,
            new { After = after, Maximum = maximum },
            cancellationToken: cancellationToken));
        return plays.Select(play => play.ToReport()).ToArray();
    }

    private async Task<IReadOnlyList<PlayRow>> ReadUnreportedAsync(long after, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<PlayRow>(new CommandDefinition(
            SelectSql + """

            where play.unreported and play.revision > @After
            order by play.revision
            limit @BatchSize;
            """,
            new { After = after, BatchSize },
            cancellationToken: cancellationToken))).AsList();
    }

    // A play that changed again since it was read keeps its mark. One that something holds is about
    // to change, or comes again.
    private async Task ConfirmAsync(IReadOnlyCollection<PlayRow> plays, CancellationToken cancellationToken)
    {
        if (plays.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            with taken as materialized (
                select play.id
                from simulation_plays play
                join unnest(@PlayIds::uuid[], @Revisions::bigint[]) as reported(id, revision)
                  on reported.id = play.id and reported.revision = play.revision
                where play.unreported
                for no key update of play skip locked
            )
            update simulation_plays play
            set unreported = false
            from taken
            where play.id = taken.id;
            """,
            new
            {
                PlayIds = plays.Select(play => play.PlayId).ToArray(),
                Revisions = plays.Select(play => play.Revision).ToArray()
            },
            cancellationToken: cancellationToken));
    }

    private sealed record PlayRow(
        Guid PlayId,
        Guid AccountId,
        Guid CharacterId,
        string ShardId,
        int Attempt,
        long Revision,
        bool Started,
        bool Ended,
        Guid? AccountSessionId,
        string? ShardName,
        bool LoginHasEnded)
    {
        public PlayReport ToReport()
        {
            return new PlayReport(
                new PlayKey(PlayId, AccountId, CharacterId, ShardId),
                Ended ? PlayState.Ended : Started ? PlayState.InWorld : PlayState.OnItsWay,
                Attempt,
                AccountSessionId,
                ShardName,
                LoginHasEnded);
        }
    }
}
