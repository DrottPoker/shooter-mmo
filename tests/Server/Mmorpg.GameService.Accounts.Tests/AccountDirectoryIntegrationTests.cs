using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Accounts.Tests;

// A group hears only of the accounts whose characters live or play there, and what it says about
// any other changes nothing. A group that is broken into reaches no further than its own players.
public sealed class AccountDirectoryIntegrationTests
{
    private const string Stranger = "group-2";

    [PostgresIntegrationFact]
    public async Task AGroupHearsNothingOfTheAccountsOfAnotherOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();

        Assert.Equal((1, 1, 1), await HeardAsync(directory, ShardGroups.First, player));
        Assert.Equal((0, 0, 0), await HeardAsync(directory, Stranger, player));

        // An open play in the group makes the account its own for as long as it lasts.
        await context.ExecuteAsync(
            $"""
            insert into account_plays (id, account_id, character_id, group_id, shard_id, attempt)
            values (gen_random_uuid(), '{player.Registration.AccountId}', '{player.Character.Id}', '{Stranger}', 'shard', 1);
            """);
        Assert.Equal((1, 1, 1), await HeardAsync(directory, Stranger, player));
        await context.ExecuteAsync("update account_plays set ended_at = now();");
        Assert.Equal((0, 0, 0), await HeardAsync(directory, Stranger, player));
    }

    [PostgresIntegrationFact]
    public async Task AGroupKeepsNoLoginOfAnotherOneAlive()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        await context.ExecuteAsync("update account_sessions set expires_at = now() + interval '1 minute';");
        const string extended = "select count(*) from account_sessions where expires_at > now() + interval '2 minutes';";

        await HeardAsync(directory, Stranger, player);
        Assert.Equal(0, await context.ExecuteScalarIntAsync(extended));
        await HeardAsync(directory, ShardGroups.First, player);
        Assert.Equal(1, await context.ExecuteScalarIntAsync(extended));
    }

    [PostgresIntegrationFact]
    public async Task AGroupShowsNoCharacterOfAnotherOne()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var home = await context.ExecuteScalarIntAsync("select home_number::int from account_characters;");
        var preview = new CharacterPreview(
            player.Character.Id, home, DateTime.UtcNow.AddMinutes(1), 0, 60, "human_male", [], false, []);
        const string shown = "select count(*) from account_character_previews where preview ->> 'level' = '60';";

        await directory.ReportPreviewsAsync(Stranger, [preview], CancellationToken.None);
        Assert.Equal(0, await context.ExecuteScalarIntAsync(shown));
        await directory.ReportPreviewsAsync(ShardGroups.First, [preview], CancellationToken.None);
        Assert.Equal(1, await context.ExecuteScalarIntAsync(shown));
    }

    [PostgresIntegrationFact]
    public async Task AGroupTakesNoCharacterOfAnotherOneByRegisteringIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var known = new RegisteredCharacter(
            player.Character.Id, player.Registration.AccountId, "Taken", "TAKEN", DateTime.UtcNow, null);
        var unknown = known with { Id = Guid.NewGuid(), Name = "Older", NormalizedName = "OLDER" };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.RegisterCharactersAsync(Stranger, [known, unknown], CancellationToken.None));
        Assert.Equal($"{player.Character.Name} {ShardGroups.First}", await EntriesAsync());

        // The first group had characters before the directory, and changes no entry that is there.
        await directory.RegisterCharactersAsync(ShardGroups.First, [known, unknown], CancellationToken.None);
        Assert.Equal($"{player.Character.Name} {ShardGroups.First}, Older {ShardGroups.First}", await EntriesAsync());

        Task<string?> EntriesAsync() => context.ExecuteScalarStringAsync(
            "select string_agg(name || ' ' || home_group, ', ' order by created_at) from account_characters;");
    }

    private static async Task<(int Facts, int Usernames, int Logins)> HeardAsync(
        IAccountDirectory directory,
        string groupId,
        IntegrationPlayer player)
    {
        Guid[] accounts = [player.Registration.AccountId];
        var facts = await directory.ReadFactsAsync(groupId, accounts, CancellationToken.None);
        var usernames = await directory.ReadUsernamesAsync(groupId, accounts, CancellationToken.None);
        var logins = await directory.ReportPlayingLoginsAsync(
            groupId,
            [new PlayingLogin(player.Registration.AccountId, player.Registration.SessionId, 0)],
            CancellationToken.None);
        return (facts.Count, usernames.Count, logins.Count);
    }
}
