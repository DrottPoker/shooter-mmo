using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mmorpg.DirectoryService;
using Mmorpg.DirectoryService.Commands;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// DirectoryService as Program.cs builds it, with the settings that it ships, on a database of its
// own. A test starts it or runs its commands.
internal sealed class DirectoryTestService : TestServiceProcess
{
    // Only Development takes a password that the repository publishes, and the database of the tests
    // in CI has one.
    public static readonly string OnATestDatabase = Environments.Development;

    // What the settings name when nothing connects to it.
    private const string NoDatabase =
        "Host=127.0.0.1;Port=1;Database=directory_test;Username=test;Password=a-real-postgres-secret";

    // The directory's database as its own migrations make it.
    public static readonly PostgresTestTemplate Migrated = new("directorydb", async connectionString =>
    {
        await using var application = Build(Settings(connectionString));
        await application.Services.GetRequiredService<ServiceDatabaseInitializer>().MigrateAsync(CancellationToken.None);
    });

    private readonly PostgresTestDatabaseLease lease;

    private DirectoryTestService(PostgresTestDatabaseLease lease, Dictionary<string, string?> settings)
        : base(FreeAddress(), port => Build(settings, port: port))
    {
        this.lease = lease;
        DataSource = NpgsqlDataSource.Create(lease.ConnectionString);
    }

    public string ConnectionString => lease.ConnectionString;

    public NpgsqlDataSource DataSource { get; }

    // Every setting that has no default, with one Shard Group that does not answer.
    public static Dictionary<string, string?> Settings(string? connectionString = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "localhost;127.0.0.1",
            ["ConnectionStrings:Directory"] = connectionString ?? NoDatabase,
            ["ConnectionStrings:Redis"] = "127.0.0.1:1,password=a-real-redis-secret",
            ["RedisAcceleration:Enabled"] = "false",
            ["Http:ShutdownDrainSeconds"] = "0"
        };
        AddShardGroup(settings, ShardGroups.First, "http://127.0.0.1:1");
        return settings;
    }

    public static void AddShardGroup(Dictionary<string, string?> settings, string groupId, string serviceAddress)
    {
        settings[$"ServiceAuthentication:ShardGroups:{groupId}"] = SplitServiceHost.SecretOf(groupId);
        settings[$"ShardGroups:{groupId}:ServiceAddresses"] = serviceAddress;
        settings[$"ShardGroups:{groupId}:PublicAddress"] = $"/groups/{groupId}";
    }

    // In Production unless the test says otherwise or the settings name a database of the tests.
    public static DirectoryServiceConfiguration Load(
        Dictionary<string, string?> settings,
        string? environment = null)
    {
        var builder = CreateBuilder(settings, environment);
        return DirectoryServiceConfiguration.Load(builder.Configuration, builder.Environment);
    }

    public static async Task<DirectoryTestService> CreateAsync(
        Dictionary<string, string?>? changes = null,
        PostgresTestTemplate? template = null,
        bool importsItself = false)
    {
        var lease = await PostgresTestDatabase.LeaseAsync(template ?? Migrated);
        try
        {
            var settings = Settings(lease.ConnectionString);
            foreach (var (key, value) in changes ?? [])
            {
                settings[key] = value;
            }

            if (importsItself)
            {
                settings[ImportSettings.GameDatabaseKey] = lease.ConnectionString;
            }

            return new DirectoryTestService(lease, settings);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    // As Program.cs runs a command.
    public async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        await using var output = new StringWriter();
        await using var error = new StringWriter();
        var exitCode = await DirectoryCommandLine.RunAsync(
            DirectoryCommandLine.Parse(args).Command!, Services, output, error, TestContext.Current.CancellationToken);
        return (exitCode, output.ToString(), error.ToString());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await DataSource.DisposeAsync();
        await lease.DisposeAsync();
    }

    // The application with its routes, connected to nothing.
    public static WebApplication Build(
        Dictionary<string, string?> settings,
        string? environment = null,
        int port = 0)
    {
        var builder = CreateBuilder(settings, environment);
        var configuration = DirectoryServiceConfiguration.Load(builder.Configuration, builder.Environment);
        builder.AddDirectoryServiceTelemetry(configuration);
        builder.ConfigureDirectoryServiceHost(configuration);
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        builder.Services.AddDirectoryService(configuration);

        var application = builder.Build();
        application.UseDirectoryServicePipeline();
        application.MapDirectoryService(configuration);
        return application;
    }

    private static WebApplicationBuilder CreateBuilder(Dictionary<string, string?> settings, string? environment)
    {
        environment ??= settings.GetValueOrDefault("ConnectionStrings:Directory") is null or NoDatabase
            ? Environments.Production
            : OnATestDatabase;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.Host.UseDefaultServiceProvider(options =>
        {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(ConfigurationFile("appsettings.json"))
            .AddInMemoryCollection(settings);
        return builder;
    }

    public static string ConfigurationFile(string name)
    {
        return Path.Combine(RepositoryPaths.Root, "src", "Server", "DirectoryService", "Config", name);
    }
}
