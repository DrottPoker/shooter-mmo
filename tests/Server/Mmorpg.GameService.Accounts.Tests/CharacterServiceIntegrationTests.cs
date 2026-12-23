using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Accounts.Tests;

// The directory's entry of a character: its unique name, its home, and that it never exists without
// the character in the group or the other way around.
public sealed class CharacterServiceIntegrationTests
{
    private static readonly TimeSpan MustFinishWithin = TimeSpan.FromSeconds(30);

    [PostgresIntegrationFact]
    public async Task ANewCharacterHasItsHomeInTheOnlyGroup()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();

        Assert.Equal("group-1 1 Integration Hero", await context.ExecuteScalarStringAsync(
            $"select concat_ws(' ', home_group, home_number, name) from account_characters where id = '{player.Character.Id}';"));
        await AssertBothSidesAgreeAsync(context);
    }

    // Different accounts ask for one name at the same moment, in whichever case.
    [PostgresIntegrationFact]
    public async Task ANameGoesToExactlyOneOfTheAccountsThatAskAtOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var accounts = await RegisterAccountsAsync(context, 6);

        for (var round = 0; round < 5; round++)
        {
            var name = $"Wanted {(char)('A' + round)}";
            var results = await Task.WhenAll(accounts.Select((account, index) => context.CharacterService.CreateAsync(
                account,
                new CreateCharacterRequest(index % 2 == 0 ? name : name.ToLowerInvariant()),
                CancellationToken.None))).WaitAsync(MustFinishWithin);

            Assert.Single(results, result => result.Succeeded);
            Assert.All(
                results.Where(result => !result.Succeeded),
                result => Assert.Equal("character_name_taken", result.Error!.Code));
        }

        await AssertBothSidesAgreeAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task CreationsOfOneAccountAtOnceStopAtItsLimit()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var account = Assert.Single(await RegisterAccountsAsync(context, 1));

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => context.CharacterService.CreateAsync(
            account,
            new CreateCharacterRequest($"Limit {(char)('A' + index)}"),
            CancellationToken.None))).WaitAsync(MustFinishWithin);

        Assert.Equal(5, results.Count(result => result.Succeeded));
        Assert.All(
            results.Where(result => !result.Succeeded),
            result => Assert.Equal("character_limit_reached", result.Error!.Code));
        await AssertBothSidesAgreeAsync(context);
    }

    // The process stops, or the group fails, once the character is written and before the commit.
    [PostgresIntegrationFact]
    public async Task ACreationThatStopsInTheGroupLeavesNoEntryAndTheNameFree()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var account = Assert.Single(await RegisterAccountsAsync(context, 1));
        var stopping = ActivatorUtilities.CreateInstance<CharacterService>(
            context.Services,
            new StoppingGroupCharacters(context.Services.GetRequiredService<IGroupCharacters>()));

        await Assert.ThrowsAsync<OperationCanceledException>(() => stopping.CreateAsync(
            account,
            new CreateCharacterRequest("Halfway"),
            CancellationToken.None));

        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from account_characters;"));
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from characters;"));
        var again = await context.CharacterService.CreateAsync(
            account,
            new CreateCharacterRequest("Halfway"),
            CancellationToken.None);
        Assert.True(again.Succeeded, again.Error?.Message);
        await AssertBothSidesAgreeAsync(context);
    }

    private static async Task<Guid[]> RegisterAccountsAsync(PostgresIntegrationTestContext context, int count)
    {
        var accounts = new List<Guid>();
        for (var index = 0; index < count; index++)
        {
            var registration = await context.AccountService.RegisterAsync(
                new RegisterAccountRequest($"named{index}@example.com", $"named_{index}", "TestPass123!"),
                CancellationToken.None);
            Assert.True(registration.Succeeded, registration.Error?.Message);
            accounts.Add(registration.Value!.AccountId);
        }

        return [.. accounts];
    }

    // Every character has one entry with the same account and name, and starting items.
    private static async Task AssertBothSidesAgreeAsync(PostgresIntegrationTestContext context)
    {
        Assert.Equal(0, await context.ExecuteScalarIntAsync(
            """
            select count(*)
            from account_characters entry
            full join characters character on character.id = entry.id
            left join character_item_states item_state on item_state.character_id = character.id
            where entry.id is null
               or character.id is null
               or item_state.character_id is null
               or (entry.account_id, entry.name, entry.normalized_name)
                   is distinct from (character.account_id, character.name, character.normalized_name);
            """));
    }

    private sealed class StoppingGroupCharacters(IGroupCharacters inner) : IGroupCharacters
    {
        public NewCharacterLook ResolveLook(string? bodyModel, IReadOnlyList<CharacterAppearanceChoice>? choices)
        {
            return inner.ResolveLook(bodyModel, choices);
        }

        public async Task<CharacterPreview> CreateAsync(
            PostgresTransactionScope scope,
            NewCharacter character,
            CancellationToken cancellationToken)
        {
            await inner.CreateAsync(scope, character, cancellationToken);
            throw new OperationCanceledException("The process stops here.");
        }

        public Task<IReadOnlyDictionary<Guid, CharacterPreview>> ReadPreviewsAsync(
            IReadOnlyCollection<Guid> characterIds,
            CancellationToken cancellationToken)
        {
            return inner.ReadPreviewsAsync(characterIds, cancellationToken);
        }
    }
}
