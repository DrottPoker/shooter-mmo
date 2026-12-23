namespace Mmorpg.GameService.Platform.Database;

// What the running workers loaded at their start and this build has another version of, besides the
// catalogs that a seeder mirrors into the database.
public interface IRunningCatalogCheck
{
    // One line for each difference. It may run before the migrations, so it treats a missing table
    // as holding nothing.
    Task<IReadOnlyList<string>> FindDifferencesAsync(CancellationToken cancellationToken);
}
