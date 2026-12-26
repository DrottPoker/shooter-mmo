using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// What two SocialService processes ask the directory for the players that are connected to them.
internal sealed class DirectoryLoadSocial(
    DirectoryLoadTraffic traffic, DirectoryLoadPool inWorld, IReadOnlyDictionary<Guid, DirectoryLoadPlayer> byAccount) : IDisposable
{
    public const string Key = "directory-load-social-key-that-is-long-enough";

    // As SocialMaintenance and SocialHub.
    private const double ChangesSeconds = 2;
    private const double CheckSeconds = 0.1;
    private const double RegularCheckSeconds = 600;
    private const int CheckBatch = 250;
    private const int Count = 2;

    private Instance[] instances = [];

    public void Connect(IReadOnlyList<Uri> directory)
    {
        Dispose();
        instances = [.. Enumerable.Range(0, Count).Select(_ => new Instance(directory))];
    }

    public IDisposable[] SendRegularly(double multiple, int players, double strangerShare)
    {
        var sending = new List<IDisposable>();
        foreach (var (index, instance) in instances.Index())
        {
            sending.Add(traffic.Every(ChangesSeconds / multiple, (index + 0.5) * ChangesSeconds / multiple / Count,
                due => ExchangeAsync(instance, due)));

            // The checks that a change or a new connection asked for do not come more often with more
            // players. They get larger.
            sending.Add(traffic.Every(CheckSeconds, (index + 0.5) * CheckSeconds / Count, due => CheckAsync(instance, due)));

            var regular = RegularCheckSeconds / multiple / Math.Ceiling((double)players / Count / CheckBatch);
            sending.Add(traffic.Every(regular, (index + 0.5) * regular / Count, async due =>
                await AskAsync(instance, due, inWorld.Peek(CheckBatch))));
        }

        // One message a minute and player, and a check of both sides for each one to a stranger.
        var strangers = players / 60d * strangerShare * multiple;
        if (strangers > 0)
        {
            sending.Add(traffic.Every(1 / strangers, 0.5 / strangers, async due =>
                await AskAsync(instances[Random.Shared.Next(Count)], due, inWorld.Peek(2))));
        }

        return [.. sending];
    }

    // The player's client came with its ticket.
    public async Task ConsumeAsync(DirectoryLoadPlayer player, string ticket, long scheduled, long due)
    {
        var instance = InstanceOf(player);
        var account = await traffic.CallAsync("social-consume", scheduled, due,
            ct => instance.AskAsync<SocialAccount>("consume", new SocialTicket(ticket), ct), isPlanned: true);
        if (account is null)
        {
            return;
        }

        if (account.AccountId != player.AccountId || account.SessionId != player.SessionId || !account.Names.SequenceEqual([player.Name]))
        {
            throw new InvalidDataException($"The ticket of {player.Name} named another player.");
        }

        // SocialService checks a new connection once soon after it began.
        instance.Check(player, revision: null);
    }

    // The client says that its player entered or left the World, which is checked at once.
    public void Hint(DirectoryLoadPlayer player) => InstanceOf(player).Check(player, revision: null);

    public void Dispose()
    {
        foreach (var instance in instances)
        {
            instance.Dispose();
        }
    }

    private Instance InstanceOf(DirectoryLoadPlayer player) => instances[player.Number % Count];

    // Learns which accounts changed, and confirms those that were checked since the last time.
    private async Task ExchangeAsync(Instance instance, long due)
    {
        var confirmed = instance.Confirmations();
        var answer = await traffic.CallAsync("social-changes", due, due,
            ct => instance.AskAsync<SocialChanges>("changes", new SocialChangesRequest(confirmed), ct));
        if (answer is null)
        {
            instance.Confirm(confirmed);
            return;
        }

        foreach (var change in answer.Changes)
        {
            // An account of the other instance is only passed on.
            var player = byAccount[change.AccountId];
            if (InstanceOf(player) == instance)
            {
                instance.Check(player, change.Revision);
            }
        }

        // The directory may know of more changes, and has room for them once some are confirmed.
        if (answer.Changes.Length == SocialChanges.MaximumChanges)
        {
            var next = LoadClock.After(LoadClock.Now, 2 * CheckSeconds);
            traffic.Start(next, () => instance.HasConfirmations ? ExchangeAsync(instance, next) : Task.CompletedTask);
        }
    }

    private Task CheckAsync(Instance instance, long due) =>
        Task.WhenAll(instance.Due().Chunk(CheckBatch).Select(async batch =>
        {
            if (await AskAsync(instance, due, [.. batch.Select(check => check.Player).Distinct()]))
            {
                instance.Confirm([.. batch.Where(check => check.Revision is not null)
                    .Select(check => new SocialAccountChange(check.Player.AccountId, check.Revision!.Value))]);
            }
            else
            {
                instance.Again(batch);
            }
        }));

    private async Task<bool> AskAsync(Instance instance, long due, DirectoryLoadPlayer[] players)
    {
        var sessions = players.Select(player => player.SessionId).ToArray();
        if (sessions.Length == 0)
        {
            return true;
        }

        var accounts = await traffic.CallAsync("social-sessions", due, due,
            ct => instance.AskAsync<SocialAccount[]>("sessions", new SocialSessions(sessions), ct));
        foreach (var account in accounts ?? [])
        {
            var index = Array.IndexOf(sessions, account.SessionId);
            if (index < 0 || players[index].AccountId != account.AccountId)
            {
                throw new InvalidDataException("The directory answered about a session that was not asked for.");
            }
        }

        return accounts is not null;
    }

    private sealed class Instance : IDisposable
    {
        private readonly ServiceEndpointPool pool;
        private readonly HttpClient http;
        private readonly List<(DirectoryLoadPlayer Player, long? Revision)> due = [];
        private readonly Dictionary<Guid, long> confirmations = [];

        public Instance(IReadOnlyList<Uri> directory)
        {
            pool = new ServiceEndpointPool("DirectoryService", directory, NullLogger<ServiceEndpointPool>.Instance);
            http = new HttpClient(new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() })
            {
                BaseAddress = new Uri(directory[0], "/internal/social/")
            };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Social", Key);
        }

        public bool HasConfirmations
        {
            get
            {
                lock (confirmations)
                {
                    return confirmations.Count > 0;
                }
            }
        }

        public async Task<T> AskAsync<T>(string path, object body, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, body.GetType()) };
            request.SetRepeatRule(path == "consume" ? RepeatRule.Never : RepeatRule.Read);
            using var response = await http.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new InvalidDataException($"{path} was answered with nothing.")
                : throw new LoadRefusal($"answered with {(int)response.StatusCode}");
        }

        public void Check(DirectoryLoadPlayer player, long? revision)
        {
            lock (due)
            {
                due.Add((player, revision));
            }
        }

        public void Again(IEnumerable<(DirectoryLoadPlayer, long?)> checks)
        {
            lock (due)
            {
                due.AddRange(checks);
            }
        }

        public (DirectoryLoadPlayer Player, long? Revision)[] Due()
        {
            lock (due)
            {
                var checks = due.ToArray();
                due.Clear();
                return checks;
            }
        }

        public void Confirm(SocialAccountChange[] changes)
        {
            lock (confirmations)
            {
                foreach (var change in changes)
                {
                    confirmations[change.AccountId] = Math.Max(change.Revision, confirmations.GetValueOrDefault(change.AccountId));
                }
            }
        }

        // What an exchange confirms, at most as much as one takes.
        public SocialAccountChange[] Confirmations()
        {
            lock (confirmations)
            {
                var changes = confirmations.Take(SocialChanges.MaximumChanges)
                    .Select(change => new SocialAccountChange(change.Key, change.Value)).ToArray();
                foreach (var change in changes)
                {
                    confirmations.Remove(change.AccountId);
                }

                return changes;
            }
        }

        public void Dispose()
        {
            http.Dispose();
            pool.Dispose();
        }
    }
}
