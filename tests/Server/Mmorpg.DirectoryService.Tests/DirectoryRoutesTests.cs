using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Retention;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.DirectoryService.Tests;

public sealed class DirectoryRoutesTests
{
    // The routes of players, SocialService, and operators, and what answers for the process itself.
    private static readonly string[] PublicRoutes =
    [
        "DELETE /api/accounts/sessions/{sessionId:guid}",
        "GET /",
        "GET /api/accounts/me",
        "GET /api/accounts/session",
        "GET /api/character-appearance",
        "GET /api/characters/",
        "GET /api/content",
        "GET /api/shards",
        "GET /health/live",
        "GET /health/ready",
        "GET /internal/operator/players/",
        "GET /internal/operator/players/totals",
        "GET /internal/operator/players/{accountId:guid}",
        "POST /api/accounts/login",
        "POST /api/accounts/logout",
        "POST /api/accounts/register",
        "POST /api/characters/",
        "POST /api/shards/{shardId}/join",
        "POST /api/social/tickets",
        "POST /internal/operator/players/{accountId:guid}/ban",
        "POST /internal/operator/players/{accountId:guid}/kick",
        "POST /internal/operator/players/{accountId:guid}/mute",
        "POST /internal/operator/players/{accountId:guid}/unban",
        "POST /internal/operator/players/{accountId:guid}/unmute",
        "POST /internal/social/changes",
        "POST /internal/social/consume",
        "POST /internal/social/filters",
        "POST /internal/social/lookup",
        "POST /internal/social/sessions"
    ];

    [Fact]
    public async Task TheServiceAnswersTheRoutesOfTheDirectoryAndTheCallsOfItsGroups()
    {
        await using var application = DirectoryTestService.Build(DirectoryTestService.Settings());
        var routes = application.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Concat(((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints))
            .OfType<RouteEndpoint>()
            .Distinct()
            .ToArray();
        var calls = typeof(DirectoryCalls).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => field.GetValue(null))
            .OfType<ServiceCall>()
            .Select(call => $"POST {call.Path}")
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(calls);
        Assert.Equal(PublicRoutes, NamesOf(route => !calls.Contains(NameOf(route))));
        Assert.Equal(calls.Order(StringComparer.Ordinal), NamesOf(route => calls.Contains(NameOf(route))));
        Assert.All(
            routes,
            route => Assert.Equal(
                calls.Contains(NameOf(route)),
                route.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(data => data.Policy == ShardGroupAuthentication.Policy)));

        string[] NamesOf(Func<RouteEndpoint, bool> choose) =>
            [.. routes.Where(choose).Select(NameOf).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public async Task EveryGroupIsReachedWithItsOwnAddress()
    {
        var settings = DirectoryTestService.Settings();
        settings["ServiceAuthentication:ShardGroups:group-2"] = "a-secret-that-only-this-test-knows-of";
        settings["ShardGroups:group-2:ServiceAddresses"] = "http://127.0.0.1:2;http://127.0.0.1:3";
        settings["ShardGroups:group-2:PublicAddress"] = "/groups/group-2";
        await using var application = DirectoryTestService.Build(settings);

        var groups = application.Services.GetRequiredService<ShardGroups>();

        Assert.Equal([(ShardGroups.First, "/groups/group-1"), ("group-2", "/groups/group-2")], groups.All.Select(group => (group.Id, group.PublicAddress)));
        Assert.All(groups.All, group => Assert.IsType<GroupClient>(group.Moves));
        Assert.Same(groups, application.Services.GetRequiredService<ShardGroupConnections>().Groups);
    }

    [Fact]
    public async Task TheConnectionsToTheGroupsEndWithTheHost()
    {
        var application = DirectoryTestService.Build(DirectoryTestService.Settings());
        var group = application.Services.GetRequiredService<ShardGroups>().All.Single();
        await application.DisposeAsync();

        var refused = await Assert.ThrowsAsync<ShardGroupUnavailableException>(
            () => group.Shards.ReadOnlineIdsAsync(TestContext.Current.CancellationToken));
        Assert.IsType<ObjectDisposedException>(refused.InnerException);
    }

    [Fact]
    public void TheServiceReportsWhatItsPartsMeasure()
    {
        var meters = DirectoryServiceTelemetry.MeterNames(DirectoryTestService.Load(DirectoryTestService.Settings()));

        Assert.Equal("directory-service", DirectoryServiceTelemetry.ServiceName);
        Assert.Contains(ServiceEndpointPool.MeterName, meters);
        Assert.Contains(ServiceTelemetry.NpgsqlInstrumentationName, meters);
        Assert.All(PlatformMeters.Names, name => Assert.Contains(name, meters));
        Assert.Contains(meters, name => name.StartsWith("Mmorpg.GameService.Accounts", StringComparison.Ordinal));
        Assert.Equal(meters.Distinct(StringComparer.Ordinal), meters);
    }

    [Fact]
    public void TheIdentityNamesTheServiceAndTheVersionOfTheCalls()
    {
        var identity = DirectoryServiceIdentity.Value;

        Assert.Equal(
            ("DirectoryService", "Mmorpg.DirectoryService", "src/Server/DirectoryService", ServiceCalls.Version),
            (identity.Name, identity.ProcessName, identity.ProjectPath, identity.ContractVersion));
        Assert.Equal(identity.ProcessName, typeof(DirectoryServiceIdentity).Assembly.GetName().Name);
    }

    // What the compiler put into the program, so nothing of a group or of the live game's host
    // comes along.
    [Fact]
    public void TheProgramIsMadeOfTheDirectoryAndPlatform()
    {
        var referenced = new SortedSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<Assembly>([typeof(DirectoryServiceIdentity).Assembly]);
        while (waiting.TryDequeue(out var next))
        {
            foreach (var name in next.GetReferencedAssemblies())
            {
                if (name.Name!.StartsWith("Mmorpg.GameService", StringComparison.Ordinal) && referenced.Add(name.Name))
                {
                    waiting.Enqueue(Assembly.Load(name));
                }
            }
        }

        Assert.Equal(
            [
                "Mmorpg.GameService.Accounts",
                "Mmorpg.GameService.Accounts.Calls",
                "Mmorpg.GameService.Accounts.Contracts",
                "Mmorpg.GameService.Platform"
            ],
            referenced);
    }

    private static string NameOf(RouteEndpoint route)
    {
        var method = route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single();
        return $"{method} /{route.RoutePattern.RawText!.TrimStart('/')}";
    }
}
