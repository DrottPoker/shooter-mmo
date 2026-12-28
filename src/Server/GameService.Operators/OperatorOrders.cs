using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Operators;

internal static class OperatorOrderKinds
{
    public const string GrantGold = "grant_gold";
    public const string TakeGold = "take_gold";
    public const string GrantExperience = "grant_experience";
    public const string SetLevel = "set_level";
    public const string GrantItem = "grant_item";
}

internal static class OperatorOrderStatuses
{
    public const string Open = "open";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
}

// Failure is a sentence for the operator.
internal sealed record OperatorOrder(
    Guid Id,
    Guid CharacterId,
    string Kind,
    long Amount,
    string? ItemDefinitionId,
    string Reason,
    string Status,
    string? Failure,
    DateTime CreatedAt,
    DateTime? EndedAt);

// The orders as rows. An open order ends once: carried out in the transaction that changes the
// character, or failed, or cancelled.
internal sealed class OperatorOrders(NpgsqlDataSource dataSource) : ISimulationCharacterOrders
{
    // The most orders that one heartbeat names or one sweep tries. The next one takes the rest.
    public const int MaximumBatch = 100;

    // The first order of every character comes before the second of any, and chance decides between
    // characters. So orders that stay open, such as those of a character without a connection, never
    // keep the others out of every batch, and those of one character still come in their order.
    private const string InTurn = """
        row_number() over (
            partition by pending.character_id order by pending.created_at, pending.id), random()
        """;

    private const string Columns = """
        id as "Id", character_id as "CharacterId", kind as "Kind", amount as "Amount",
               item_definition_id as "ItemDefinitionId", reason as "Reason", status as "Status",
               failure as "Failure", created_at as "CreatedAt", ended_at as "EndedAt"
        """;

    // Null when no such character lives here. An order that exists is returned as it is.
    public async Task<OperatorOrder?> AddAsync(OperatorOrder order, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            insert into operator_orders (id, character_id, kind, amount, item_definition_id, reason)
            select @Id, character.id, @Kind, @Amount, @ItemDefinitionId, @Reason
            from {CharactersSql.ActiveCharacters} character
            where character.id = @CharacterId
            on conflict (id) do nothing;
            """,
            order,
            cancellationToken: cancellationToken));
        return await FindAsync(connection, order.Id, cancellationToken);
    }

    public async Task<OperatorOrder?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await FindAsync(connection, id, cancellationToken);
    }

    public static async Task<IReadOnlyList<OperatorOrder>> ListLatestAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        int limit,
        CancellationToken cancellationToken)
    {
        return (await scope.Connection.QueryAsync<OperatorOrder>(new CommandDefinition(
            $"""
            select {Columns} from operator_orders
            where character_id = @CharacterId
            order by created_at desc, id
            limit @Limit;
            """,
            new { CharacterId = characterId, Limit = limit },
            scope.Transaction,
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<IReadOnlyList<SimulationCharacterOrder>> ListAsync(
        string workerId,
        long sessionLeaseEpoch,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<SimulationCharacterOrder>(new CommandDefinition(
            $"""
            select pending.id as "OrderId", playing.id as "SimulationSessionId"
            from operator_orders pending
            join {PlacementSql.SessionsOfWorker("@WorkerId", "@SessionLeaseEpoch")} playing
              on playing.character_id = pending.character_id
            where pending.status = '{OperatorOrderStatuses.Open}'
            order by {InTurn}
            limit {MaximumBatch};
            """,
            new { WorkerId = workerId, SessionLeaseEpoch = sessionLeaseEpoch },
            cancellationToken: cancellationToken))).AsList();
    }

    // Open orders of characters that are not in the World.
    public async Task<IReadOnlyList<OperatorOrder>> ListOpenOfflineAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OperatorOrder>(new CommandDefinition(
            $"""
            select {Columns} from operator_orders pending
            where status = '{OperatorOrderStatuses.Open}'
              and not {PlacementSql.HasActiveSimulationSession("pending.character_id")}
            order by {InTurn}
            limit {MaximumBatch};
            """,
            cancellationToken: cancellationToken))).AsList();
    }

    // Locks the order for the item transaction that carries it out. Null when it is not open.
    public static Task<OperatorOrder?> LockOpenAsync(
        PostgresTransactionScope scope,
        Guid id,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return scope.Connection.QuerySingleOrDefaultAsync<OperatorOrder?>(new CommandDefinition(
            $"""
            select {Columns} from operator_orders
            where id = @Id and character_id = @CharacterId and status = '{OperatorOrderStatuses.Open}'
            for update;
            """,
            new { Id = id, CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Whether the character has an open order from before this one, in the order that InTurn has.
    public static Task<bool> HasEarlierOpenAsync(
        PostgresTransactionScope scope,
        Guid id,
        CancellationToken cancellationToken)
    {
        return scope.Connection.QuerySingleAsync<bool>(new CommandDefinition(
            $"""
            select exists (
                select 1
                from operator_orders this
                join operator_orders earlier on earlier.character_id = this.character_id
                where this.id = @Id
                  and earlier.status = '{OperatorOrderStatuses.Open}'
                  and (earlier.created_at, earlier.id) < (this.created_at, this.id));
            """,
            new { Id = id },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    public static Task CompleteAsync(PostgresTransactionScope scope, Guid id, CancellationToken cancellationToken)
    {
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            EndSql,
            new { Id = id, Status = OperatorOrderStatuses.Done, Failure = (string?)null },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Changes nothing when the order ended before.
    public async Task<OperatorOrder?> EndAsync(
        Guid id,
        string status,
        string? failure,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            EndSql,
            new { Id = id, Status = status, Failure = failure },
            cancellationToken: cancellationToken));
        return await FindAsync(connection, id, cancellationToken);
    }

    private const string EndSql = $"""
        update operator_orders
        set status = @Status, failure = @Failure, ended_at = now()
        where id = @Id and status = '{OperatorOrderStatuses.Open}';
        """;

    private static Task<OperatorOrder?> FindAsync(
        NpgsqlConnection connection,
        Guid id,
        CancellationToken cancellationToken)
    {
        return connection.QuerySingleOrDefaultAsync<OperatorOrder?>(new CommandDefinition(
            $"select {Columns} from operator_orders where id = @Id;",
            new { Id = id },
            cancellationToken: cancellationToken));
    }
}
