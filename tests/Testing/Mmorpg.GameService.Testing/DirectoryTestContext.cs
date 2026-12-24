using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mmorpg.DirectoryService;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Testing;

// DirectoryService's own graph on its own schema, with the Shard Groups that the test gives it and
// without its background services.
internal sealed class DirectoryTestContext : PostgresTestContext
{
    private DirectoryTestContext(
        PostgresTestDatabaseLease lease,
        string connectionString,
        IReadOnlyList<ShardGroup> groups)
        : base(lease, connectionString, (services, dataSource) =>
        {
            var settings = DirectoryTestService.Settings(connectionString);
            foreach (var group in groups)
            {
                DirectoryTestService.AddShardGroup(settings, group.Id, "http://127.0.0.1:1");
            }

            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
            services.AddLogging();
            services.AddDirectoryService(DirectoryTestService.Load(settings));
            services.Replace(ServiceDescriptor.Singleton(dataSource));
            services.Replace(ServiceDescriptor.Singleton(new ShardGroups(groups)));
            services.RemoveServerBackgroundServices();
        })
    {
    }

    public static async Task<DirectoryTestContext> CreateAsync(
        IReadOnlyList<ShardGroup> groups,
        bool withOneConnection = false)
    {
        var lease = await PostgresTestDatabase.LeaseAsync(DirectoryTestService.Migrated);
        try
        {
            return new DirectoryTestContext(
                lease,
                withOneConnection ? OneConnectionTo(lease.ConnectionString) : lease.ConnectionString,
                groups);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }
}
