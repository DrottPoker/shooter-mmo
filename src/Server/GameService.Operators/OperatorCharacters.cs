using System.Data;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Quests.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Operators;

internal sealed record OperatorCatalog(
    string GroupId,
    int MaximumLevel,
    long MaximumExperience,
    long MaximumGold,
    int MaximumItemQuantity,
    IReadOnlyList<ItemDefinitionSummary> Items);

internal sealed record OperatorGoldChange(
    string SourceKind,
    string SourceId,
    long Delta,
    long BalanceAfter,
    DateTime CreatedAt);

internal sealed record OperatorCharacter(
    Guid CharacterId,
    string Name,
    bool InWorld,
    int Level,
    long Experience,
    long ExperienceToNextLevel,
    long Gold,
    IReadOnlyList<CharacterItemSummary> Items,
    IReadOnlyList<ActiveQuestState> ActiveQuests,
    int CompletedQuests,
    IReadOnlyList<OperatorGoldChange> GoldChanges,
    IReadOnlyList<OperatorOrder> Orders);

// A character of this Shard Group as an operator looks at it, from one snapshot.
internal sealed class OperatorCharacters(
    NpgsqlDataSource dataSource,
    OwnShardGroup group,
    IItemOverview items,
    ICharacterProgression progression,
    ICharacterQuestLog questLog)
{
    private const int LatestRows = 50;

    public async Task<OperatorCatalog> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return new OperatorCatalog(
            group.Id,
            progression.MaximumLevel,
            OperatorOrderService.MaximumExperience,
            CurrencyRules.MaximumBalance,
            OperatorOrderService.MaximumItemQuantity,
            await items.ListDefinitionsAsync(new PostgresTransactionScope(connection, transaction), cancellationToken));
    }

    public async Task<OperatorCharacter?> ReadAsync(Guid characterId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var character = await connection.QuerySingleOrDefaultAsync<CharacterRow>(new CommandDefinition(
            $"""
            select character.name as "Name",
                   {PlacementSql.HasActiveSimulationSession("character.id")} as "InWorld",
                   {CharactersSql.CurrencyOf("character.id")} as "Gold"
            from {CharactersSql.ActiveCharacters} character
            where character.id = @CharacterId;
            """,
            new { CharacterId = characterId },
            transaction,
            cancellationToken: cancellationToken));
        if (character is null
            || await progression.ReadAsync(scope, characterId, cancellationToken) is not { } level)
        {
            return null;
        }

        var goldChanges = await connection.QueryAsync<OperatorGoldChange>(new CommandDefinition(
            $"""
            select entry.source_kind as "SourceKind", entry.source_id as "SourceId", entry.delta as "Delta",
                   entry.balance_after as "BalanceAfter", entry.created_at as "CreatedAt"
            from {CharactersSql.CurrencyLedger} entry
            where entry.character_id = @CharacterId
            order by entry.id desc
            limit @LatestRows;
            """,
            new { CharacterId = characterId, LatestRows },
            transaction,
            cancellationToken: cancellationToken));
        var quests = await questLog.ReadAsync(scope, characterId, cancellationToken);
        return new OperatorCharacter(
            characterId,
            character.Name,
            character.InWorld,
            level.Level,
            level.Experience,
            level.ExperienceToNextLevel,
            character.Gold,
            await items.ListOwnedAsync(scope, characterId, cancellationToken),
            quests.ActiveQuests,
            quests.CompletedQuests.Count,
            goldChanges.AsList(),
            await OperatorOrders.ListLatestAsync(scope, characterId, LatestRows, cancellationToken));
    }

    public async Task<CharacterProgressionSnapshot?> ReadProgressionAsync(
        Guid characterId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return await progression.ReadAsync(
            new PostgresTransactionScope(connection, transaction), characterId, cancellationToken);
    }

    private sealed record CharacterRow(string Name, bool InWorld, long Gold);
}
