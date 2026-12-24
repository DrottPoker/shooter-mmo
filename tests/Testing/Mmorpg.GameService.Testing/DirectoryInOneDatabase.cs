using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Redis;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// Puts the directory into the process and the database of a Shard Group, so a gameplay test needs no
// second service. SplitGameService and the tests of two real services show what the boundary between
// them changes.
internal static class DirectoryInOneDatabase
{
    // The settings every integration test runs with. Redis acceleration stays disabled, so tests
    // never reach Redis.
    public static AccountsModuleOptions CreateOptions(RedisAccelerationOptions? acceleration = null)
    {
        return new AccountsModuleOptions(
            TimeSpan.FromDays(14),
            TimeSpan.FromDays(90),
            5,
            TimeSpan.FromSeconds(60),
            5,
            new RedisOptions("localhost:6379", TimeSpan.FromSeconds(2)))
        {
            RedisAcceleration = acceleration ?? RedisAccelerationOptions.Disabled
        };
    }

    // Takes the place of the clients of another process, in both directions.
    public static void Add(IServiceCollection services, GameServiceConfiguration configuration, AccountsModuleOptions options)
    {
        services.RemoveAll<IAccountDirectory>();
        services.RemoveAll<IDirectoryNotes>();
        services.RemoveAll<IDirectoryPlays>();
        services.RemoveAll<IDirectoryShards>();
        services.RemoveAll<IAccountLogins>();
        services.RemoveAll<DirectoryClient>();
        services.RemoveAll<ServiceConnection>();
        new AccountsModule(options).AddServices(services);
        services.AddSingleton(provider => new ShardGroups(
        [
            new ShardGroup(
                configuration.Placement.ShardGroupId,
                provider.GetRequiredService<IGroupNotes>(),
                provider.GetRequiredService<IGroupPlays>(),
                provider.GetRequiredService<IGroupCharacters>(),
                provider.GetRequiredService<IGroupMoves>(),
                provider.GetRequiredService<IGroupItems>(),
                provider.GetRequiredService<IGroupShards>())
        ]));
    }

    // The directory's tables next to those of the group, as its own migrations make them. The history
    // of the database is GameService's, so it does not name them.
    public static async Task AddTablesAsync(NpgsqlDataSource dataSource)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        if (await connection.ExecuteScalarAsync<bool>("select to_regclass('public.accounts') is not null;"))
        {
            return;
        }

        foreach (var migration in new AccountsModule(CreateOptions()).Migrations)
        {
            await connection.ExecuteAsync(migration.Sql);
        }
    }

    // GameService's history as the last release left it that had the directory's tables.
    public static ServiceSchema SchemaOfAnOldGame()
    {
        static bool IsShared(string id) => string.CompareOrdinal(id, GameDatabaseImport.LastSharedMigration) <= 0;
        return ServiceSchema.Create(
            GameServiceIdentity.Value,
            [.. GameServiceSchema.FrozenHistory.Where(IsShared)],
            GameServiceComposition.HostMigrations.Where(migration => IsShared(migration.Id)),
            GameServiceComposition.CreateModules(GameServiceTestComposition.CreateConfiguration("Host=127.0.0.1")));
    }
}
