using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Accounts.Tests;

// The door that every request to the directory passes.
public sealed class ClosedDatabasesIntegrationTests
{
    // Requests with a cached login need no database, and a slow one must not make them queue here.
    [PostgresIntegrationFact]
    public async Task TheLastAnswerHoldsWhileTheDatabaseDoesNotAnswer()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var clock = new SkippingClock();
        var databases = new ClosedDatabases(context.DataSource, clock, NullLogger<ClosedDatabases>.Instance);
        Assert.False(await databases.IsAnyClosedAsync(CancellationToken.None));

        await using (var connection = await context.DataSource.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                lock table closed_databases in access exclusive mode;
                insert into closed_databases (name) values ('directory');
                """;
            await command.ExecuteNonQueryAsync();
            clock.Skip(TimeSpan.FromSeconds(2));

            // Two hundred requests wait for one read, together and only for a moment.
            var waiting = Enumerable
                .Range(0, 200)
                .Select(_ => databases.EnsureDirectoryOpenAsync(CancellationToken.None).AsTask());
            await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(5));

            // After that moment nobody waits any more.
            clock.Skip(TimeSpan.FromSeconds(2));
            Assert.True(databases.EnsureDirectoryOpenAsync(CancellationToken.None).IsCompletedSuccessfully);
            await transaction.CommitAsync();
        }

        await WaitUntilClosedAsync(databases);
        await Assert.ThrowsAsync<ServiceUnavailableException>(
            () => databases.EnsureDirectoryOpenAsync(CancellationToken.None).AsTask());
    }

    [PostgresIntegrationFact]
    public async Task AFailedReadChangesNothingAndIsRepeated()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var clock = new SkippingClock();
        var databases = new ClosedDatabases(context.DataSource, clock, NullLogger<ClosedDatabases>.Instance);
        await databases.CloseAsync([ClosedDatabases.Directory], CancellationToken.None);
        Assert.True(await databases.IsAnyClosedAsync(CancellationToken.None));

        await context.ExecuteAsync("alter table closed_databases rename to hidden;");
        clock.Skip(TimeSpan.FromSeconds(2));
        Assert.True(await databases.IsAnyClosedAsync(CancellationToken.None));

        // A process that never had an answer gives none.
        var other = new ClosedDatabases(context.DataSource, clock, NullLogger<ClosedDatabases>.Instance);
        await Assert.ThrowsAnyAsync<Exception>(() => other.IsAnyClosedAsync(CancellationToken.None).AsTask());

        await context.ExecuteAsync("alter table hidden rename to closed_databases; delete from closed_databases;");
        clock.Skip(TimeSpan.FromSeconds(2));
        Assert.False(await databases.IsAnyClosedAsync(CancellationToken.None));
        Assert.False(await other.IsAnyClosedAsync(CancellationToken.None));
    }

    private static async Task WaitUntilClosedAsync(ClosedDatabases databases)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await databases.IsAnyClosedAsync(patience.Token))
        {
            await Task.Delay(20, patience.Token);
        }
    }

    private sealed class SkippingClock : TimeProvider
    {
        private long skipped;

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref skipped);

        public void Skip(TimeSpan time)
        {
            Interlocked.Add(ref skipped, (long)(time.TotalSeconds * TimestampFrequency));
        }
    }
}
