using Dapper;
using Npgsql;

namespace Mmorpg.GameService.Platform.Database;

// The migrations that the database records beyond this build, which a newer release migrated. The
// start records what it found, before the hosted services run, and RefreshAsync looks again,
// because a newer release can migrate the database while this process still serves, when it replaces
// the processes one at a time. What judges data with this build's own rules, such as the economy
// audit, leaves such a database alone, because the expand rule lets this build run on a newer
// schema but does not make its judgment of what the newer release wrote right.
public sealed class DatabaseAheadState
{
    private volatile IReadOnlyList<string> unknownMigrations = [];
    private volatile IReadOnlyCollection<string>? knownMigrations;

    public IReadOnlyList<string> UnknownMigrations => unknownMigrations;

    public bool IsAhead => unknownMigrations.Count > 0;

    // The ids that this build has, and those that the database records beyond them.
    public void Record(IReadOnlyCollection<string> known, IReadOnlyList<string> unknown)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(unknown);
        unknownMigrations = unknown;
        knownMigrations = known;
    }

    // Reads the recorded ids once more. A database never goes back under a running process, so one
    // that is ahead stays ahead, and nothing is known to compare with before the start recorded it.
    public async Task RefreshAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        if (IsAhead || knownMigrations is not { } known)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        unknownMigrations = [.. await connection.QueryAsync<string>(new CommandDefinition(
            "select id from schema_migrations where id <> all (@Known) order by id;",
            new { Known = known.ToArray() },
            cancellationToken: cancellationToken))];
    }
}
