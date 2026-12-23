using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Networking;
using Mmorpg.SimulationWorker.GameServiceApi;
using Npgsql;

namespace Mmorpg.Integration.Tests;

// Two whole GameService hosts, each with a pool of its own, on the database of one test, and the
// worker's own client over both of them with the handler that chooses between them.
internal sealed class TwoGameServices : IAsyncDisposable
{
    public const string WorkerId = "local-simulation-worker-1";
    public const string RuntimeId = "integration-worker-runtime";
    public const string ShardId = "local-shard-1";

    private const string WorkerSecret = "test-simulation-worker-secret-at-least-32-characters";

    private readonly List<(WebApplication Application, NpgsqlDataSource DataSource, Uri Address)> hosts = [];
    private readonly Wire wire = new();
    private ServiceEndpointPool? pool;
    private HttpClient? httpClient;

    public GameServiceClient Client { get; private set; } = null!;

    // Every request that reached a host, by address and path, in order.
    public IReadOnlyList<(Uri Host, string Path)> Requests => [.. wire.Requests];

    public ServiceEndpointPool Pool => pool!;

    public static async Task<TwoGameServices> StartAsync(PostgresIntegrationTestContext context)
    {
        var services = new TwoGameServices();
        try
        {
            services.hosts.Add(await StartHostAsync(context));
            services.hosts.Add(await StartHostAsync(context));
            services.pool = new ServiceEndpointPool(
                "GameService",
                [.. services.hosts.Select(host => host.Address)],
                NullLogger<ServiceEndpointPool>.Instance);
            services.wire.InnerHandler = services.pool.CreatePrimaryHandler();
            services.httpClient = new HttpClient(new ServiceEndpointHandler(services.pool) { InnerHandler = services.wire })
            {
                BaseAddress = services.hosts[0].Address,
                Timeout = TimeSpan.FromSeconds(10)
            };
            services.httpClient.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerIdHeader, WorkerId);
            services.httpClient.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerSecretHeader, WorkerSecret);
            services.Client = new GameServiceClient(services.httpClient);
            return services;
        }
        catch
        {
            await services.DisposeAsync();
            throw;
        }
    }

    // The host does all of the next request's work, and its answer is lost on the way back.
    public void CutNextAnswer()
    {
        wire.CutNext = true;
    }

    public async Task StopHostAsync(int index)
    {
        await hosts[index].Application.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        httpClient?.Dispose();
        wire.Dispose();
        pool?.Dispose();
        foreach (var (application, dataSource, _) in hosts)
        {
            await application.DisposeAsync();
            await dataSource.DisposeAsync();
        }
    }

    private static async Task<(WebApplication, NpgsqlDataSource, Uri)> StartHostAsync(PostgresIntegrationTestContext context)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.Logging.ClearProviders();
        var configuration = context.GameServiceConfiguration with
        {
            Placement = context.GameServiceConfiguration.Placement with
            {
                SimulationWorkerCredentials = new SimulationWorkerCredentials(
                    [new KeyValuePair<string, string?>(WorkerId, WorkerSecret)],
                    null)
            }
        };
        builder.ConfigureGameServiceHost(configuration);
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var dataSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(context.ConnectionString)
        {
            MaxAutoPrepare = PlatformOptions.DefaultMaximumPreparedStatements
        });
        builder.Services.AddGameServiceForTests(dataSource, configuration);

        var application = builder.Build();
        application.UseGameServicePipeline();
        application.MapGameService(configuration);
        await application.StartAsync(TestContext.Current.CancellationToken);
        var address = application.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return (application, dataSource, new Uri(address));
    }

    private sealed class Wire : DelegatingHandler
    {
        private volatile bool cutNext;

        public ConcurrentQueue<(Uri Host, string Path)> Requests { get; } = new();

        public bool CutNext
        {
            set => cutNext = value;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Enqueue((new Uri(request.RequestUri!.GetLeftPart(UriPartial.Authority)), request.RequestUri.AbsolutePath));
            var response = await base.SendAsync(request, cancellationToken);
            if (!cutNext)
            {
                return response;
            }

            cutNext = false;
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            response.Dispose();
            throw new HttpRequestException(HttpRequestError.ResponseEnded, "The answer was lost.");
        }
    }
}
