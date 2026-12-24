using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Characters;

// Gives the directory a preview of every character from before it kept any, in short batches beside
// play, so character select can show each of them also before its home answered once. It runs after
// CharacterRegistration, which gives the characters their entries. A step that stopped halfway runs
// again, and the previews that the directory has stay as they are.
internal sealed class CharacterPreviewReport(
    NpgsqlDataSource dataSource,
    ICharacterPreviews previews,
    IAccountDirectory directory,
    OwnShardGroup group) : IDatabaseSeeder
{
    private const string StepId = "directory_previews";
    private const string Revision = "1";
    private const int BatchSize = 500;

    public async Task<IReadOnlyList<string>> PlanAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await PostgresCatalog.TableExistsAsync(connection, "character_data_steps", cancellationToken)
            && await CharacterDataSteps.IsDoneAsync(connection, StepId, Revision, cancellationToken)
            ? []
            : ["Character previews: give the directory a preview of every existing character."];
    }

    public async Task<IReadOnlyList<string>> SeedAsync(CancellationToken cancellationToken)
    {
        if (await CharacterDataSteps.IsDoneAsync(dataSource, StepId, Revision, cancellationToken))
        {
            return [];
        }

        // No connection is held while the directory is called, because it opens its own.
        var reported = 0;
        var characterIds = await ReadBatchAsync(Guid.Empty, cancellationToken);
        while (characterIds.Length > 0)
        {
            await directory.ReportPreviewsAsync(
                group.Id,
                await previews.ReadAsync(characterIds, cancellationToken),
                cancellationToken);
            reported += characterIds.Length;
            characterIds = await ReadBatchAsync(characterIds[^1], cancellationToken);
        }

        await CharacterDataSteps.CompleteAsync(dataSource, StepId, Revision, cancellationToken);
        return [$"Character previews: the directory has a preview of each of {reported} existing characters."];
    }

    private async Task<Guid[]> ReadBatchAsync(Guid afterCharacterId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            $"""
            select id
            from characters
            where id > @AfterCharacterId
              and {CharactersSql.Active}
            order by id
            limit @BatchSize;
            """,
            new { AfterCharacterId = afterCharacterId, BatchSize },
            cancellationToken: cancellationToken))).ToArray();
    }
}
