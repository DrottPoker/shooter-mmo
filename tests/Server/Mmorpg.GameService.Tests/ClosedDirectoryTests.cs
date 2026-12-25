using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Opening;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests;

// While the database of the directory is closed, every request that needs it fails as when the
// service is down. None says that the login is over, because then the client would log the player
// out. The directory and its Shard Group share a process here.
public sealed class ClosedDirectoryTests
{
    [PostgresIntegrationFact]
    public async Task NobodyIsLoggedOutWhileTheDirectoryIsClosed()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync("waiting@example.com", "waiting_player", "Waiting Hero");
        var reader = await context.RegisterPlayerAsync("reading@example.com", "reading_player", "Reading Hero");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });
        builder.Logging.ClearProviders();
        builder.ConfigureGameServiceHost(context.GameServiceConfiguration);
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddGameServiceForTests(context.DataSource, context.GameServiceConfiguration);
        builder.Services.AddSingleton<TimeProvider>(new StoppedClock());
        await using var application = builder.Build();
        application.UseGameServicePipeline();
        application.MapGameService(context.GameServiceConfiguration);
        new AccountsModule(DirectoryInOneDatabase.CreateOptions()).MapEndpoints(application);
        await application.StartAsync(TestContext.Current.CancellationToken);
        using var client = GameServiceHostSettings.CreateClient(application);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", player.Registration.SessionToken);
        var databases = application.Services.GetRequiredService<ClosedDatabases>();
        Assert.Equal((HttpStatusCode.OK, null), await AnswerAsync(client.GetAsync("/api/characters")));
        using var readingClient = GameServiceHostSettings.CreateClient(application);
        readingClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", reader.Registration.SessionToken);
        var readerItems = $"/api/characters/{reader.Character.Id}/item-state";
        Assert.Equal((HttpStatusCode.OK, null), await AnswerAsync(readingClient.GetAsync(readerItems)));

        await databases.CloseAsync([ClosedDatabases.Directory], TestContext.Current.CancellationToken);
        var closed = (HttpStatusCode.ServiceUnavailable, ClosedDatabases.ClosedCode);
        Assert.Equal(closed, await AnswerAsync(client.GetAsync("/api/characters")));
        Assert.Equal(closed, await AnswerAsync(client.GetAsync("/api/accounts/session")));
        Assert.Equal(closed, await AnswerAsync(client.PostAsync("/api/accounts/logout", null)));
        Assert.Equal(closed, await AnswerAsync(client.PostAsJsonAsync(
            "/api/accounts/login", new LoginAccountRequest("waiting@example.com", "TestPass123!"))));
        Assert.Equal(closed, await AnswerAsync(client.PostAsJsonAsync(
            "/api/accounts/register", new RegisterAccountRequest("new@example.com", "new_player", "TestPass123!"))));

        // A Shard Group asks the directory about the login of a request that it gets itself.
        Assert.Equal(closed, await AnswerAsync(client.GetAsync($"/api/characters/{player.Character.Id}/item-state")));
        Assert.Equal(closed, await AnswerAsync(client.PostAsync(
            $"/api/characters/{player.Character.Id}/item-operations/merge", null)));

        // It may use the answer from a moment ago for a read, and never for a change.
        Assert.Equal((HttpStatusCode.OK, null), await AnswerAsync(readingClient.GetAsync(readerItems)));
        Assert.Equal(closed, await AnswerAsync(readingClient.PostAsync(
            $"/api/characters/{reader.Character.Id}/item-operations/merge", null)));

        await databases.OpenAsync(
            await databases.ReadAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        Assert.Equal((HttpStatusCode.OK, null), await AnswerAsync(client.GetAsync("/api/characters")));
    }

    // The check that opens the directory needs a process, also one that starts with new appearance
    // content. A mute would be lost or would hide what the check finds, so the command waits.
    [PostgresIntegrationFact]
    public async Task AProcessStartsWhileTheDirectoryIsClosed()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync("starting@example.com", "starting_player", "Starting Hero");
        var databases = context.Services.GetRequiredService<ClosedDatabases>();
        await databases.CloseAsync([ClosedDatabases.Directory], TestContext.Current.CancellationToken);
        await context.ExecuteAsync("update character_data_steps set revision = 'older' where id = 'appearance_verification';");

        var done = new List<string>();
        foreach (var seeder in context.Services.GetServices<IDatabaseSeeder>())
        {
            done.AddRange(await seeder.SeedAsync(TestContext.Current.CancellationToken));
        }

        Assert.Contains(done, step => step.StartsWith("Character looks:", StringComparison.Ordinal));
        string[] mute = ["chat-mute", player.Registration.AccountId.ToString(), "60", "spam"];
        Assert.Equal(1, await ChatCommandLine.TryRunAsync(context.Services, mute));
        await databases.OpenAsync(
            await databases.ReadAsync(TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        Assert.Equal(0, await ChatCommandLine.TryRunAsync(context.Services, mute));
    }

    // No answer grows old, however slow the test runs.
    private sealed class StoppedClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> AnswerAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return (
            response.StatusCode,
            response.IsSuccessStatusCode
                ? null
                : (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
