using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService.Tests;

// DirectoryService's side of the social contract on a real socket, for SocialService processes that a
// test starts. Logins, places and changes are what the test says.
internal sealed class DirectoryStandIn : IAsyncDisposable
{
    internal const string Key = "social-load-key-that-is-long-enough-0001";
    private readonly ConcurrentDictionary<Guid, SocialAccount> sessions = new();
    private readonly ConcurrentDictionary<string, SocialAccount> tickets = new();

    // The login that has a character of the name. A search through every login takes too long under load.
    private readonly ConcurrentDictionary<string, Guid> names = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, long> changes = new();
    private readonly WebApplication app;
    private long generation;
    private long revision;

    private DirectoryStandIn()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        app = builder.Build();
        app.MapGet("/health/ready", () => Results.Ok());
        app.MapPost("/internal/social/consume", (SocialTicket ticket) =>
            tickets.TryRemove(ticket.Ticket, out var account) ? Results.Ok(account) : Results.Unauthorized());
        app.MapPost("/internal/social/sessions", (SocialSessions asked) => Results.Ok(asked.Sessions
            .Select(id => sessions.GetValueOrDefault(id)).OfType<SocialAccount>().ToArray()));
        app.MapPost("/internal/social/changes", (SocialChangesRequest request) =>
        {
            foreach (var confirmed in request.Confirmed)
            {
                changes.TryRemove(new(confirmed.AccountId, confirmed.Revision));
            }

            return Results.Ok(new SocialChanges(changes.OrderBy(change => change.Value).Take(SocialChanges.MaximumChanges)
                .Select(change => new SocialAccountChange(change.Key, change.Value)).ToArray(), OnlineShards));
        });
        app.MapPost("/internal/social/lookup", (CharacterLookup asked) =>
            names.TryGetValue(asked.Name, out var session) && sessions.TryGetValue(session, out var found)
                && found.Names.Contains(asked.Name)
                ? Results.Ok(new SocialCharacter(found.AccountId, asked.Name)) : Results.NotFound());
        app.MapPost("/internal/social/filters", () => Results.Ok());
    }

    internal string[] OnlineShards { get; set; } = [];
    internal int WaitingChanges => changes.Count;
    internal Uri Address => new(app.Urls.Single());

    internal static async Task<DirectoryStandIn> StartAsync(CancellationToken ct)
    {
        var directory = new DirectoryStandIn();
        await directory.app.StartAsync(ct);
        return directory;
    }

    // A ticket that works once, for a login that counts from now on.
    internal string Issue(SocialAccount account)
    {
        var ticket = Guid.NewGuid().ToString("N").PadRight(43, '0');
        Keep(account);
        tickets[ticket] = account with { Generation = Interlocked.Increment(ref generation) };
        return ticket;
    }

    // What DirectoryService knows from now on, and the note that says so.
    internal void Change(SocialAccount account)
    {
        Keep(account);
        changes[account.AccountId] = Interlocked.Increment(ref revision);
    }

    // The player logged out.
    internal void End(Guid session) => sessions.TryRemove(session, out _);

    private void Keep(SocialAccount account)
    {
        sessions[account.SessionId] = account;
        foreach (var name in account.Names)
        {
            names[name] = account.SessionId;
        }
    }

    public async ValueTask DisposeAsync() => await app.DisposeAsync();
}
