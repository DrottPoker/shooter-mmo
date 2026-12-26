using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// When an instance takes connections, how it gives them up, and beside whom it starts.
public sealed class SocialHostTests
{
    private const string ProcessName = "Mmorpg.SocialService";
    internal static readonly ServiceIdentity Identity = new("SocialService", ProcessName, "src/Server/SocialService", 1);

    [PostgresIntegrationFact]
    public async Task AnInstanceIsReadyOnlyWhileItsLinesWork()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        await using var host = Build(lease.ConnectionString, TimeSpan.Zero);
        var health = host.Services.GetRequiredService<SocialHealth>();
        var hub = host.Services.GetRequiredService<SocialHub>();
        Assert.Equal("not_ready", await health.CheckAsync(default));

        // Only its sign of life, then DirectoryService too.
        Assert.True(await hub.KeepAliveAsync(default));
        Assert.Equal("not_ready", await health.CheckAsync(default));
        await hub.ExchangeAsync(new SocialChanges([], []), [], Environment.TickCount64, default);
        Assert.Equal("ready", await health.CheckAsync(default));
        Assert.True(hub.Works(Environment.TickCount64 + SocialHub.WorksFor - 2_000));
        Assert.False(hub.Works(Environment.TickCount64 + SocialHub.WorksFor));

        // The others gave up on it. The next sign of life has a new id.
        await using var db = NpgsqlDataSource.Create(lease.ConnectionString);
        await using var dead = db.CreateCommand("update instances set dead = true");
        await dead.ExecuteNonQueryAsync();
        Assert.False(await hub.KeepAliveAsync(default));
        Assert.Equal("not_ready", await health.CheckAsync(default));
        Assert.True(await hub.KeepAliveAsync(default));
        Assert.Equal("ready", await health.CheckAsync(default));
    }

    [PostgresIntegrationFact]
    public async Task AStoppingInstanceSaysSoFirstAndClosesItsConnectionsAfterTheDrain()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        await using var host = Build(lease.ConnectionString, TimeSpan.FromSeconds(1));
        var hub = host.Services.GetRequiredService<SocialHub>();
        await hub.KeepAliveAsync(default);
        await host.StartAsync(TestContext.Current.CancellationToken);
        var lifetimes = Enumerable.Range(0, 250).Select(_ => new CancellationTokenSource()).ToArray();
        var peers = await Task.WhenAll(lifetimes.Select(async (lifetime, i) => (await hub.AttachAsync(
            new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), [$"Hero{i}"], null, null, null, 1),
            Environment.TickCount64, lifetime, 3))!));

        var stop = host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal("stopping", await host.Services.GetRequiredService<SocialHealth>().CheckAsync(default));
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(peers, peer => peer.Closed);

        // One ends by itself while the instance goes through its list.
        await lifetimes[0].CancelAsync();
        lifetimes[0].Dispose();

        // In steps, so that they do not all reach the other instances at once.
        var seen = new HashSet<int>();
        while (!stop.IsCompleted)
        {
            seen.Add(peers.Count(peer => peer.Closed));
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        await stop;
        Assert.All(peers, peer => Assert.True(peer.Closed));
        Assert.Contains(seen, closed => closed is > 1 and < 250);
    }

    [PostgresIntegrationFact]
    public async Task AnInstanceStartsBesideItsOwnKindOnly()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty);
        NpgsqlDataSource Named(string name) => NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(lease.ConnectionString) { ApplicationName = name }.ConnectionString);
        var own = ServicePeers.CreateApplicationName(Identity);
        await using var db = Named(own);
        await using (var same = Named(ServicePeers.CreateApplicationName(Identity)))
        {
            await using var connected = await same.OpenConnectionAsync(TestContext.Current.CancellationToken);
            await SocialHost.EnsureNoOlderBuildAsync(db, ProcessName, default);
        }

        await using var older = Named(ProcessName);
        await using var held = await older.OpenConnectionAsync(TestContext.Current.CancellationToken);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => SocialHost.EnsureNoOlderBuildAsync(db, ProcessName, default));
        Assert.Contains("Nothing was changed", refused.Message);
    }

    [PostgresIntegrationFact]
    public async Task AStartWaitsForABusyDatabaseAndNotForAWrongPassword()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty);
        var settings = new NpgsqlConnectionStringBuilder(lease.ConnectionString) { Pooling = false, Timeout = 2 };
        using var line = new TestLine(settings.Host!, settings.Port);
        (settings.Host, settings.Port) = ("127.0.0.1", line.Port);
        await using var db = NpgsqlDataSource.Create(settings.ConnectionString);
        line.Cut(true);
        var waiting = SocialHost.WaitForDatabaseAsync(db, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted);
        line.Cut(false);
        await waiting;

        line.Cut(true);
        await Assert.ThrowsAnyAsync<NpgsqlException>(() => SocialHost.WaitForDatabaseAsync(db, TimeSpan.Zero, default));
        line.Cut(false);

        settings.Password = "wrong";
        await using var refused = NpgsqlDataSource.Create(settings.ConnectionString);
        await Assert.ThrowsAsync<PostgresException>(() => SocialHost.WaitForDatabaseAsync(refused, TimeSpan.FromMinutes(5), default));
    }

    private static Host Build(string connection, TimeSpan drain)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(null);
        var options = new PlatformOptions(Identity, connection, TimeSpan.FromSeconds(2), true)
        {
            Http = HttpServerOptions.Default with { ShutdownDrain = drain }
        };
        builder.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.None));
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(connection) { MaxPoolSize = 8 }.ConnectionString));
        builder.Services.AddSingleton<PostgresHealthProbe>();
        builder.Services.AddSingleton(new HttpClient { BaseAddress = new Uri("http://directory-service.test/") });
        builder.Services.AddSingleton<DirectoryGateway>();
        builder.Services.AddSingleton(services => new SocialStore(services.GetRequiredService<NpgsqlDataSource>()));
        builder.Services.AddSingleton<SocialHub>();
        builder.Services.AddSingleton<SocialSocket>();
        builder.Services.AddSingleton<SocialHealth>();
        builder.Services.AddSocialStop();
        return new Host(builder.Build());
    }

    private sealed class Host(IHost host) : IAsyncDisposable
    {
        public IServiceProvider Services => host.Services;
        public Task StartAsync(CancellationToken ct) => host.StartAsync(ct);
        public Task StopAsync(CancellationToken ct) => host.StopAsync(ct);
        public async ValueTask DisposeAsync() => await ((IAsyncDisposable)host).DisposeAsync();
    }
}
