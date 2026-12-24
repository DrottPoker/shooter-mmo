using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Plays;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// Makes the directory and the groups agree on who plays. Nobody plays on in a group that went back.
// Whoever is in the World of another one stays there, also when the directory forgot it.
internal sealed class PlayCheck(
    NpgsqlDataSource dataSource,
    ClosedDatabases databases,
    ShardGroups groups,
    AccountPlays plays,
    LoginCheck logins)
{
    // The bodies leave when their sessions run out, and until then a run of the check finds them.
    public async Task EndInClosedGroupsAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var group in groups.All.Where(group => run.Closed.Contains(group.Id)))
        {
            var open = 0;
            await OpeningRun.ForEachPageAsync(
                after => group.Plays.ReadOpenAsync(after, OpeningRun.PageSize, cancellationToken),
                report => report.Play.PlayId,
                async page =>
                {
                    open += page.Count;
                    if (run.Corrects)
                    {
                        await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
                        await EndAsync(group, page, cancellationToken);
                    }
                });
            if (open > 0 && !run.Corrects)
            {
                run.Report($"{open} players are still in {group.Id}");
            }
        }
    }

    // Settles every play that the directory has open where one side went back. What is over ends
    // first, in every group, so no play that goes on is measured against another one of its account
    // that is over.
    public async Task CompareAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var group in groups.All.Where(group =>
            run.Corrects && (run.IsDirectoryClosed || run.Closed.Contains(group.Id))))
        {
            await OpeningRun.ForEachPageAsync(
                after => ReadOpenAsync(group.Id, after, cancellationToken),
                play => play.Id,
                async page =>
                {
                    await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
                    await AskAboutAllAsync(
                        group,
                        page.Select(play => play.AsOfNow).ToArray(),
                        waiting => plays.EndFinishedAsync(group.Id, waiting, cancellationToken));
                });
        }

        foreach (var group in groups.All)
        {
            var isGroupClosed = run.Closed.Contains(group.Id);
            if (run.IsDirectoryClosed && !isGroupClosed)
            {
                await OpeningRun.ForEachPageAsync(
                    after => group.Plays.ReadOpenAsync(after, OpeningRun.PageSize, cancellationToken),
                    report => report.Play.PlayId,
                    page => AdoptAsync(run, group, page, cancellationToken));
            }

            if (isGroupClosed || run.IsDirectoryClosed)
            {
                await OpeningRun.ForEachPageAsync(
                    after => ReadOpenAsync(group.Id, after, cancellationToken),
                    play => play.Id,
                    async page =>
                    {
                        if (run.Corrects)
                        {
                            await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
                            await SettleAsync(group, page.Select(play => play.AsOfNow).ToArray(), cancellationToken);
                        }
                        else if (isGroupClosed)
                        {
                            run.Report($"The directory has {page.Count} open plays in {group.Id}.");
                        }
                    });
            }
        }
    }

    // Ends the connection of whoever plays a character that is held, so that nothing is passed on. The
    // databases open when these players have left. A play that is over in its group is settled at once.
    public async Task EndHeldAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        IReadOnlyList<OpenPlay> held;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            held = (await connection.QueryAsync<OpenPlay>(new CommandDefinition(
                $"""
                select {OpenPlay.Columns}
                from account_plays play
                where play.ended_at is null and {CharacterHolds.IsHeldSql("play.character_id")};
                """,
                cancellationToken: cancellationToken))).AsList();
        }

        foreach (var play in held)
        {
            if (!run.Corrects)
            {
                run.Report($"Character {play.CharacterId} is held and still in {play.GroupId}.");
            }
            else if (groups.Find(play.GroupId) is { } group)
            {
                await group.Plays.DisconnectAsync(play.AsOfNow, cancellationToken);
                await SettleAsync(group, [play.AsOfNow], cancellationToken);
            }
        }
    }

    private static async Task EndAsync(
        ShardGroup group,
        IReadOnlyList<PlayReport> page,
        CancellationToken cancellationToken)
    {
        var waiting = page.Where(report => report.State != PlayState.InWorld).Select(AttemptOf).ToArray();
        if (waiting.Length > 0)
        {
            await AskAboutAllAsync(
                group,
                waiting,
                async open => await group.Plays.SettleAsync(open, cancellationToken));
        }

        foreach (var report in page.Where(report => report.State == PlayState.InWorld))
        {
            await group.Plays.DisconnectAsync(AttemptOf(report), cancellationToken);
        }
    }

    // The group told the directory of these plays before the directory went back, so it does not
    // tell it again. A play whose character the directory cannot have ends, because that character
    // is held. One whose character has another home there goes on, and the databases stay closed: that
    // home is older, and a later run corrects it when the group that went back lets the character go.
    private async Task AdoptAsync(
        OpeningRun run,
        ShardGroup group,
        IReadOnlyList<PlayReport> page,
        CancellationToken cancellationToken)
    {
        var inWorld = page.Where(report => report.State == PlayState.InWorld).ToArray();
        await logins.EndEndedAsync(run, inWorld, cancellationToken);
        if (run.Corrects)
        {
            await databases.EnsureUnchangedAsync(run.Closings, cancellationToken);
            var waiting = page.Where(report => report.State != PlayState.InWorld).Select(AttemptOf).ToArray();
            if (waiting.Length > 0)
            {
                await SettleAsync(group, waiting, cancellationToken);
            }

            await logins.TakeInAsync(run, inWorld, cancellationToken);
            await plays.ReportAsync(group.Id, inWorld, isAwaited: false, cancellationToken);
        }

        var unknown = await FindUnknownAsync(inWorld, cancellationToken);
        if (run.Corrects)
        {
            foreach (var play in unknown.Where(play => !play.HasCharacter))
            {
                await group.Plays.DisconnectAsync(
                    AttemptOf(inWorld.First(report => report.Play.PlayId == play.PlayId)), cancellationToken);
            }

            unknown = unknown.Where(play => play.HasCharacter).ToArray();
        }

        if (unknown.Count > 0)
        {
            run.Report($"The directory does not know {unknown.Count} plays in the World of {group.Id}.");
        }
    }

    private Task SettleAsync(
        ShardGroup group,
        IReadOnlyCollection<PlayAttempt> open,
        CancellationToken cancellationToken)
    {
        return AskAboutAllAsync(
            group, open, waiting => plays.SettleAsync(group.Id, waiting, cancellationToken));
    }

    // Asks again about the plays that an answer leaves out. A play that nobody asks about later must
    // not stay unknown when the databases open, so an answer that brings nothing new ends the check.
    private static async Task AskAboutAllAsync(
        ShardGroup group,
        IReadOnlyCollection<PlayAttempt> open,
        Func<IReadOnlyCollection<PlayAttempt>, Task<IReadOnlyList<PlayReport>?>> askAsync)
    {
        var waiting = open;
        while (waiting.Count > 0)
        {
            var answered = (await askAsync(waiting) ?? []).Select(report => report.Play.PlayId).ToHashSet();
            var left = waiting.Where(play => !answered.Contains(play.Play.PlayId)).ToArray();
            if (left.Length == waiting.Count)
            {
                throw new ShardGroupUnavailableException($"Shard Group {group.Id} did not settle {left.Length} plays.");
            }

            waiting = left;
        }
    }

    private async Task<IReadOnlyList<OpenPlay>> ReadOpenAsync(
        string groupId,
        Guid after,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OpenPlay>(new CommandDefinition(
            $"""
            select {OpenPlay.Columns}
            from account_plays play
            where play.group_id = @GroupId and play.ended_at is null and play.id > @After
            order by play.id
            limit @Maximum;
            """,
            new { GroupId = groupId, After = after, Maximum = OpeningRun.PageSize },
            cancellationToken: cancellationToken))).AsList();
    }

    private async Task<IReadOnlyList<UnknownPlay>> FindUnknownAsync(
        IReadOnlyCollection<PlayReport> inWorld,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<UnknownPlay>(new CommandDefinition(
            """
            select reported.id as "PlayId", character.id is not null as "HasCharacter"
            from unnest(@PlayIds::uuid[], @AccountIds::uuid[], @CharacterIds::uuid[])
                as reported(id, account_id, character_id)
            left join account_characters character
              on character.id = reported.character_id and character.account_id = reported.account_id
            where not exists (select 1 from account_plays play where play.id = reported.id);
            """,
            new
            {
                PlayIds = inWorld.Select(report => report.Play.PlayId).ToArray(),
                AccountIds = inWorld.Select(report => report.Play.AccountId).ToArray(),
                CharacterIds = inWorld.Select(report => report.Play.CharacterId).ToArray()
            },
            cancellationToken: cancellationToken))).AsList();
    }

    private static PlayAttempt AttemptOf(PlayReport report) => new(report.Play, report.Attempt);

    private sealed record UnknownPlay(Guid PlayId, bool HasCharacter);
}
