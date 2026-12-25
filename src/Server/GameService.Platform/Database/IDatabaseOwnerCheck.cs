namespace Mmorpg.GameService.Platform.Database;

// Refuses a database that belongs to somebody else, although it is one of this service. It runs
// before anything is applied, seeded or read, and also before the migrations, so it treats a missing
// table as saying nothing.
public interface IDatabaseOwnerCheck
{
    // Throws an InvalidOperationException that says whose database it is.
    Task EnsureOwnAsync(CancellationToken cancellationToken);
}
