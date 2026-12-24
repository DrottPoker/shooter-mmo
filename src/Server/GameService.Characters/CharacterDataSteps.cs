using Dapper;
using Npgsql;

namespace Mmorpg.GameService.Characters;

// Which one-time steps over the stored characters are complete.
internal static class CharacterDataSteps
{
    public static async Task<bool> IsDoneAsync(
        NpgsqlDataSource dataSource,
        string stepId,
        string revision,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await IsDoneAsync(connection, stepId, revision, cancellationToken);
    }

    public static async Task<bool> IsDoneAsync(
        NpgsqlConnection connection,
        string stepId,
        string revision,
        CancellationToken cancellationToken)
    {
        var stored = await connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "select revision from character_data_steps where id = @StepId;",
            new { StepId = stepId },
            cancellationToken: cancellationToken));
        return string.Equals(stored, revision, StringComparison.Ordinal);
    }

    public static async Task CompleteAsync(
        NpgsqlDataSource dataSource,
        string stepId,
        string revision,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into character_data_steps (id, revision, completed_at)
            values (@StepId, @Revision, now())
            on conflict (id) do update
            set revision = excluded.revision,
                completed_at = excluded.completed_at;
            """,
            new { StepId = stepId, Revision = revision },
            cancellationToken: cancellationToken));
    }
}
