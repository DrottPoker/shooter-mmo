using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.GameService.Quests.Transactions.Handlers;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using static Mmorpg.GameService.Quests.Tests.QuestScenario;

namespace Mmorpg.GameService.Quests.Tests;

// The Admin menu's currency tool credits the balance through the wallet on the quest route, with an
// admin_grant ledger row that names the Admin menu and the operation, and reports the new balance
// in the character revision that the worker and the client patch with.
public sealed class AdminCurrencyIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task TheToolCreditsTheBalanceWithAnAdminGrantLedgerRow()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var (player, session) = await JoinAsync(context, "gold_admin");
        var characterId = player.Character.Id;
        var before = await CurrencyAsync(context, characterId);

        var granted = await RouteAsync(context, session, "admin_grant_currency", null, null, currency: 250_000);

        Assert.True(granted.Succeeded, granted.Error?.Message);
        Assert.Equal(before + 250_000, Assert.Single(granted.Value!.CharacterRevisions).Currency);
        Assert.Equal(before + 250_000, await CurrencyAsync(context, characterId));
        Assert.Equal(
            (CurrencySourceKinds.AdminGrant, QuestCommandHandler.AdminCurrencySourceId, 250_000L, (Guid?)granted.Value.OperationId),
            await LastLedgerRowAsync(context, characterId));
        var audit = await AuditAsync(context, granted.Value.OperationId, "character_admin_currency_granted");
        Assert.Equal(250_000, audit.GetProperty("amount").GetInt64());
        Assert.Equal(before + 250_000, audit.GetProperty("currency").GetInt64());

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AReplayedGrantCreditsOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var (player, session) = await JoinAsync(context, "gold_twice");
        var characterId = player.Character.Id;
        var before = await CurrencyAsync(context, characterId);
        var operationId = Guid.NewGuid();

        var first = await RouteAsync(context, session, "admin_grant_currency", null, null, operationId: operationId, currency: 30);
        var replayed = await RouteAsync(context, session, "admin_grant_currency", null, null, operationId: operationId, currency: 30);

        Assert.True(first.Succeeded, first.Error?.Message);
        Assert.True(replayed.Succeeded, replayed.Error?.Message);
        Assert.Equal(
            Assert.Single(first.Value!.CharacterRevisions),
            Assert.Single(replayed.Value!.CharacterRevisions));
        Assert.Equal(before + 30, await CurrencyAsync(context, characterId));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AnIncompleteGrantOrOneBeyondTheBalanceIsRefused()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var (player, session) = await JoinAsync(context, "gold_refused");
        var characterId = player.Character.Id;
        var before = await CurrencyAsync(context, characterId);

        ServiceResult<SimulationItemOperationResponse>[] invalid =
        [
            await RouteAsync(context, session, "admin_grant_currency", null, null),
            await RouteAsync(context, session, "admin_grant_currency", null, null, currency: 0),
            await RouteAsync(context, session, "admin_grant_currency", null, null, currency: -5),
            await RouteAsync(context, session, "admin_grant_currency", null, null, currency: CurrencyRules.MaximumBalance + 1),
            await RouteAsync(context, session, "admin_grant_currency", Wolves, null, currency: 10)
        ];
        Assert.All(invalid, result => Assert.Equal(
            (400, ItemApiErrorCodes.SimulationOperationInvalid),
            (result.StatusCode, result.Error!.Code)));
        Assert.Equal(before, await CurrencyAsync(context, characterId));

        // The balance reaches its maximum, and a grant beyond it changes nothing.
        var filled = await RouteAsync(context, session, "admin_grant_currency", null, null, currency: CurrencyRules.MaximumBalance - before);
        var beyond = await RouteAsync(context, session, "admin_grant_currency", null, null, currency: 1);

        Assert.True(filled.Succeeded, filled.Error?.Message);
        Assert.Equal(
            (422, ItemTransactionErrorCodes.CurrencyLimitExceeded),
            (beyond.StatusCode, beyond.Error!.Code));
        Assert.Equal(CurrencyRules.MaximumBalance, await CurrencyAsync(context, characterId));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task OnlyADevelopmentGameServiceRunsTheTool()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var (player, session) = await JoinAsync(context, "gold_outsider");
        var before = await CurrencyAsync(context, player.Character.Id);
        await using var scope = context.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var release = new SimulationQuestMutationService(
            provider.GetRequiredService<IItemTransactions>(),
            provider.GetRequiredService<SimulationCharacterStates>(),
            provider.GetRequiredService<QuestsModuleOptions>() with { DevelopmentQuestTools = false },
            provider.GetRequiredService<IQuestDefinitions>(),
            provider.GetRequiredService<ICharacterProgression>());

        var grant = await release.ExecuteAsync(
            session.WorkerId,
            session.SimulationSessionId,
            new SimulationQuestOperationRequest(
                Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                "admin_grant_currency",
                null,
                QuestCatalogRevision: PostgresIntegrationTestContext.FixtureQuestCatalogRevision,
                Currency: 30),
            CancellationToken.None);

        Assert.Equal((403, QuestTransactionErrorCodes.DevelopmentToolsDisabled), (grant.StatusCode, grant.Error!.Code));
        Assert.Equal(before, await CurrencyAsync(context, player.Character.Id));

        await EconomyAudit.AssertCleanAsync(context);
    }

    private static async Task<(IntegrationPlayer Player, ConsumedSimulationJoinTicketResponse Session)> JoinAsync(
        PostgresIntegrationTestContext context,
        string name)
    {
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync(name);
        return (player, await world.JoinAsync(player));
    }

    private static async Task<long> CurrencyAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return await connection.QuerySingleAsync<long>(
            "select currency from characters where id = @CharacterId;",
            new { CharacterId = characterId });
    }

    private static async Task<(string SourceKind, string SourceId, long Delta, Guid? ItemOperationId)> LastLedgerRowAsync(
        PostgresIntegrationTestContext context,
        Guid characterId)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return await connection.QuerySingleAsync<(string, string, long, Guid?)>(
            """
            select source_kind, source_id, delta, item_operation_id
            from character_currency_ledger
            where character_id = @CharacterId
            order by id desc
            limit 1;
            """,
            new { CharacterId = characterId });
    }

    private static async Task<JsonElement> AuditAsync(
        PostgresIntegrationTestContext context,
        Guid operationId,
        string changeKind)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var json = await connection.QuerySingleAsync<string>(
            """
            select after_state::text
            from item_operation_changes
            where operation_id = @OperationId
              and change_kind = @ChangeKind;
            """,
            new { OperationId = operationId, ChangeKind = changeKind });
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}
