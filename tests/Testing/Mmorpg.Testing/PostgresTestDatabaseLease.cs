namespace Mmorpg.Testing;

// One test's own database. Disposing the lease lets a later test of the same run reuse the
// database name; the database itself stays until that reuse, so a failed test's state can
// still be inspected.
public sealed class PostgresTestDatabaseLease : IAsyncDisposable
{
    private readonly Action release;
    private readonly Func<Task> save;
    private readonly Func<Task> restore;
    private int released;

    internal PostgresTestDatabaseLease(
        string connectionString,
        Action release,
        Func<Task> save,
        Func<Task> restore)
    {
        ConnectionString = connectionString;
        this.release = release;
        this.save = save;
        this.restore = restore;
    }

    // The full connection string, including the password.
    public string ConnectionString { get; }

    // Copies the database as it is now, in place of an earlier copy. Nothing may be connected to it.
    public Task SaveAsync() => save();

    // Puts the database back to its copy, as a restored backup does. Every connection ends.
    public Task RestoreAsync() => restore();

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref released, 1) == 0)
        {
            release();
        }

        return ValueTask.CompletedTask;
    }
}
