using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Plays;

// How the plays of the accounts stand, as docs/GAME_SERVICE_MODULES.md describes under Plays. The
// directory opens a play and the play's group ends it. What a group says about a play counts, in
// whatever order it comes: an ended play stays ended, and until then the group repeats every
// report that the directory did not take.
internal sealed class AccountPlays(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ILogger<AccountPlays> logger)
{
    // The most plays that one request to a group settles.
    public const int BatchSize = 500;

    // How much longer than its lease a group must be silent before the account goes on without it:
    // it asks for its notes every 10 seconds, and one of its requests may be lost.
    private static readonly TimeSpan SilenceMargin = TimeSpan.FromSeconds(20);

    // How long the reports of a group wait for what other groups say, in all and for one answer. A
    // group that hangs must not keep the answer about the others beyond DirectoryCalls.ReportPlays.
    public static readonly TimeSpan AdoptionTime = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan AdoptionAnswerTime = TimeSpan.FromSeconds(3);

    // Takes the reports of a group and answers with the plays whose report it took. IsAwaited says
    // that a group or a player waits for the answer: what could not be decided in time comes again.
    public async Task<IReadOnlyCollection<Guid>> ReportAsync(
        string groupId,
        IReadOnlyCollection<PlayReport> reports,
        bool isAwaited,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reports);
        using var adoption = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (isAwaited)
        {
            adoption.CancelAfter(AdoptionTime);
        }

        var (taken, homeless) = await StoreAsync(groupId, reports, cancellationToken);
        foreach (var report in reports
            .Where(report => report.State == PlayState.InWorld
                && !taken.Contains(report.Play.PlayId)
                && !homeless.Contains(report.Play.PlayId))
            .ToArray())
        {
            if (isAwaited && adoption.IsCancellationRequested)
            {
                break;
            }

            var answerTime = isAwaited ? AdoptionAnswerTime : Timeout.InfiniteTimeSpan;
            if (await AdoptAsync(groupId, report, answerTime, adoption.Token, cancellationToken))
            {
                taken.Add(report.Play.PlayId);
            }
        }

        return taken;
    }

    // Asks the group of the plays to end every one whose character is not in the World, unless a
    // later join renewed it, and stores what it answers. Null when no answer came, and without the
    // plays that the group could not settle now.
    public async Task<IReadOnlyList<PlayReport>?> SettleAsync(
        string groupId,
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken cancellationToken)
    {
        return await SettleAsync(groupId, plays, cancellationToken, cancellationToken);
    }

    // Patience ends the wait for the group and nothing else: then no answer came.
    private async Task<IReadOnlyList<PlayReport>?> SettleAsync(
        string groupId,
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken patience,
        CancellationToken cancellationToken)
    {
        if (await AskAsync(groupId, plays, patience, cancellationToken) is not { } reports)
        {
            return null;
        }

        await StoreAsync(groupId, reports, cancellationToken);
        return reports;
    }

    // Asks the same, stores only what has ended, and answers the same.
    public async Task<IReadOnlyList<PlayReport>?> EndFinishedAsync(
        string groupId,
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken cancellationToken)
    {
        if (await AskAsync(groupId, plays, cancellationToken, cancellationToken) is not { } reports)
        {
            return null;
        }

        await StoreAsync(
            groupId, reports.Where(report => report.State == PlayState.Ended).ToArray(), cancellationToken);
        return reports;
    }

    private async Task<IReadOnlyList<PlayReport>?> AskAsync(
        string groupId,
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken patience,
        CancellationToken cancellationToken)
    {
        if (groups.Find(groupId) is not { } group)
        {
            logger.LogError("{PlayCount} plays belong to Shard Group {GroupId}, which does not exist.", plays.Count, groupId);
            return null;
        }

        try
        {
            return await group.Plays.SettleAsync(plays, patience);
        }
        catch (Exception exception) when (
            exception is ShardGroupUnavailableException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "Shard Group {GroupId} did not settle {PlayCount} plays.", groupId, plays.Count);
            return null;
        }
    }

    // Forgets a play whose first order the group refused, so nothing of it is in the group.
    public async Task ForgetRefusedAsync(Guid playId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            delete from account_plays
            where id = @PlayId and attempt = 1 and started_at is null and ended_at is null;
            """,
            new { PlayId = playId },
            cancellationToken: cancellationToken));
    }

    // Lets the account's other characters play when the play's group has been silent for longer
    // than its workers can go on without it, which the group itself reported. The play's own
    // character stays with it, because only the group knows what became of it. False while the
    // group may still have the player.
    public async Task<bool> LeaveBehindAsync(string groupId, Guid playId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            update account_plays play
            set left_behind_at = clock_timestamp()
            from shard_group_reports report
            where play.id = @PlayId
              and report.group_id = play.group_id
              and play.group_id = @GroupId
              and play.ended_at is null
              and play.left_behind_at is null
              and coalesce(
                      (select contact.heard_at from shard_group_contacts contact where contact.group_id = play.group_id),
                      play.opened_at)
                  < clock_timestamp() - make_interval(secs => report.session_lease_seconds + @MarginSeconds);
            """,
            new { PlayId = playId, GroupId = groupId, MarginSeconds = SilenceMargin.TotalSeconds },
            cancellationToken: cancellationToken)) == 1;
    }

    // Ends a play in a group that does not answer and that the character never came to: it lives
    // elsewhere and no move is on its way. All that the group can have is a place that it kept, which
    // runs out by itself. The join that opened the play may still go on, so it asks IsOpenAsync before
    // it wants a ticket. The lock on the character comes first, because an arrival changes that row:
    // this statement sees it, or that join sees the end. False when the group may have the character
    // or a later join renewed the play.
    public async Task<bool> EndBeforeArrivalAsync(OpenPlay play, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(play);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        var parameters = new { PlayId = play.Id, play.CharacterId, play.GroupId, play.Attempt };
        batch.QuerySingleOrDefault<Guid?>(
            "select id from account_characters where id = @CharacterId for no key update;", parameters);
        var ended = batch.QuerySingleOrDefault<Guid?>(
            """
            update account_plays play
            set ended_at = clock_timestamp()
            from account_characters character
            where play.id = @PlayId
              and play.attempt = @Attempt
              and play.ended_at is null
              and play.started_at is null
              and character.id = play.character_id
              and character.home_group is distinct from play.group_id
              and not exists (
                  select 1 from character_moves move
                  where move.character_id = play.character_id and move.ended_at is null)
            returning play.id;
            """,
            parameters);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ended.Value is not null;
    }

    public async Task<bool> IsOpenAsync(Guid playId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from account_plays where id = @PlayId and ended_at is null);",
            new { PlayId = playId },
            cancellationToken: cancellationToken));
    }

    private readonly GroupRounds sweeps = new();

    // Settles the joins that never finished, and ends the connections of the plays that their
    // accounts left behind. It asks all groups at once, so one that hangs holds up only its own plays.
    // Returns how many plays it asked about.
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        return (await Task.WhenAll(groups.All.Select(group =>
            sweeps.RunPartAsync(group.Id, () => SweepAsync(group, cancellationToken))))).Sum();
    }

    // Asks about each play once, so those that stay open never keep the others waiting. A group
    // that does not answer is asked again in the next round.
    private async Task<int> SweepAsync(ShardGroup group, CancellationToken cancellationToken)
    {
        var asked = new HashSet<Guid>();
        while (true)
        {
            var unsettled = await ReadUnsettledAsync(group.Id, asked, cancellationToken);
            asked.UnionWith(unsettled.Select(play => play.Id));
            if (unsettled.Count == 0
                || await SettleAsync(group.Id, unsettled.Select(play => play.AsOfNow).ToArray(), cancellationToken) is not { } reports)
            {
                return asked.Count;
            }

            var inWorld = reports
                .Where(report => report.State == PlayState.InWorld)
                .Select(report => report.Play.PlayId)
                .ToHashSet();
            try
            {
                foreach (var play in unsettled.Where(play => play.LeftBehind && inWorld.Contains(play.Id)))
                {
                    await group.Plays.DisconnectAsync(play.AsOfNow, cancellationToken);
                }
            }
            catch (ShardGroupUnavailableException exception)
            {
                logger.LogWarning(exception, "Shard Group {GroupId} did not end the plays left behind there.", group.Id);
            }

            if (unsettled.Count < BatchSize)
            {
                return asked.Count;
            }
        }
    }

    // Stores the reports that need no decision and returns their plays: those of plays that the
    // directory gave to the group, and those of others where the character lives in the group and
    // neither it nor its account has an open play. What the group says of any other character
    // changes nothing. One that has no home yet may still come to live there, so those plays are
    // returned as homeless and their reports come again.
    // A play that ended before the directory heard of it is stored too, so a late report that it
    // began changes nothing. A play that another transaction stores right now is not returned, so
    // its report comes again.
    private async Task<(HashSet<Guid> Taken, HashSet<Guid> Homeless)> StoreAsync(
        string groupId,
        IReadOnlyCollection<PlayReport> reports,
        CancellationToken cancellationToken)
    {
        if (reports.Count == 0)
        {
            return ([], []);
        }

        var reported = reports.DistinctBy(report => report.Play.PlayId).ToArray();
        var parameters = new
        {
            GroupId = groupId,
            PlayIds = reported.Select(report => report.Play.PlayId).ToArray(),
            AccountIds = reported.Select(report => report.Play.AccountId).ToArray(),
            CharacterIds = reported.Select(report => report.Play.CharacterId).ToArray(),
            ShardIds = reported.Select(report => report.Play.ShardId).ToArray(),
            InWorld = reported.Select(report => report.State == PlayState.InWorld).ToArray(),
            Ended = reported.Select(report => report.State == PlayState.Ended).ToArray(),
            Attempts = reported.Select(report => report.Attempt).ToArray(),
            AccountSessionIds = reported.Select(report => report.AccountSessionId).ToArray(),
            ShardNames = reported.Select(report => report.ShardName).ToArray()
        };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        var known = batch.Query<StoredRow>(UpdateReportedSql, parameters);
        var added = batch.Query<StoredRow>(AddReportedSql, parameters);
        var foreign = batch.Query<ForeignRow>(ForeignSql, parameters);
        await batch.ExecuteAsync(cancellationToken);
        StoredRow[] stored = [.. known.Value, .. added.Value];
        await SocialAccountChanges.NoteAsync(
            scope,
            stored.Select(play => play.MovedAccountId).OfType<Guid>().ToArray(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (foreign.Value.Count > 0)
        {
            logger.LogError(
                "Shard Group {GroupId} reported {PlayCount} plays of characters that do not live there.",
                groupId,
                foreign.Value.Count);
        }

        return (
            [.. stored.Select(play => play.PlayId), .. foreign.Value.Where(play => play.HasHome).Select(play => play.PlayId)],
            [.. foreign.Value.Where(play => !play.HasHome).Select(play => play.PlayId)]);
    }

    // The reports as rows with the alias report.
    private const string Reported = """
        unnest(
            @PlayIds::uuid[], @AccountIds::uuid[], @CharacterIds::uuid[], @ShardIds::text[], @InWorld::boolean[],
            @Ended::boolean[], @Attempts::integer[], @AccountSessionIds::uuid[], @ShardNames::text[])
            as report(id, account_id, character_id, shard_id, in_world, ended, attempt, account_session_id, shard_name)
        """;

    // A play that goes on takes the login of its session, unless that login is over: then a newer
    // one is on its way there. An order that the directory does not know came from a directory that
    // went back since, and the join behind it took up a play that was left behind. Returns every
    // play that the directory knew, with the account when its place in the World changed.
    private const string UpdateReportedSql = $"""
        with known as materialized (
            select play.id
            from account_plays play
            where play.id = any(@PlayIds) and play.group_id = @GroupId
            order by play.id
            for no key update of play
        ), stands as materialized (
            select report.*, account_session.id as active_login_id
            from known
            join {Reported} on report.id = known.id
            left join account_sessions account_session
              on account_session.id = report.account_session_id and account_session.revoked_at is null
        ), changed as (
            update account_plays play
            set started_at = case when stands.in_world then coalesce(play.started_at, clock_timestamp()) else play.started_at end,
                ended_at = case when stands.ended then clock_timestamp() end,
                attempt = greatest(play.attempt, stands.attempt),
                left_behind_at = case
                    when stands.in_world and stands.attempt > play.attempt and not exists (
                        select 1 from account_plays other
                        where other.account_id = play.account_id and other.id <> play.id
                          and other.ended_at is null and other.left_behind_at is null)
                        then null
                    else play.left_behind_at
                end,
                shard_name = coalesce(stands.shard_name, play.shard_name),
                account_session_id = coalesce(stands.active_login_id, play.account_session_id)
            from stands
            where play.id = stands.id
              and play.ended_at is null
              and (stands.ended
                   or stands.attempt > play.attempt
                   or (stands.in_world
                       and (play.started_at is null
                            or play.shard_name is distinct from coalesce(stands.shard_name, play.shard_name)
                            or play.account_session_id is distinct from coalesce(stands.active_login_id, play.account_session_id))))
            returning play.id, play.account_id, play.started_at
        )
        select known.id as "PlayId",
               case when changed.started_at is not null then changed.account_id end as "MovedAccountId"
        from known
        left join changed on changed.id = known.id;
        """;

    // A play in the World waits for AdoptAsync when another open one is in its way.
    private const string AddReportedSql = $"""
        with added as (
            insert into account_plays (
                id, account_id, character_id, account_session_id, group_id, shard_id, shard_name, attempt,
                started_at, ended_at)
            select report.id, report.account_id, report.character_id, report.account_session_id, @GroupId,
                   report.shard_id, report.shard_name, report.attempt,
                   case when report.in_world then clock_timestamp() end,
                   case when report.ended then clock_timestamp() end
            from {Reported}
            join account_characters character
              on character.id = report.character_id
             and character.account_id = report.account_id
             and character.home_group = @GroupId
            where (report.in_world or report.ended)
              and not exists (select 1 from account_plays play where play.id = report.id)
            order by report.id
            on conflict do nothing
            returning id, account_id, started_at
        )
        select id as "PlayId", case when started_at is not null then account_id end as "MovedAccountId"
        from added;
        """;

    // The plays that the directory does not take from this group. A character that the directory
    // does not have counts as one that lives elsewhere.
    private const string ForeignSql = $"""
        select report.id as "PlayId", character.id is null or character.home_group is not null as "HasHome"
        from {Reported}
        left join account_characters character
          on character.id = report.character_id and character.account_id = report.account_id
        where character.home_group is distinct from @GroupId
          and not exists (
                select 1 from account_plays play
                where play.id = report.id and play.group_id = @GroupId);
        """;

    // Takes over a play that the directory does not know: it began before the directory led the
    // plays, or the directory's database went back in time. The other open plays of the account are
    // settled first. One that goes on in another group is the one that the account plays, so the
    // reported one counts as left behind. While nobody knows how another one stands, the report
    // waits, and so does a character that another play still holds.
    private async Task<bool> AdoptAsync(
        string groupId,
        PlayReport report,
        TimeSpan answerTime,
        CancellationToken adoption,
        CancellationToken cancellationToken)
    {
        var play = report.Play;
        foreach (var other in (await ReadOpenAsync(play.AccountId, cancellationToken)).Where(other => other.Id != play.PlayId))
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(adoption);
            patience.CancelAfter(answerTime);
            var isKnown = await SettleAsync(other.GroupId, [other.AsOfNow], patience.Token, cancellationToken) is [var answer]
                && answer.State != PlayState.OnItsWay;
            if (!isKnown && !other.LeftBehind && !await LeaveBehindAsync(other.GroupId, other.Id, cancellationToken))
            {
                return false;
            }
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, new { play.AccountId });
        var adopted = batch.QuerySingleOrDefault<Guid?>(
            """
            insert into account_plays (
                id, account_id, character_id, account_session_id, group_id, shard_id, shard_name, attempt,
                started_at, left_behind_at)
            select @PlayId, character.account_id, character.id, @AccountSessionId, @GroupId, @ShardId, @ShardName, @Attempt,
                   clock_timestamp(),
                   case when exists (
                       select 1 from account_plays other
                       where other.account_id = @AccountId and other.ended_at is null and other.left_behind_at is null)
                       then clock_timestamp()
                   end
            from account_characters character
            where character.id = @CharacterId
              and character.account_id = @AccountId
              and character.home_group = @GroupId
            on conflict do nothing
            returning id;
            """,
            new
            {
                play.PlayId,
                play.AccountId,
                play.CharacterId,
                play.ShardId,
                GroupId = groupId,
                report.AccountSessionId,
                report.ShardName,
                report.Attempt
            });
        var isStored = batch.QuerySingleOrDefault<bool>(
            "select exists (select 1 from account_plays where id = @PlayId);",
            new { play.PlayId });
        await batch.ExecuteAsync(cancellationToken);
        if (adopted.Value is null)
        {
            // Another process of the group reported the play at the same time, so the next report
            // finds it.
            if (isStored.Value)
            {
                return false;
            }

            logger.LogError(
                "Character {CharacterId} is in the World in play {PlayId} of Shard Group {GroupId}, and another open play holds it.",
                play.CharacterId,
                play.PlayId,
                groupId);
            return false;
        }

        await SocialAccountChanges.NoteAsync(scope, [play.AccountId], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<IReadOnlyList<OpenPlay>> ReadOpenAsync(Guid accountId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OpenPlay>(new CommandDefinition(
            OpenPlay.OfAccountSql,
            new { AccountId = accountId },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<OpenPlay>> ReadUnsettledAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptIds,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OpenPlay>(new CommandDefinition(
            $"""
            select {OpenPlay.Columns}
            from account_plays play
            where play.group_id = @GroupId
              and play.ended_at is null
              and (play.started_at is null or play.left_behind_at is not null)
              and (play.left_behind_at is not null
                   or play.attempted_at < clock_timestamp() - make_interval(secs => @UnfinishedJoinSeconds))
              and play.id <> all(@ExceptIds)
            order by play.attempted_at
            limit @BatchSize;
            """,
            new
            {
                GroupId = groupId,
                UnfinishedJoinSeconds = (double)PlayKey.UnfinishedJoinSeconds,
                ExceptIds = exceptIds.ToArray(),
                BatchSize
            },
            cancellationToken: cancellationToken))).AsList();
    }

    private sealed record StoredRow(Guid PlayId, Guid? MovedAccountId);

    private sealed record ForeignRow(Guid PlayId, bool HasHome);
}

// A play that has not ended, as the directory knows it.
internal sealed record OpenPlay(
    Guid Id,
    Guid AccountId,
    Guid CharacterId,
    Guid? AccountSessionId,
    string GroupId,
    string ShardId,
    int Attempt,
    bool Started,
    bool LeftBehind)
{
    // The columns of an open play, over account_plays with the alias play.
    public const string Columns = """
        play.id as "Id",
               play.account_id as "AccountId",
               play.character_id as "CharacterId",
               play.account_session_id as "AccountSessionId",
               play.group_id as "GroupId",
               play.shard_id as "ShardId",
               play.attempt as "Attempt",
               play.started_at is not null as "Started",
               play.left_behind_at is not null as "LeftBehind"
        """;

    public const string OfAccountSql = $"""
        select {Columns}
        from account_plays play
        where play.account_id = @AccountId and play.ended_at is null;
        """;

    public PlayKey Key => new(Id, AccountId, CharacterId, ShardId);

    // The play up to the last join that the directory knew when it read this.
    public PlayAttempt AsOfNow => new(Key, Attempt);
}
