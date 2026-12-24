using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Moves;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Accounts.Tests;

// The directory's entry of a character: its unique name, its home, and that a character whose
// creation was cut off gets its home anyway.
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

    // The process stops, or the group does not answer, between the creation and the first home.
    [PostgresIntegrationFact]
    public Task ACreationWhoseHomeNeverHeardOfItStillCreatesTheCharacter() => CheckCreationThatStopsAsync(hasArrived: false);

    [PostgresIntegrationFact]
    public Task ACreationWhoseHomeNeverAnsweredStillCreatesTheCharacter() => CheckCreationThatStopsAsync(hasArrived: true);

    private static async Task CheckCreationThatStopsAsync(bool hasArrived)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var account = Assert.Single(await RegisterAccountsAsync(context, 1));
        var stopping = StoppingService(context, hasArrived);

        var created = await stopping.CreateAsync(
            account,
            new CreateCharacterRequest("Halfway"),
            CancellationToken.None);

        Assert.True(created.Succeeded, created.Error?.Message);
        Assert.Equal(1, await WithoutHomeAsync(context));
        Assert.Equal(hasArrived ? 1 : 0, await context.ExecuteScalarIntAsync("select count(*) from characters;"));
        var listed = Assert.Single((await context.CharacterService.ListAsync(account, CancellationToken.None)).Value!);
        AssertSameCharacter(created.Value!, listed);

        // The move is left to its request for a while.
        var moves = context.Services.GetRequiredService<CharacterMoves>();
        Assert.Equal(0, await moves.ResumeAsync(CancellationToken.None));
        await context.ExecuteAsync("update character_moves set started_at = started_at - interval '11 seconds';");
        Assert.Equal(1, await moves.ResumeAsync(CancellationToken.None));
        Assert.Equal(0, await moves.ResumeAsync(CancellationToken.None));

        Assert.Equal(0, await WithoutHomeAsync(context));
        await AssertBothSidesAgreeAsync(context);
        AssertSameCharacter(
            listed,
            Assert.Single((await context.CharacterService.ListAsync(account, CancellationToken.None)).Value!));
        await EconomyAudit.AssertCleanAsync(context);
    }

    // The process stopped before it even began the move.
    [PostgresIntegrationFact]
    public async Task ACharacterThatNobodyMovedGetsItsHomeLater()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var account = Assert.Single(await RegisterAccountsAsync(context, 1));
        await StoppingService(context, hasArrived: false).CreateAsync(
            account,
            new CreateCharacterRequest("Forgotten"),
            CancellationToken.None);
        await context.ExecuteAsync(
            """
            delete from character_moves;
            update account_characters set created_at = created_at - interval '11 seconds';
            """);

        Assert.Equal(1, await context.Services.GetRequiredService<CharacterMoves>().ResumeAsync(CancellationToken.None));

        Assert.Equal(0, await WithoutHomeAsync(context));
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

    private static void AssertSameCharacter(CharacterResponse expected, CharacterResponse actual)
    {
        Assert.Equal(
            (expected.Id, expected.Name, expected.Currency, expected.BodyModel, expected.Level),
            (actual.Id, actual.Name, actual.Currency, actual.BodyModel, actual.Level));
        Assert.Equal(expected.Preview!.Choices, actual.Preview!.Choices);
        Assert.Equal(expected.Preview!.Equipment, actual.Preview!.Equipment);
    }

    private static Task<int> WithoutHomeAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from account_characters where home_number = 0;");
    }

    // The service of a process that stops at the first home of a character.
    private static CharacterService StoppingService(PostgresIntegrationTestContext context, bool hasArrived)
    {
        var only = Assert.Single(context.Services.GetRequiredService<ShardGroups>().All);
        var groups = new ShardGroups([only with { Moves = new StoppingGroupMoves(only.Moves, hasArrived) }]);
        return ActivatorUtilities.CreateInstance<CharacterService>(
            context.Services,
            groups,
            ActivatorUtilities.CreateInstance<CharacterMoves>(context.Services, groups));
    }

    private sealed class StoppingGroupMoves(IGroupMoves inner, bool hasArrived) : IGroupMoves
    {
        public async Task<ArrivalAnswer> UnpackAsync(CharacterArrival arrival, CancellationToken cancellationToken)
        {
            if (hasArrived)
            {
                await inner.UnpackAsync(arrival, cancellationToken);
            }

            throw new ShardGroupUnavailableException("The process stops here.");
        }

        public Task<PackageNeeds?> DescribeAsync(
            Guid characterId, long homeNumber, CancellationToken cancellationToken) =>
            inner.DescribeAsync(characterId, homeNumber, cancellationToken);

        public Task<ErrorResponse?> CheckAsync(PackageNeeds needs, CancellationToken cancellationToken) =>
            inner.CheckAsync(needs, cancellationToken);

        public Task<SealAnswer> SealAsync(SealOrder order, CancellationToken cancellationToken) =>
            inner.SealAsync(order, cancellationToken);

        public Task<SealAnswer> CancelAsync(SealOrder order, CancellationToken cancellationToken) =>
            inner.CancelAsync(order, cancellationToken);

        public Task ConfirmAsync(IReadOnlyCollection<Guid> moveIds, CancellationToken cancellationToken) =>
            inner.ConfirmAsync(moveIds, cancellationToken);

        public Task<IReadOnlyList<Guid>> ReadCharacterIdsAsync(
            Guid afterCharacterId, int maximum, CancellationToken cancellationToken) =>
            inner.ReadCharacterIdsAsync(afterCharacterId, maximum, cancellationToken);

        public Task<IReadOnlyList<CharacterEvidence>> FindEvidenceAsync(
            IReadOnlyCollection<Guid> characterIds, CancellationToken cancellationToken) =>
            inner.FindEvidenceAsync(characterIds, cancellationToken);

        public Task<ErrorResponse?> SetAsideAsync(SealOrder order, CancellationToken cancellationToken) =>
            inner.SetAsideAsync(order, cancellationToken);
    }
}
