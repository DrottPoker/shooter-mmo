using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Accounts.Tests;

public sealed class SocialServiceKeyTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("social-key-");
    private readonly Clock clock = new();
    private readonly string credential = Guid.NewGuid().ToString("N");

    [PostgresIntegrationFact]
    public async Task TheSameHostIssuesAndConsumesTicketsAfterTheInitializerRuns()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddGameServiceForTests(context.DataSource);
        builder.Services.AddSingleton(new SocialServiceKey(null, true, clock, directory.FullName));
        await using var app = builder.Build();
        app.MapSocialEndpoints();
        var ct = TestContext.Current.CancellationToken;
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new("Bearer", player.Registration.SessionToken);
        const string tickets = "/api/social/tickets";
        const string consume = "/internal/social/consume";
        using var offline = await client.PostAsync(tickets, null, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);

        Write($"Social__ServiceKey={credential}");
        using var online = await client.PostAsync(tickets, null, ct);
        Assert.Equal(HttpStatusCode.OK, online.StatusCode);
        var ticket = await online.Content.ReadFromJsonAsync<SocialTicket>(ct);
        client.DefaultRequestHeaders.Authorization = new("Social", Guid.NewGuid().ToString("N"));
        using var denied = await client.PostAsJsonAsync(consume, ticket, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Social", credential);
        using var accepted = await client.PostAsJsonAsync(consume, ticket, ct);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(player.Account.SessionId, (await accepted.Content.ReadFromJsonAsync<SocialAccount>(ct))?.SessionId);
    }

    [Fact]
    public void DevelopmentAcceptsLateProvisioningAndKeepsTheKeyAcrossSocialRestarts()
    {
        var key = new SocialServiceKey(null, true, clock, directory.FullName);
        Assert.Null(key.Get());

        Write("invalid line");
        Assert.Null(key.Get());
        Write("Social__ServiceKey=too-short");
        Assert.Null(key.Get());
        Write($"export Social__ServiceKey={credential} # local");
        Assert.Equal(credential, key.Get());

        Write($"Social__ServiceKey={Guid.NewGuid():N}");
        Assert.Equal(credential, key.Get());
    }

    [Fact]
    public void MissingKeyReadsAreBoundedAcrossCallers()
    {
        var key = new SocialServiceKey(null, true, clock, directory.FullName);
        Assert.Null(key.Get());
        File.WriteAllText(Path.Combine(directory.FullName, ".env"), $"Social__ServiceKey={credential}");
        Assert.Null(key.Get());
        clock.Advance();
        Assert.Equal(credential, key.Get());
    }

    [Fact]
    public void LocalFileCannotEnableProductionOrOverrideAnExplicitSetting()
    {
        Write($"Social__ServiceKey={credential}");
        Assert.Null(new SocialServiceKey(null, false, clock, directory.FullName).Get());
        Assert.Null(new SocialServiceKey("", true, clock, directory.FullName).Get());
        var configured = Guid.NewGuid().ToString("N");
        Assert.Equal(configured, new SocialServiceKey(configured, true, clock, directory.FullName).Get());
    }

    public void Dispose() => directory.Delete(recursive: true);

    private void Write(string line)
    {
        File.WriteAllText(Path.Combine(directory.FullName, ".env"), line);
        clock.Advance();
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance() => now = now.AddSeconds(1);
    }
}
