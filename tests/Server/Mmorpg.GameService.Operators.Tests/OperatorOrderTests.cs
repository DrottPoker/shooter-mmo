using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Operators.Transactions;
using Mmorpg.GameService.Operators.Transactions.Handlers;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Operators.Tests;

// An order changes a character once. The system carries it out while the character is outside the
// World, and otherwise the worker that simulates the character does, after a heartbeat named it.
public sealed class OperatorOrderTests
{
    private const string Ore = "fixture.ore";
    private const string Arrow = "fixture.arrow";

    [Fact]
    public async Task TheModuleRegistersOneCommandThatMayRunAgain()
    {
        await using var composition = new OfflineItemComposition();

        var registration = Assert.Single(composition.RegistrationsOf(typeof(OperatorsModule).Assembly));

        Assert.Equal(OperatorCommandSource.OperationKind, registration.OperationKind);
        Assert.True(registration.RetriedSystemOperation);
        Assert.True(registration.OperationallySignificant);
    }

    [PostgresIntegrationFact]
    public async Task EveryKindReachesACharacterOutsideTheWorldAtOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var orders = new Orders(context, await new ItemScenarioWorld(context).RegisterAsync("ordered_hero"));

        Assert.All(
            new[]
            {
                await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500),
                await orders.PlaceAsync(OperatorOrderKinds.TakeGold, 200),
                await orders.PlaceAsync(OperatorOrderKinds.SetLevel, 7),
                await orders.PlaceAsync(OperatorOrderKinds.GrantExperience, 1),
                await orders.PlaceAsync(OperatorOrderKinds.GrantItem, 120, Arrow)
            },
            order => Assert.Equal((OperatorOrderStatuses.Done, null), (order.Status, order.Failure)));

        var character = await orders.ReadAsync();
        Assert.Equal((false, 300L, 7, 1L), (character.InWorld, character.Gold, character.Level, character.Experience));
        Assert.Equal(120, character.Items.Where(item => item.DefinitionId == Arrow).Sum(item => item.Quantity));
        Assert.Equal([-200L, 500L], character.GoldChanges.Take(2).Select(change => change.Delta));
        Assert.All(character.GoldChanges.Take(2), change => Assert.Equal(
            (CurrencySourceKinds.AdminGrant, OperatorOrderCommandHandler.CurrencySourceId), (change.SourceKind, change.SourceId)));
        Assert.Equal(5, character.Orders.Count);
        await EconomyAudit.AssertCleanAsync(context);
    }

    // The panel sends an order again when it got no answer.
    [PostgresIntegrationFact]
    public async Task AnOrderThatIsSentAgainIsCarriedOutOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var orders = new Orders(context, await new ItemScenarioWorld(context).RegisterAsync("repeated_hero"));
        var id = Guid.NewGuid();

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500, id: id)));
        var later = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500, id: id);

        Assert.All(answers, order => Assert.Equal(id, order.Id));
        Assert.Equal(OperatorOrderStatuses.Done, later.Status);
        Assert.Equal(500, (await orders.ReadAsync()).Gold);
        Assert.Equal("operation_conflict", (await orders.TryPlaceAsync(OperatorOrderKinds.GrantGold, 501, id: id)).Error!.Code);
        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AnOrderThatNobodyCanCarryOutFailsWithTheReasonAndChangesNothing()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var orders = new Orders(context, await new ItemScenarioWorld(context).RegisterAsync("refused_hero"));
        var before = await orders.ReadAsync();

        foreach (var (kind, amount, item) in new (string, long, string?)[]
        {
            (OperatorOrderKinds.TakeGold, 1, null),
            (OperatorOrderKinds.GrantItem, 1, "fixture.letter"),
            (OperatorOrderKinds.GrantItem, 1, "fixture.unknown"),
            (OperatorOrderKinds.GrantItem, 10_000, Ore)
        })
        {
            var order = await orders.PlaceAsync(kind, amount, item);

            Assert.Equal((kind, item, OperatorOrderStatuses.Failed), (kind, item, order.Status));
            Assert.False(string.IsNullOrWhiteSpace(order.Failure));
        }

        var after = await orders.ReadAsync();
        Assert.Equal(before.Gold, after.Gold);
        Assert.Equal(before.Items, after.Items);
        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AnInvalidOrderIsNotStored()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var orders = new Orders(context, await new ItemScenarioWorld(context).RegisterAsync("invalid_hero"));

        foreach (var (kind, amount, item, reason) in new (string, long, string?, string)[]
        {
            ("grant_wings", 1, null, "reason"),
            (OperatorOrderKinds.GrantGold, 0, null, "reason"),
            (OperatorOrderKinds.GrantGold, long.MaxValue, null, "reason"),
            (OperatorOrderKinds.GrantGold, 1, Ore, "reason"),
            (OperatorOrderKinds.GrantGold, 1, null, " "),
            (OperatorOrderKinds.GrantGold, 1, null, new string('r', 201)),
            (OperatorOrderKinds.SetLevel, 1_000_000, null, "reason"),
            (OperatorOrderKinds.GrantItem, 1, null, "reason"),
            (OperatorOrderKinds.GrantItem, 10_001, Ore, "reason")
        })
        {
            var refused = await orders.TryPlaceAsync(kind, amount, item, reason: reason);

            Assert.Equal((kind, amount, OperatorOrderErrorCodes.OrderInvalid), (kind, amount, refused.Error?.Code));
        }

        Assert.Empty((await orders.ReadAsync()).Orders);
    }

    [PostgresIntegrationFact]
    public async Task ACharacterThatDoesNotLiveHereTakesNoOrder()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();

        var refused = await context.Services.GetRequiredService<OperatorOrderService>().OrderAsync(
            Guid.NewGuid(), new OperatorOrderRequest(Guid.NewGuid(), OperatorOrderKinds.GrantGold, 1, null, "reason"), Token);

        Assert.Equal("character_not_found", refused.Error!.Code);
    }

    // Only the worker may change a character in the World, so the order waits for its heartbeat.
    [PostgresIntegrationFact]
    public async Task TheWorkerCarriesOutTheOrdersOfACharacterInTheWorld()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("playing_hero");
        var orders = new Orders(context, player);
        var session = await world.JoinAsync(player);
        Assert.Empty((await context.HeartbeatWorkerAsync()).CharacterOrders);

        var gold = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500);
        var level = await orders.PlaceAsync(OperatorOrderKinds.SetLevel, 7);
        await orders.SweepAsync();

        Assert.Equal((OperatorOrderStatuses.Open, OperatorOrderStatuses.Open), (gold.Status, level.Status));
        Assert.Equal((true, 0L), ((await orders.ReadAsync()).InWorld, (await orders.ReadAsync()).Gold));
        var named = (await context.HeartbeatWorkerAsync()).CharacterOrders;
        Assert.Equal([gold.Id, level.Id], named.Select(order => order.OrderId));
        Assert.All(named, order => Assert.Equal(session.SimulationSessionId, order.SimulationSessionId));

        var paid = await orders.CarryOutAsync(session, gold.Id);
        Assert.True(paid.Succeeded, paid.Error?.Message);
        Assert.Equal(500, Assert.Single(paid.Value!.CharacterRevisions).Currency);

        // The worker asks again when it lost the answer, and gets the same one.
        var again = await orders.CarryOutAsync(session, gold.Id);
        Assert.True(again.Succeeded, again.Error?.Message);
        Assert.Equal(paid.Value.OperationId, again.Value!.OperationId);
        var raised = await orders.CarryOutAsync(session, level.Id);
        Assert.Equal(7, raised.Value!.Sections!["progression"].GetProperty("level").GetInt32());

        // A level that changed since the first answer never goes back to the old one.
        var lowered = await orders.PlaceAsync(OperatorOrderKinds.SetLevel, 3);
        Assert.True((await orders.CarryOutAsync(session, lowered.Id)).Succeeded);
        var replayed = (await orders.CarryOutAsync(session, level.Id)).Value!.Sections!["progression"];
        Assert.Equal((3, 0), (replayed.GetProperty("level").GetInt32(), replayed.GetProperty("levelsGained").GetInt32()));

        Assert.Empty((await context.HeartbeatWorkerAsync()).CharacterOrders);
        var character = await orders.ReadAsync();
        Assert.Equal((500L, 3), (character.Gold, character.Level));
        Assert.All(character.Orders, order => Assert.Equal(OperatorOrderStatuses.Done, order.Status));
        await EconomyAudit.AssertCleanAsync(context);
    }

    // The worker leaves the orders of a character without a connection open.
    [PostgresIntegrationFact]
    public async Task ManyOpenOrdersOfOneCharacterDoNotKeepAnotherOneOutOfTheHeartbeat()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var lingering = await world.RegisterAsync("lingering_hero");
        var lingeringSession = await world.JoinAsync(lingering);
        await world.ExecuteSqlAsync(
            """
            insert into operator_orders (id, character_id, kind, amount, reason, created_at)
            select gen_random_uuid(), @Lingering, 'grant_gold', number, 'lingers', now() - interval '1 hour' + number * interval '1 second'
            from generate_series(1, @Batch) number;
            """,
            new { Lingering = lingering.Character.Id, Batch = OperatorOrders.MaximumBatch });
        var player = await world.RegisterAsync("connected_hero");
        var session = await world.JoinAsync(player);
        var orders = new Orders(context, player);
        var first = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 5);
        var second = await orders.PlaceAsync(OperatorOrderKinds.TakeGold, 5);

        var named = (await context.HeartbeatWorkerAsync()).CharacterOrders;

        Assert.Equal(OperatorOrders.MaximumBatch, named.Length);
        Assert.Equal(
            [first.Id, second.Id],
            named.Where(order => order.SimulationSessionId == session.SimulationSessionId).Select(order => order.OrderId));
        await using var connection = await context.DataSource.OpenConnectionAsync(Token);
        var oldest = await connection.QueryAsync<Guid>(
            "select id from operator_orders where character_id = @Id order by created_at limit @Limit;",
            new { lingering.Character.Id, Limit = OperatorOrders.MaximumBatch - 2 });
        Assert.Equal(
            oldest,
            named.Where(order => order.SimulationSessionId == lingeringSession.SimulationSessionId).Select(order => order.OrderId));
    }

    // The sweep and the worker may try the same order when a character is just leaving.
    [PostgresIntegrationFact]
    public async Task TheSystemAndTheWorkerTogetherCarryOutAnOrderOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("contested_hero");
        var orders = new Orders(context, player);
        var session = await world.JoinAsync(player);
        var placed = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500);

        await Task.WhenAll(
            orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500, id: placed.Id),
            orders.CarryOutAsync(session, placed.Id),
            orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500, id: placed.Id),
            orders.CarryOutAsync(session, placed.Id));
        Assert.True((await orders.CarryOutAsync(session, placed.Id)).Succeeded);

        Assert.Equal(500, (await orders.ReadAsync()).Gold);
        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AnOrderThatBreaksDoesNotHoldUpTheOnesBehindIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var broken = await world.RegisterAsync("broken_hero");
        var orders = new Orders(context, await world.RegisterAsync("waiting_hero"));
        await world.ExecuteSqlAsync(
            """
            create function break_orders() returns trigger language plpgsql as
                $$ begin raise exception 'broken'; end; $$;
            create trigger break_orders before insert on character_currency_ledger
                for each row when (new.delta = 13) execute function break_orders();
            insert into operator_orders (id, character_id, kind, amount, reason, created_at)
            select gen_random_uuid(), @Broken, 'grant_gold', 13, 'breaks', now() - interval '1 hour'
            from generate_series(1, @Batch)
            union all
            select gen_random_uuid(), (select id from characters where id <> @Broken), 'grant_gold', 5, 'waits', now();
            """,
            new { Broken = broken.Character.Id, Batch = OperatorOrders.MaximumBatch });

        await orders.SweepAsync();

        var character = await orders.ReadAsync();
        Assert.Equal((5L, OperatorOrderStatuses.Done), (character.Gold, Assert.Single(character.Orders).Status));
    }

    [PostgresIntegrationFact]
    public async Task ExperienceAtTheHighestLevelFails()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var orders = new Orders(context, await new ItemScenarioWorld(context).RegisterAsync("finished_hero"));
        await orders.PlaceAsync(
            OperatorOrderKinds.SetLevel, context.Services.GetRequiredService<ICharacterProgression>().MaximumLevel);

        var order = await orders.PlaceAsync(OperatorOrderKinds.GrantExperience, 100);

        Assert.Equal((OperatorOrderStatuses.Failed, "The character has the highest level."), (order.Status, order.Failure));
    }

    // A worker that has no right to the character leaves the order open for the one that has.
    [PostgresIntegrationFact]
    public async Task AnotherSessionOrWorkerCannotCarryOutTheOrder()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("guarded_hero");
        var orders = new Orders(context, player);
        var session = await world.JoinAsync(player);
        var order = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500);

        Assert.False((await orders.CarryOutAsync(session with { SimulationSessionToken = "another-token" }, order.Id)).Succeeded);
        Assert.False((await orders.CarryOutAsync(session with { WorkerRuntimeId = "another-runtime" }, order.Id)).Succeeded);
        Assert.Equal(
            ItemTransactionErrorCodes.WrongSimulationWorker,
            (await orders.CarryOutAsync(session, order.Id, authenticatedWorkerId: "another-worker")).Error!.Code);
        Assert.Equal("operator_order_not_found", (await orders.CarryOutAsync(session, Guid.NewGuid())).Error!.Code);

        var character = await orders.ReadAsync();
        Assert.Equal((0L, OperatorOrderStatuses.Open), (character.Gold, Assert.Single(character.Orders).Status));
        Assert.True((await orders.CarryOutAsync(session, order.Id)).Succeeded);
    }

    [PostgresIntegrationFact]
    public async Task TheSweepCarriesOutWhatACharacterThatLeftTheWorldStillHadOpen()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("leaving_hero");
        var orders = new Orders(context, player);
        var session = await world.JoinAsync(player);
        await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500);
        var cancelled = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 7);
        Assert.Equal(OperatorOrderStatuses.Cancelled, (await orders.CancelAsync(cancelled.Id)).Value!.Status);
        Assert.Equal(OperatorOrderStatuses.Cancelled, (await orders.CancelAsync(cancelled.Id)).Value!.Status);
        Assert.Equal(OperatorOrderErrorCodes.OrderEnded, (await orders.CarryOutAsync(session, cancelled.Id)).Error!.Code);

        var release = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            ItemScenarioWorld.WorkerId,
            new SimulationSessionReleaseRequest(ItemScenarioWorld.WorkerRuntimeId, session.SimulationSessionToken),
            Token);
        Assert.True(release.Succeeded, release.Error?.Message);
        await orders.SweepAsync();
        await orders.SweepAsync();

        var character = await orders.ReadAsync();
        Assert.Equal((false, 500L), (character.InWorld, character.Gold));
        Assert.Equal(
            [OperatorOrderStatuses.Cancelled, OperatorOrderStatuses.Done],
            character.Orders.Select(order => order.Status).Order(StringComparer.Ordinal));
        Assert.Equal(
            OperatorOrderErrorCodes.OrderEnded,
            (await orders.CancelAsync(character.Orders.Single(order => order.Status == OperatorOrderStatuses.Done).Id)).Error!.Code);
        Assert.Equal("operator_order_not_found", (await orders.CancelAsync(Guid.NewGuid())).Error!.Code);
        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ALaterOrderWaitsForTheEarlierOnesOfTheCharacter()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("patient_hero");
        var orders = new Orders(context, player);
        var session = await world.JoinAsync(player);
        var cancelled = await orders.PlaceAsync(OperatorOrderKinds.GrantGold, 500);
        var older = await orders.PlaceAsync(OperatorOrderKinds.SetLevel, 7);
        Assert.Equal(OperatorOrderErrorCodes.OrderWaits, (await orders.CarryOutAsync(session, older.Id)).Error!.Code);
        await orders.CancelAsync(cancelled.Id);
        var release = await context.SimulationSessionService.ReleaseAsync(
            session.SimulationSessionId,
            ItemScenarioWorld.WorkerId,
            new SimulationSessionReleaseRequest(ItemScenarioWorld.WorkerRuntimeId, session.SimulationSessionToken),
            Token);
        Assert.True(release.Succeeded, release.Error?.Message);

        var newer = await orders.PlaceAsync(OperatorOrderKinds.SetLevel, 3);

        Assert.Equal(OperatorOrderStatuses.Open, newer.Status);
        await orders.SweepAsync();
        var character = await orders.ReadAsync();
        Assert.Equal(3, character.Level);
        Assert.DoesNotContain(character.Orders, order => order.Status == OperatorOrderStatuses.Open);
    }

    // An order that was stored before the character went away fails, so it never waits for ever.
    [PostgresIntegrationFact]
    public async Task TheOpenOrderOfADeletedCharacterFails()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("deleted_hero");
        var orders = new Orders(context, player);
        await world.ExecuteSqlAsync(
            """
            insert into operator_orders (id, character_id, kind, amount, reason)
            values (gen_random_uuid(), @Id, 'grant_gold', 5, 'left open');
            update characters set deleted_at = now() where id = @Id;
            """,
            new { player.Character.Id });

        await orders.SweepAsync();

        await using var connection = await context.DataSource.OpenConnectionAsync(Token);
        Assert.Equal(
            OperatorOrderStatuses.Failed,
            await connection.ExecuteScalarAsync<string>("select status from operator_orders;"));
    }

    [PostgresIntegrationFact]
    public async Task TheCatalogNamesTheLimitsAndTheItems()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();

        var catalog = await context.Services.GetRequiredService<OperatorCharacters>().ReadCatalogAsync(Token);

        Assert.True(catalog.MaximumLevel > 1);
        Assert.Equal(CurrencyRules.MaximumBalance, catalog.MaximumGold);
        Assert.Contains(catalog.Items, item => item == new ItemDefinitionSummary(Ore, "material", 100, true));
        Assert.Contains(catalog.Items, item => item.DefinitionId == "fixture.letter" && !item.IsGrantable);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Orders(PostgresIntegrationTestContext context, IntegrationPlayer player)
    {
        private readonly OperatorOrderService service = context.Services.GetRequiredService<OperatorOrderService>();

        public async Task<OperatorOrder> PlaceAsync(string kind, long amount, string? item = null, Guid? id = null)
        {
            var result = await TryPlaceAsync(kind, amount, item, id);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<ServiceResult<OperatorOrder>> TryPlaceAsync(
            string kind, long amount, string? item = null, Guid? id = null, string reason = "a test")
        {
            return service.OrderAsync(
                player.Character.Id, new OperatorOrderRequest(id ?? Guid.NewGuid(), kind, amount, item, reason), Token);
        }

        public Task<ServiceResult<OperatorOrder>> CancelAsync(Guid id)
        {
            return service.CancelAsync(id, Token);
        }

        public Task<ServiceResult<SimulationItemOperationResponse>> CarryOutAsync(
            ConsumedSimulationJoinTicketResponse session, Guid orderId, string? authenticatedWorkerId = null)
        {
            return service.CarryOutLiveAsync(
                authenticatedWorkerId ?? session.WorkerId,
                session.SimulationSessionId,
                orderId,
                new SimulationOperatorOrderRequest(
                    session.AccountId, session.CharacterId, session.WorkerId, session.WorkerRuntimeId,
                    session.ShardId, session.SimulationSessionToken),
                Token);
        }

        public async Task<OperatorCharacter> ReadAsync()
        {
            var character = await context.Services.GetRequiredService<OperatorCharacters>().ReadAsync(player.Character.Id, Token);
            Assert.NotNull(character);
            return character;
        }

        public Task SweepAsync()
        {
            return ActivatorUtilities.CreateInstance<OperatorOrderHostedService>(context.Services).SweepAsync(Token);
        }
    }
}
