using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Characters.Tests;

// The characters from before the directory get their entries in batches beside play, and the ones
// that GameService from before the directory creates meanwhile get theirs from a trigger.
public sealed class CharacterRegistrationIntegrationTests
{
    private const int Characters = 2_500;

    private static readonly OwnShardGroup Group = new(ShardGroups.First);

    [PostgresIntegrationFact]
    public async Task AFillThatStoppedHalfwayGoesOnAndKeepsTheEntriesThatExist()
    {
        await using var context = await CreateWithUnregisteredCharactersAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var stopping = new StoppingDirectory(directory, batches: 1);

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new CharacterRegistration(context.DataSource, stopping, Group).SeedAsync(CancellationToken.None));

        Assert.Equal(1_000, await EntriesAsync(context));
        Assert.Equal(0, await StepsAsync(context));
        await context.ExecuteAsync(
            "update account_characters set home_number = 7 where id = (select id from account_characters order by id limit 1);");

        var registration = new CharacterRegistration(context.DataSource, directory, Group);
        Assert.Single(await registration.PlanAsync(CancellationToken.None));
        Assert.Single(await registration.SeedAsync(CancellationToken.None));

        Assert.Equal(0, await DifferencesAsync(context));
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            "select count(*) from account_characters where home_number = 7;"));
        Assert.Empty(await registration.PlanAsync(CancellationToken.None));
        Assert.Empty(await registration.SeedAsync(CancellationToken.None));
    }

    [PostgresIntegrationFact]
    public async Task TwoProcessesThatFillAtOnceGiveEveryCharacterOneEntry()
    {
        await using var context = await CreateWithUnregisteredCharactersAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();

        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            new CharacterRegistration(context.DataSource, directory, Group).SeedAsync(CancellationToken.None)));

        Assert.Equal(Characters, await EntriesAsync(context));
        Assert.Equal(0, await DifferencesAsync(context));
        Assert.Equal(1, await StepsAsync(context));
    }

    // Rare with the two readers above, so the same batch comes many times at once here.
    [PostgresIntegrationFact]
    public async Task TheSameCharactersRegisteredAtOnceNeverFail()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var before = await EntriesAsync(context);

        for (var round = 0; round < 40; round++)
        {
            var characters = Enumerable.Range(0, 25)
                .Select(index => Character(player.Registration.AccountId, $"Hero {round} {index}"))
                .ToArray();
            await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => directory.RegisterCharactersAsync(ShardGroups.First, characters, CancellationToken.None)));
        }

        Assert.Equal(before + 1_000, await EntriesAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task ANameOfAnotherCharacterStopsTheRegistration()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var directory = context.Services.GetRequiredService<IAccountDirectory>();
        var first = Character(player.Registration.AccountId, "Same Hero");
        var second = Character(player.Registration.AccountId, "Same Hero");
        var before = await EntriesAsync(context);
        await directory.RegisterCharactersAsync(ShardGroups.First, [first], CancellationToken.None);

        var stopped = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            directory.RegisterCharactersAsync(ShardGroups.First, [first, second], CancellationToken.None));

        Assert.Contains(second.Id.ToString(), stopped.Message, StringComparison.Ordinal);
        Assert.Equal(before + 1, await EntriesAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task TheUpgradeFillsTheEntriesWithAPoolOfOneConnection()
    {
        await using var context = await CreateWithUnregisteredCharactersAsync();
        await using var process = context.WithOneConnection();

        await process.InitializeDatabaseAsync();

        Assert.Equal(0, await DifferencesAsync(context));
        Assert.Equal(1, await StepsAsync(context));
    }

    // The statements that GameService from before the directory runs, which know no entry.
    [PostgresIntegrationFact]
    public async Task ACharacterOfTheVersionBeforeGetsItsEntryFromTheTrigger()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var id = Guid.NewGuid();
        await context.ExecuteAsync(
            $"""
            insert into characters (id, account_id, name, normalized_name)
            values ('{id}', '{player.Registration.AccountId}', 'Older Hero', 'OLDER HERO');
            """);

        Assert.Equal("group-1 1 Older Hero", await context.ExecuteScalarStringAsync(
            $"select concat_ws(' ', home_group, home_number, name) from account_characters where id = '{id}';"));

        await context.ExecuteAsync($"update characters set deleted_at = now() where id = '{id}';");

        Assert.Equal(0, await DifferencesAsync(context));
        Assert.Equal(1, await context.ExecuteScalarIntAsync(
            "select count(*) from account_characters where deleted_at is not null;"));
        var taken = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new Mmorpg.GameService.Accounts.CreateCharacterRequest("older hero"),
            CancellationToken.None);
        Assert.Equal("character_name_taken", taken.Error!.Code);
    }

    private static RegisteredCharacter Character(Guid accountId, string name)
    {
        return new RegisteredCharacter(
            Guid.NewGuid(), accountId, name, name.ToUpperInvariant(), DateTime.UtcNow, null);
    }

    private static async Task<PostgresIntegrationTestContext> CreateWithUnregisteredCharactersAsync()
    {
        var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        await context.ExecuteAsync(
            $"""
            insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
            select md5('account' || n)::uuid, 'many' || n, 'many' || n, 'many' || n, 'many' || n, 'many'
            from generate_series(1, {Characters}) n;
            insert into characters (id, account_id, name, normalized_name, deleted_at)
            select md5('character' || n)::uuid, md5('account' || n)::uuid, 'Many' || n, 'MANY' || n,
                case when n % 10 = 0 then now() end
            from generate_series(1, {Characters}) n;
            delete from account_characters;
            delete from character_data_steps where id = 'directory_entries';
            """);
        return context;
    }

    private static Task<int> EntriesAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from account_characters;");
    }

    private static Task<int> StepsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            "select count(*) from character_data_steps where id = 'directory_entries';");
    }

    // A character that moved in began in the directory, so only the others share the time.
    private static Task<int> DifferencesAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            """
            select count(*)
            from account_characters entry
            full join characters character on character.id = entry.id
            where (entry.id, entry.account_id, entry.name, entry.normalized_name, entry.deleted_at)
                is distinct from (character.id, character.account_id, character.name, character.normalized_name,
                    character.deleted_at)
               or (entry.created_at <> character.created_at
                   and not exists (select 1 from character_arrivals where character_id = character.id));
            """);
    }

    // The directory answers a number of batches, and then the process stops.
    private sealed class StoppingDirectory(IAccountDirectory inner, int batches) : IAccountDirectory
    {
        private int remaining = batches;

        public Task RegisterCharactersAsync(
            string groupId,
            IReadOnlyCollection<RegisteredCharacter> characters,
            CancellationToken cancellationToken)
        {
            return remaining-- > 0
                ? inner.RegisterCharactersAsync(groupId, characters, cancellationToken)
                : throw new OperationCanceledException("The process stops here.");
        }

        public Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
            string groupId,
            IReadOnlyCollection<Guid> accountIds,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
            string groupId,
            IReadOnlyCollection<Guid> accountIds,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
            string groupId,
            IReadOnlyCollection<PlayingLogin> logins,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<CharacterLook>> ReadLooksWithoutHomeAsync(CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ReportPreviewsAsync(
            string groupId,
            IReadOnlyCollection<CharacterPreview> previews,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}
