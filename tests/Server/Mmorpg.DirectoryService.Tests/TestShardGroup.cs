using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.DirectoryService.Tests;

// The first Shard Group behind a real socket, on a database with only the tables of a group. It
// calls the DirectoryService that the test starts afterwards.
internal sealed class TestShardGroup : IAsyncDisposable
{
    public const string ShardId = "first-shard-1";

    private readonly HttpClient toDirectory;
    private readonly SplitServiceHost host;
    private bool isStopped;

    private TestShardGroup(HttpClient toDirectory, PostgresIntegrationTestContext context, SplitServiceHost host)
    {
        this.toDirectory = toDirectory;
        this.host = host;
        Context = context;
    }

    public PostgresIntegrationTestContext Context { get; }

    // What makes DirectoryService call this group.
    public Dictionary<string, string?> DirectorySettings => new()
    {
        [$"ShardGroups:{ShardGroups.First}:ServiceAddresses"] = host.Address.ToString()
    };

    public static async Task<TestShardGroup> StartAsync()
    {
        var http = new HttpClient();
        var client = new DirectoryClient(
            new ServiceCaller(
                http,
                ShardGroups.First,
                SplitServiceHost.SecretOf(ShardGroups.First),
                DirectoryClient.Unavailable,
                NullLogger<ServiceCaller>.Instance),
            ShardGroups.First);
        PostgresIntegrationTestContext? context = null;
        try
        {
            context = await PostgresIntegrationTestContext.CreateAsync(
                SplitGameService.GroupTemplate,
                configuration => configuration,
                services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IAccountDirectory>(client));
                    services.Replace(ServiceDescriptor.Singleton<IDirectoryNotes>(client));
                    services.Replace(ServiceDescriptor.Singleton<IDirectoryPlays>(client));
                    services.Replace(ServiceDescriptor.Singleton<IDirectoryShards>(client));
                    services.Replace(ServiceDescriptor.Singleton<IAccountLogins>(client));
                });
            await context.AddShardAsync(ShardId);
            return new TestShardGroup(
                http, context, await SplitServiceHost.StartGroupAsync(ShardGroups.First, context.Services));
        }
        catch
        {
            http.Dispose();
            if (context is not null)
            {
                await context.DisposeAsync();
            }

            throw;
        }
    }

    // The first report tells the directory which Shards the group has.
    public async Task ReportToAsync(DirectoryTestService directory)
    {
        toDirectory.BaseAddress = directory.Address;
        await Context.HeartbeatShardAsync(ShardId);
        await Context.ReportShardsAsync();
    }

    // The process ends and its port with it.
    public async Task StopAsync()
    {
        if (!isStopped)
        {
            isStopped = true;
            await host.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        toDirectory.Dispose();
        await Context.DisposeAsync();
    }
}
