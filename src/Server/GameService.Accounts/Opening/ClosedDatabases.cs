using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// Which databases are closed, because they may be behind the others, as docs/GAME_SERVICE_MODULES.md
// describes under The Opening Check. A join and the start of a move read it in their transaction.
// Everything else asks this door before it asks the directory.
internal sealed class ClosedDatabases(NpgsqlDataSource dataSource, TimeProvider clock, ILogger<ClosedDatabases> logger)
{
    // The name of the directory's own database. The others have the names of their groups.
    public const string Directory = "directory";

    public const string ClosedCode = DirectoryAvailability.ClosedCode;

    // The conditions over closed_databases for statements of the directory.
    public const string IsAnyClosedSql = "exists (select 1 from closed_databases)";

    // How long a process goes on with what it read, so a request rarely waits for the read.
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(1);

    // How long a request waits for a newer answer than the last one.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(250);

    private readonly Lock gate = new();
    private volatile Known? known;
    private Reading? current;

    // Throws while the directory's database is closed, as if it did not answer.
    public async ValueTask EnsureDirectoryOpenAsync(CancellationToken cancellationToken)
    {
        if ((await ReadCachedAsync(cancellationToken)).Contains(Directory))
        {
            throw new ServiceUnavailableException(ClosedCode, DirectoryAvailability.ClosedMessage);
        }
    }

    public async ValueTask<bool> IsAnyClosedAsync(CancellationToken cancellationToken)
    {
        return (await ReadCachedAsync(cancellationToken)).Count > 0;
    }

    public async ValueTask<bool> IsDirectoryClosedAsync(CancellationToken cancellationToken)
    {
        return (await ReadCachedAsync(cancellationToken)).Contains(Directory);
    }

    // Every closed database with the id of its closing. A database that is closed again gets a new
    // one, so whoever checks it knows whether it is still what the check began with.
    public async Task<IReadOnlyDictionary<string, Guid>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await ReadAsync(connection, transaction: null, "select name, closing_id from closed_databases;", cancellationToken);
    }

    // Whoever read something from a closed game and changes it afterwards asks this in between, so
    // it never changes what came after the opening.
    public async Task EnsureUnchangedAsync(
        IReadOnlyDictionary<string, Guid> closings,
        CancellationToken cancellationToken)
    {
        Compare(closings, await ReadAsync(cancellationToken));
    }

    // The same for a transaction of the directory, which nobody opens or closes a database under.
    // The transactions of two checks follow each other here, so this lock comes before every other.
    public static async Task LockAsync(
        PostgresTransactionScope scope,
        IReadOnlyDictionary<string, Guid> closings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Compare(closings, await ReadAsync(
            scope.Connection,
            scope.Transaction,
            "select name, closing_id from closed_databases order by name for update;",
            cancellationToken));
    }

    // Closes databases before they go back to an earlier moment. A directory is closed in the
    // database that was put back, before a process uses it.
    public async Task CloseAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into closed_databases (name)
            select distinct closed.name
            from unnest(@Names::text[]) as closed(name)
            order by closed.name
            on conflict (name) do update set closing_id = excluded.closing_id;
            """,
            new { Names = names.ToArray() },
            cancellationToken: cancellationToken));
        Forget();
    }

    // Opens what was checked, unless something was closed since. A group that answered the check was
    // heard from just now, however old the last contact is that the directory remembers. What came
    // back may have forgotten the moves out of a retiring group, so its time begins again.
    public async Task OpenAsync(IReadOnlyDictionary<string, Guid> closings, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockAsync(new PostgresTransactionScope(connection, transaction), closings, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            update shard_group_contacts set heard_at = clock_timestamp();
            update retiring_shard_groups set retiring_since = clock_timestamp();
            delete from closed_databases where closing_id = any(@ClosingIds);
            """,
            new { ClosingIds = closings.Values.ToArray() },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        Forget();
    }

    private static async Task<IReadOnlyDictionary<string, Guid>> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        return (await connection.QueryAsync<(string Name, Guid ClosingId)>(new CommandDefinition(
            sql,
            transaction: transaction,
            cancellationToken: cancellationToken))).ToDictionary(closing => closing.Name, closing => closing.ClosingId, StringComparer.Ordinal);
    }

    private static void Compare(IReadOnlyDictionary<string, Guid> before, IReadOnlyDictionary<string, Guid> now)
    {
        ArgumentNullException.ThrowIfNull(before);
        if (before.Count != now.Count || before.Except(now).Any())
        {
            throw new ClosingsChangedException();
        }
    }

    // Waits for the database only for the first answer and for a moment of each later one. While it
    // does not answer, the last answer holds: a directory never goes back under a running process,
    // and whoever has a cached login goes on as before.
    private async ValueTask<IReadOnlySet<string>> ReadCachedAsync(CancellationToken cancellationToken)
    {
        var last = known;
        if (last is not null && clock.GetElapsedTime(last.ReadAt) < Lifetime)
        {
            return last.Names;
        }

        var reading = JoinReading();
        if (last is null)
        {
            return await reading.Names.WaitAsync(cancellationToken);
        }

        var patience = Patience - clock.GetElapsedTime(reading.StartedAt);
        if (patience > TimeSpan.Zero)
        {
            await Task.WhenAny(reading.Names, Task.Delay(patience, clock, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
        }

        return reading.Names.IsCompletedSuccessfully ? await reading.Names : last.Names;
    }

    // One read answers everybody who waits, so it belongs to none of them.
    private Reading JoinReading()
    {
        lock (gate)
        {
            if (current is null)
            {
                var completion = new TaskCompletionSource<IReadOnlySet<string>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                var reading = new Reading(completion.Task, clock.GetTimestamp());
                _ = Task.Run(() => ReadForAllAsync(reading, completion), CancellationToken.None);
                current = reading;
            }

            return current;
        }
    }

    private async Task ReadForAllAsync(Reading reading, TaskCompletionSource<IReadOnlySet<string>> completion)
    {
        try
        {
            var names = (await ReadAsync(CancellationToken.None)).Keys.ToHashSet(StringComparer.Ordinal);
            Finish(reading, names);
            completion.SetResult(names);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Which databases are closed could not be read. The last answer holds.");
            Finish(reading, known?.Names);
            completion.SetException(exception);
            _ = completion.Task.Exception;
        }
    }

    // An answer from before somebody closed or opened a database here counts no more.
    private void Finish(Reading reading, IReadOnlySet<string>? names)
    {
        lock (gate)
        {
            if (current == reading)
            {
                current = null;
                known = names is null ? null : new Known(names, clock.GetTimestamp());
            }
        }
    }

    private void Forget()
    {
        lock (gate)
        {
            current = null;
            known = null;
        }
    }

    private sealed record Known(IReadOnlySet<string> Names, long ReadAt);

    private sealed record Reading(Task<IReadOnlySet<string>> Names, long StartedAt);
}

// Another check opened the databases, or somebody closed one again.
internal sealed class ClosingsChangedException()
    : Exception("The closed databases are not the ones that the check began with.");
