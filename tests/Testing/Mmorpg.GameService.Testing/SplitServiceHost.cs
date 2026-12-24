using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Testing;

// One side of a split GameService behind a real socket: the routes, credentials and clients of the
// live game, with the services of the side's own context. The clients share a plain HttpClient, so
// nothing here repeats a call or chooses between processes, as ServiceEndpointHandler does.
internal sealed class SplitServiceHost : IAsyncDisposable
{
    private readonly WebApplication application;
    private readonly HttpClient client;

    private SplitServiceHost(WebApplication application)
    {
        this.application = application;
        client = new HttpClient
        {
            BaseAddress = new Uri(application.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };
    }

    public Uri Address => client.BaseAddress!;

    public static Task<SplitServiceHost> StartGroupAsync(string groupId, IServiceProvider services)
    {
        return StartAsync(
            services,
            [groupId],
            [typeof(IGroupPlays), typeof(IGroupNotes), typeof(IGroupCharacters), typeof(IGroupMoves), typeof(IGroupItems), typeof(IGroupShards)],
            endpoints => endpoints.MapGroupCalls());
    }

    public static Task<SplitServiceHost> StartDirectoryAsync(IReadOnlyCollection<string> groupIds, IServiceProvider services)
    {
        return StartAsync(
            services,
            groupIds,
            [typeof(IAccountDirectory), typeof(IAccountLogins), typeof(IDirectoryNotes), typeof(IDirectoryPlays), typeof(IDirectoryShards)],
            endpoints => endpoints.MapDirectoryCalls());
    }

    // What a call for the group carries, whichever side makes it.
    public static string SecretOf(string groupId)
    {
        return $"the-secret-of-{groupId}-in-the-split-tests";
    }

    // The directory's client of the group that this host is.
    public GroupClient CreateGroupClient(string groupId)
    {
        return new GroupClient(CreateCaller(groupId, GroupClient.Unavailable));
    }

    // The client that a group has of the directory that this host is.
    public DirectoryClient CreateDirectoryClient(string groupId)
    {
        return new DirectoryClient(CreateCaller(groupId, DirectoryClient.Unavailable), groupId);
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await application.DisposeAsync();
    }

    private static async Task<SplitServiceHost> StartAsync(
        IServiceProvider services,
        IReadOnlyCollection<string> groupIds,
        IReadOnlyCollection<Type> contracts,
        Action<IEndpointRouteBuilder> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddApiProblemDetails();
        builder.Services.AddShardGroupAuthentication(new ShardGroupSecrets(
            groupIds.Select(groupId => new KeyValuePair<string, string>(groupId, SecretOf(groupId)))));
        foreach (var contract in contracts)
        {
            // An instance, so this host never disposes what belongs to the context.
            builder.Services.AddSingleton(contract, services.GetRequiredService(contract));
        }

        var application = builder.Build();
        application.UseApiPipeline();
        application.UseAuthentication();
        application.UseAuthorization();
        map(application);
        await application.StartAsync();
        return new SplitServiceHost(application);
    }

    private ServiceCaller CreateCaller(string groupId, Func<CallFailure, Exception> unavailable)
    {
        return new ServiceCaller(client, groupId, SecretOf(groupId), unavailable, NullLogger<ServiceCaller>.Instance);
    }
}
