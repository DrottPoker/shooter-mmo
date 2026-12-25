using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// Whether the databases are open now, and otherwise why not.
internal sealed record OpeningReport(bool IsOpen, IReadOnlyList<string> Problems);

// Brings the databases together again after one of them went back in time, as
// docs/GAME_SERVICE_MODULES.md describes under The Opening Check. It changes the databases that are
// closed and the directory, deletes nothing that somebody could miss, and opens them only when its
// audit finds nothing more. It may stop anywhere and run again.
internal sealed class OpeningCheck(
    NpgsqlDataSource dataSource,
    ShardGroups groups,
    ClosedDatabases databases,
    CharacterCheck characters,
    PlayCheck plays,
    LoginCheck logins,
    FactCheck facts,
    ItemCheck items,
    ILogger<OpeningCheck> logger)
{
    // Corrects what the lost seconds left behind and opens the databases. What it cannot decide
    // about a character holds that character and nobody else.
    public async Task<OpeningReport> RunAsync(CancellationToken cancellationToken)
    {
        var closings = await databases.ReadAsync(cancellationToken);
        if (closings.Count == 0)
        {
            return new OpeningReport(true, []);
        }

        IReadOnlyList<string> problems;
        try
        {
            await WaitForStartsAsync(cancellationToken);
            var correction = new OpeningRun(closings, Corrects: true);
            problems = await RunAsync(correction, cancellationToken);
            if (problems.Count == 0)
            {
                problems = await RunAsync(
                    new OpeningRun(closings, Corrects: false) { StuckMoves = correction.StuckMoves }, cancellationToken);
            }

            if (problems.Count == 0)
            {
                await databases.OpenAsync(closings, cancellationToken);
                return new OpeningReport(true, []);
            }

            // Players who came back after another check opened the databases are no problem.
            await databases.EnsureUnchangedAsync(closings, cancellationToken);
        }
        catch (ClosingsChangedException exception)
        {
            // Another check that opened them knew as much as this one. What was closed again needs a
            // check of its own.
            if ((await databases.ReadAsync(cancellationToken)).Count == 0)
            {
                return new OpeningReport(true, []);
            }

            problems = [exception.Message];
        }

        foreach (var problem in problems)
        {
            logger.LogError("The databases {Databases} stay closed: {Problem}", string.Join(", ", closings.Keys), problem);
        }

        return new OpeningReport(false, problems);
    }

    // The audit across the groups, which changes nothing. In a game that is open it can find a
    // character or an item that is just moving.
    public async Task<IReadOnlyList<string>> AuditAsync(CancellationToken cancellationToken)
    {
        return await RunAsync(
            new OpeningRun(await databases.ReadAsync(cancellationToken), Corrects: false), cancellationToken);
    }

    // A group that this service does not know is never asked, so its characters would look lost. The
    // whole check waits until the settings name it.
    //
    // The logins and the items are right only when every character and every play is where it belongs.
    // The login of a play that the directory could not take in yet looks as if nobody used it, and a
    // character that its group could not set aside yet must keep its items, because what it had is
    // compared with what it arrived with. So they wait for the run that finds no such problem.
    private async Task<IReadOnlyList<string>> RunAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        foreach (var groupId in await FindUnknownGroupsAsync(cancellationToken))
        {
            run.Report(
                $"The directory's database names the Shard Group {groupId}, and the settings of this service do not, so nothing was checked.");
        }

        if (run.Problems.Count > 0)
        {
            return run.Problems;
        }

        try
        {
            await plays.EndInClosedGroupsAsync(run, cancellationToken);
            await characters.RunAsync(run, cancellationToken);
            await plays.CompareAsync(run, cancellationToken);
            if (!run.Corrects || run.Problems.Count == 0)
            {
                await logins.RunAsync(run, cancellationToken);
                await facts.RunAsync(run, cancellationToken);
                await items.RunAsync(run, cancellationToken);
            }

            await plays.EndHeldAsync(run, cancellationToken);
        }
        catch (ShardGroupUnavailableException exception)
        {
            run.Report($"A Shard Group did not answer: {exception.Message}");
        }

        return run.Problems;
    }

    // A group that was emptied and removed is still known to a directory from before the removal. No
    // character lives or plays there then, so there is nothing to ask it.
    private async Task<IReadOnlyList<string>> FindUnknownGroupsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var named = await connection.QueryAsync<string>(new CommandDefinition(
            """
            select name from closed_databases where name <> @Directory
            union
            select home_group from account_characters where home_group is not null
            union
            select from_group from character_moves where ended_at is null and from_group is not null
            union
            select to_group from character_moves where ended_at is null
            union
            select group_id from account_plays where ended_at is null
            union
            select group_id from shard_group_contacts
            where group_id not in (select group_id from retiring_shard_groups);
            """,
            new { ClosedDatabases.Directory },
            cancellationToken: cancellationToken));
        return [.. named.Where(groupId => groups.Find(groupId) is null).Order(StringComparer.Ordinal)];
    }

    // Every move that began before the databases were closed is visible after this, because its
    // start held the table. A start that comes later sees that they are closed.
    private async Task WaitForStartsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "lock table character_moves in share row exclusive mode;",
            transaction: transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }
}
