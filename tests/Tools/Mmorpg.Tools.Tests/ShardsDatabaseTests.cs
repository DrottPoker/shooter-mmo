using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The seed of the game-service mode writes accounts, so it may only ever reach the disposable
// database of the load stack's DirectoryService.
public sealed class ShardsDatabaseTests
{
    [Theory]
    // Not a disposable name at all, such as the local stack's database.
    [InlineData("127.0.0.1", "shooter_mmo", "shooter_mmo")]
    // A name that the reader's guard accepts, but another database than the load stack's.
    [InlineData("127.0.0.1", "shooter_mmo_test", "shooter_mmo_test")]
    [InlineData("127.0.0.1", "another_stress_database", "another_stress_database")]
    // The right database without its confirmation.
    [InlineData("127.0.0.1", StressLoadPlan.DirectoryDatabase, "")]
    [InlineData("127.0.0.1", StressLoadPlan.DirectoryDatabase, "shooter_mmo_directory")]
    [InlineData("127.0.0.1", "shooter_mmo_directory", StressLoadPlan.DirectoryDatabase)]
    // The game's own disposable database, which has no accounts.
    [InlineData("127.0.0.1", StressLoadPlan.Database, StressLoadPlan.Database)]
    // The right name on another machine.
    [InlineData("database.example.com", StressLoadPlan.DirectoryDatabase, StressLoadPlan.DirectoryDatabase)]
    public void TheSeedRefusesEveryOtherDatabase(string host, string database, string confirmed)
    {
        Assert.Throws<StressGeneratorOptionException>(
            () => ShardsDatabase.Create(
                Connection("127.0.0.1", StressLoadPlan.Database),
                StressLoadPlan.Database,
                Connection(host, database),
                confirmed));
    }

    [Fact]
    public async Task TheSeedTakesTheDisposableDatabaseOfTheLoadStack()
    {
        // Creating it opens no connection.
        await using var database = ShardsDatabase.Create(
            Connection("127.0.0.1", StressLoadPlan.Database),
            StressLoadPlan.Database,
            Connection("127.0.0.1", StressLoadPlan.DirectoryDatabase),
            StressLoadPlan.DirectoryDatabase);
    }

    private static string Connection(string host, string database) =>
        $"Host={host};Database={database};Username=user;Password=unused";
}
