using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Items.Transactions;

// The identity of one item transaction: its connection and transaction, operation, and
// actor. Scope hands the same transaction to other modules' contracts. Neither Connection nor
// Scope is available while Writes holds a statement, so nothing reads or writes past it.
internal sealed class ItemTransactionSession(
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    Guid operationId,
    string operationKind,
    ItemTransactionActor actor)
{
    private readonly NpgsqlConnection connection = connection;

    private readonly PostgresTransactionScope scope = new(connection, transaction);

    public NpgsqlConnection Connection => AfterWrites(connection);

    public NpgsqlTransaction Transaction { get; } = transaction;

    public PostgresTransactionScope Scope => AfterWrites(scope);

    public PostgresBatch Writes { get; } = new(new PostgresTransactionScope(connection, transaction));

    public Guid OperationId { get; } = operationId;

    public string OperationKind { get; } = operationKind;

    public ItemTransactionActor Actor { get; } = actor;

    private T AfterWrites<T>(T value)
    {
        return Writes.Count == 0
            ? value
            : throw new InvalidOperationException(
                $"Item operation '{OperationKind}' must run its pending writes before another statement.");
    }
}
