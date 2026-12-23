using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Characters;

// Gives every character from before the directory its entry there, in short batches beside play.
// The trigger of CharacterDirectoryEntryMigration gives one to the characters that GameService from
// before the directory creates meanwhile, so the step is complete once it has read to the end. A
// step that stopped halfway runs again and skips the entries that exist.
internal sealed class CharacterRegistration(
    NpgsqlDataSource dataSource,
    IAccountDirectory directory) : IDatabaseSeeder
{
    private const string StepId = "directory_entries";
    private const string Revision = "1";
    private const int BatchSize = 1_000;

    public async Task<IReadOnlyList<string>> PlanAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await PostgresCatalog.TableExistsAsync(connection, "character_data_steps", cancellationToken)
            && await IsDoneAsync(connection, cancellationToken)
            ? []
            : ["Character entries: give every existing character its entry in the directory."];
    }

    public async Task<IReadOnlyList<string>> SeedAsync(CancellationToken cancellationToken)
    {
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            if (await IsDoneAsync(connection, cancellationToken))
            {
                return [];
            }
        }

        // No connection is held while the directory is called, because it opens its own.
        var registered = 0;
        var characters = await ReadBatchAsync(Guid.Empty, cancellationToken);
        while (characters.Length > 0)
        {
            await directory.RegisterCharactersAsync(characters, cancellationToken);
            registered += characters.Length;
            characters = await ReadBatchAsync(characters[^1].Id, cancellationToken);
        }

        await using var completion = await dataSource.OpenConnectionAsync(cancellationToken);
        await completion.ExecuteAsync(new CommandDefinition(
            """
            insert into character_data_steps (id, revision, completed_at)
            values (@StepId, @Revision, now())
            on conflict (id) do update
            set revision = excluded.revision,
                completed_at = excluded.completed_at;
            """,
            new { StepId, Revision },
            cancellationToken: cancellationToken));
        return [$"Character entries: the directory has an entry for each of {registered} existing characters."];
    }

    private async Task<RegisteredCharacter[]> ReadBatchAsync(Guid afterCharacterId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<RegisteredCharacter>(new CommandDefinition(
            """
            select id as "Id", account_id as "AccountId", name as "Name",
                   normalized_name as "NormalizedName", created_at as "CreatedAt", deleted_at as "DeletedAt"
            from characters
            where id > @AfterCharacterId
            order by id
            limit @BatchSize;
            """,
            new { AfterCharacterId = afterCharacterId, BatchSize },
            cancellationToken: cancellationToken))).ToArray();
    }

    private static async Task<bool> IsDoneAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var revision = await connection.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "select revision from character_data_steps where id = @StepId;",
            new { StepId },
            cancellationToken: cancellationToken));
        return string.Equals(revision, Revision, StringComparison.Ordinal);
    }
}
