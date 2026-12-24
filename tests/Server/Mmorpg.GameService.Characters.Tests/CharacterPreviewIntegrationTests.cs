using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Characters.Tests;

// Which of two previews of a character the directory keeps.
public sealed class CharacterPreviewIntegrationTests
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    // Reports overtake each other, and one from a home that the character left comes late. So does
    // one that comes before the directory knows the new home, which has its first preview from the
    // move itself.
    [PostgresIntegrationFact]
    public async Task ThePreviewOfTheNewestHomeCountsAndOfOneHomeTheLatest()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var read = DateTime.UtcNow.AddMinutes(1);

        var first = await LevelsAsync(context);
        await ReportAsync(home: 2, read, level: 20);
        Assert.Equal(first, await LevelsAsync(context));
        await MoveHomeAsync(2);
        await ReportAsync(home: 2, read, level: 20);
        Assert.Equal("Integration Hero 20", await LevelsAsync(context));
        await ReportAsync(home: 2, read.AddSeconds(-1), level: 19);
        await ReportAsync(home: 1, read.AddSeconds(5), level: 30);
        Assert.Equal("Integration Hero 20", await LevelsAsync(context));
        await MoveHomeAsync(3);
        await ReportAsync(home: 3, read.AddSeconds(-5), level: 21);
        Assert.Equal("Integration Hero 21", await LevelsAsync(context));

        // One without news still moves the time, so one from before it is late.
        await ReportAsync(home: 3, read.AddSeconds(20), level: 21);
        await ReportAsync(home: 3, read.AddSeconds(15), level: 22);
        Assert.Equal("Integration Hero 21", await LevelsAsync(context));

        Task MoveHomeAsync(int home)
        {
            return context.ExecuteAsync($"update account_characters set home_number = {home};");
        }

        Task ReportAsync(long home, DateTime readAt, int level)
        {
            return directory.ReportPreviewsAsync(
                ShardGroups.First,
                [new CharacterPreview(player.Character.Id, home, readAt, 0, level, "human_male", [], false, [])],
                CancellationToken.None);
        }
    }

    [PostgresIntegrationFact]
    public async Task TheMovesOfACharacterGoWhenTheWindowOfTheItemHistoryEnds()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.RegisterPlayerAsync();
        await context.ExecuteAsync(
            """
            update character_moves set started_at = now() - interval '3 days', ended_at = null, has_arrived = null;
            update character_arrivals set arrived_at = now() - interval '12 hours';
            """);

        var early = await RetentionPasses.RunAsync(context, Day, Day);
        Assert.Equal(0, early.Task("character_moves").Deleted);
        Assert.Equal(0, early.Task("character_arrivals").Deleted);

        await context.ExecuteAsync(
            """
            update character_moves set ended_at = now() - interval '2 days', has_arrived = true;
            update character_arrivals set arrived_at = now() - interval '2 days';
            """);
        var due = await RetentionPasses.RunAsync(context, Day, Day);
        Assert.Equal(1, due.Task("character_moves").Deleted);
        Assert.Equal(1, due.Task("character_arrivals").Deleted);
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from characters;"));
    }

    private static Task<string?> LevelsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarStringAsync(
            """
            select string_agg(character.name || ' ' || (stored.preview ->> 'level'), ', ' order by character.name)
            from account_character_previews stored
            join account_characters character on character.id = stored.character_id;
            """);
    }
}
