using System.Diagnostics;
using Mmorpg.GameService.Testing;
using Npgsql;

namespace Mmorpg.GameService.Placement.Tests;

// An open transaction that holds one row, as a slow operation in flight does.
internal sealed class HeldRowLock : IAsyncDisposable
{
    private readonly NpgsqlConnection connection;
    private readonly NpgsqlTransaction transaction;

    private HeldRowLock(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        this.connection = connection;
        this.transaction = transaction;
    }

    // A transaction that holds what ExecuteAsync does in it.
    public static Task<HeldRowLock> BeginAsync(PostgresIntegrationTestContext context)
    {
        return TakeAsync(context, "select 1;");
    }

    // The session lock of a release in flight.
    public static Task<HeldRowLock> SessionAsync(PostgresIntegrationTestContext context, Guid simulationSessionId)
    {
        return TakeAsync(context, $"select 1 from character_simulation_sessions where id = '{simulationSessionId}' for no key update;");
    }

    // The note lock of a change for the session's worker in flight.
    public static Task<HeldRowLock> SessionNoteAsync(PostgresIntegrationTestContext context, Guid simulationSessionId)
    {
        return TakeAsync(context, $"select 1 from simulation_session_notes where simulation_session_id = '{simulationSessionId}' for update;");
    }

    // The worker lock of a registry heartbeat in flight.
    public static Task<HeldRowLock> WorkerAsync(PostgresIntegrationTestContext context, string workerId)
    {
        return TakeAsync(context, $"select 1 from simulation_workers where id = '{workerId}' for no key update;");
    }

    // The Shard lock of a worker that starts or stops.
    public static Task<HeldRowLock> ShardAsync(PostgresIntegrationTestContext context, string shardId)
    {
        return TakeAsync(context, $"select 1 from shards where id = '{shardId}' for no key update;");
    }

    // The character lock of a join in flight.
    public static Task<HeldRowLock> CharacterAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        return TakeAsync(context, $"select 1 from characters where id = '{characterId}' for update;");
    }

    // The account lock of a login or a logout in flight.
    public static Task<HeldRowLock> AccountAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return TakeAsync(context, $"select 1 from accounts where id = '{accountId}' for no key update;");
    }

    // The lock of a character's item state, which a ticket consume takes after its ticket.
    public static Task<HeldRowLock> ItemStateAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        return TakeAsync(context, $"select 1 from character_item_states where character_id = '{characterId}' for update;");
    }

    // Whether another transaction holds the session in any mode that an item operation waits for.
    public static async Task<bool> IsSessionHeldAsync(PostgresIntegrationTestContext context, Guid simulationSessionId)
    {
        return await IsHeldAsync(context, $"select 1 from character_simulation_sessions where id = '{simulationSessionId}' for update nowait;");
    }

    // Whether another transaction holds the character in any mode that a join waits for.
    public static async Task<bool> IsCharacterHeldAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        return await IsHeldAsync(context, $"select 1 from characters where id = '{characterId}' for update nowait;");
    }

    // Whether another transaction holds the account, as a login, a logout and a join do.
    public static async Task<bool> IsAccountHeldAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return await IsHeldAsync(context, $"select 1 from accounts where id = '{accountId}' for no key update nowait;");
    }

    // Whether another transaction holds the group's copy of the account, as a ticket consume does.
    public static async Task<bool> IsSimulationAccountHeldAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return await IsHeldAsync(
            context,
            $"select 1 from simulation_accounts where account_id = '{accountId}' for no key update nowait;");
    }

    // Whether another transaction holds an unused join ticket of the account, as its consume does.
    public static async Task<bool> IsTicketHeldAsync(PostgresIntegrationTestContext context, Guid accountId)
    {
        return await IsHeldAsync(
            context,
            $"select 1 from simulation_join_tickets where account_id = '{accountId}' and consumed_at is null for update nowait;");
    }

    // Whether a statement in the test's database waits for a lock.
    public static async Task<bool> IsWaitedForAsync(PostgresIntegrationTestContext context)
    {
        return await context.ExecuteScalarIntAsync(
            "select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock';") > 0;
    }

    // Waits until the statement under test got as far as the condition says.
    public static async Task ReachedAsync(Func<Task<bool>> condition)
    {
        var started = Stopwatch.GetTimestamp();
        while (!await condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20), "The expected progress never came.");
            await Task.Delay(20);
        }
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
    }

    public Task CommitAsync()
    {
        return transaction.CommitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }

    private static async Task<HeldRowLock> TakeAsync(PostgresIntegrationTestContext context, string sql)
    {
        var connection = await context.DataSource.OpenConnectionAsync();
        var transaction = await connection.BeginTransactionAsync();
        var held = new HeldRowLock(connection, transaction);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        Assert.Equal(1, await command.ExecuteScalarAsync());
        return held;
    }

    private static async Task<bool> IsHeldAsync(PostgresIntegrationTestContext context, string sql)
    {
        await using var command = context.DataSource.CreateCommand(sql);
        try
        {
            await command.ExecuteScalarAsync();
            return false;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return true;
        }
    }
}
