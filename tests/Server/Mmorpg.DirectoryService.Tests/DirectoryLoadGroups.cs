using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// Every Shard Group of the load: it answers the directory from memory behind the real routes, and
// sends what the two GameService processes of each group send, with their real client.
internal sealed class DirectoryLoadGroups : IGroupPlays, IGroupNotes, IGroupCharacters, IAsyncDisposable
{
    // As SimulationPlayReporter, ShardReportHostedService, DirectoryNoteInbox and the comparison of a
    // worker's sessions.
    private const int ReportBatch = 500;
    private const int NoteBatch = 200;
    private const double ShardReportSeconds = 5;
    private const double NotesSeconds = 10;
    private const double PlayingLoginsSeconds = 60;
    private const double RetrySeconds = 1;
    private const int ProcessesPerGroup = 2;
    private const int SessionLeaseSeconds = 30;
    private const int ShardCapacity = 2_000;

    private readonly WebApplication application;
    private readonly DirectoryLoadTraffic traffic;
    private readonly int shardsPerGroup;
    private readonly Dictionary<Guid, DirectoryLoadPlayer> byAccount;
    private readonly Dictionary<Guid, DirectoryLoadPlayer> byCharacter;
    private readonly HashSet<DirectoryLoadPlayer>[] shards;

    // A play that has ended never begins again, also when the directory has not heard of its end.
    private readonly ConcurrentDictionary<Guid, bool> ended = new();
    private Process[] processes = [];

    private DirectoryLoadGroups(DirectoryLoadTraffic traffic, DirectoryLoadPlayer[] players, int groups, int shardsPerGroup)
    {
        this.traffic = traffic;
        this.shardsPerGroup = shardsPerGroup;
        Count = groups;
        byAccount = players.ToDictionary(player => player.AccountId);
        byCharacter = players.ToDictionary(player => player.CharacterId);
        shards = [.. Enumerable.Range(0, groups * shardsPerGroup).Select(_ => new HashSet<DirectoryLoadPlayer>())];
        foreach (var player in players.Where(player => player.Playing is not null))
        {
            ShardOf(player, player.Playing!).Add(player);
        }

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            for (var process = 0; process < groups * ProcessesPerGroup; process++)
            {
                options.Listen(IPAddress.Loopback, 0);
            }
        });
        builder.Services.AddApiProblemDetails();
        builder.Services.AddShardGroupAuthentication(new ShardGroupSecrets(Enumerable.Range(0, groups)
            .Select(group => new KeyValuePair<string, string>(IdOf(group), SplitServiceHost.SecretOf(IdOf(group))))));
        builder.Services.AddSingleton<IGroupPlays>(this);
        builder.Services.AddSingleton<IGroupNotes>(this);
        builder.Services.AddSingleton<IGroupCharacters>(this);
        foreach (var unused in new[] { typeof(IGroupMoves), typeof(IGroupItems), typeof(IGroupShards) })
        {
            builder.Services.AddSingleton(unused, DispatchProxy.Create(unused, typeof(NotPartOfTheLoad)));
        }

        application = builder.Build();
        application.UseApiPipeline();
        application.UseAuthentication();
        application.UseAuthorization();
        application.MapGet("/health/ready", () => Results.Ok());
        application.MapGroupCalls();
    }

    public int Count { get; }

    public static string IdOf(int group) => $"group-{group + 1}";

    public static string ShardIdOf(int group, int shard) => $"shard-{group + 1}-{shard + 1}";

    public static async Task<DirectoryLoadGroups> StartAsync(
        DirectoryLoadTraffic traffic, DirectoryLoadPlayer[] players, int groups, int shardsPerGroup, CancellationToken ct)
    {
        var host = new DirectoryLoadGroups(traffic, players, groups, shardsPerGroup);
        await host.application.StartAsync(ct);
        return host;
    }

    // What the directory is told about the groups.
    public void AddSettings(IDictionary<string, string> settings)
    {
        foreach (var (group, addresses) in application.Urls.Chunk(ProcessesPerGroup).Index())
        {
            settings[$"ServiceAuthentication__ShardGroups__{IdOf(group)}"] = SplitServiceHost.SecretOf(IdOf(group));
            settings[$"ShardGroups__{IdOf(group)}__ServiceAddresses"] = string.Join(';', addresses);
            settings[$"ShardGroups__{IdOf(group)}__PublicAddress"] = $"/groups/{IdOf(group)}";
        }
    }

    // The processes of the groups call these processes of the directory from now on.
    public async Task ConnectAsync(IReadOnlyList<Uri> directory)
    {
        foreach (var process in processes)
        {
            process.Connection.Dispose();
        }

        processes = [.. Enumerable.Range(0, Count).SelectMany(group => Enumerable.Range(0, ProcessesPerGroup).Select(_ =>
        {
            var connection = new ServiceConnection("directory", directory, IdOf(group),
                SplitServiceHost.SecretOf(IdOf(group)), DirectoryClient.Unavailable, NullLoggerFactory.Instance);
            return new Process(group, connection, new DirectoryClient(connection.Caller, IdOf(group)));
        }))];

        await ReportShardsAsync();
    }

    // A Shard whose last report is old is shown offline, so a phase begins with new ones.
    public Task ReportShardsAsync() => Task.WhenAll(processes.Where((_, index) => index % ProcessesPerGroup == 0)
        .Select(process => process.Directory.ReportAsync(IdOf(process.Group), Report(process.Group), CancellationToken.None)));

    // Everything that a group sends without being asked, this many times as often as it does.
    public IDisposable[] SendRegularly(double multiple, bool onlyShards = false)
    {
        var sending = new List<IDisposable>();
        foreach (var (index, process) in processes.Index())
        {
            var offset = (index + 0.5) / processes.Length;
            sending.Add(traffic.Every(ShardReportSeconds / multiple, offset * ShardReportSeconds / multiple,
                due => CallAsync("shard-report", due, ct => process.Directory.ReportAsync(IdOf(process.Group), Report(process.Group), ct))));
            if (!onlyShards)
            {
                sending.Add(traffic.Every(NotesSeconds / multiple, offset * NotesSeconds / multiple, due => ReadNotesAsync(process, due)));
            }
        }

        for (var shard = 0; shard < shards.Length && !onlyShards; shard++)
        {
            var (number, period) = (shard, PlayingLoginsSeconds / multiple);
            sending.Add(traffic.Every(period, (shard + 0.5) / shards.Length * period, due => ReportPlayingLoginsAsync(number, due)));
        }

        return [.. sending];
    }

    // The player's client came with the ticket. False when its play was over by then.
    public bool Enter(DirectoryLoadPlayer player)
    {
        PlayReport report;
        lock (player)
        {
            if (player.Offered is not { } play)
            {
                return false;
            }

            player.Offered = null;
            player.Playing = play;
            report = ReportOf(player, play, PlayState.InWorld);
        }

        var shard = ShardOf(player, player.Playing);
        lock (shard)
        {
            shard.Add(player);
        }

        Tell(player, report);
        return true;
    }

    public void Leave(DirectoryLoadPlayer player)
    {
        DirectoryLoadPlay play;
        lock (player)
        {
            play = player.Playing ?? throw new InvalidOperationException($"{player.Name} is not in the World.");
            player.Playing = null;
            ended[play.Id] = true;
        }

        var shard = ShardOf(player, play);
        lock (shard)
        {
            shard.Remove(player);
        }

        Tell(player, ReportOf(player, play, PlayState.Ended));
    }

    // Until the directory took every report. One that it never takes is lost.
    public async Task DrainAsync(TimeSpan limit, CancellationToken ct)
    {
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); ; await Task.Delay(20, ct))
        {
            traffic.ThrowIfWrong();
            var left = processes.Sum(process => process.Waiting);
            if (left == 0)
            {
                return;
            }

            if (waited.Elapsed > limit)
            {
                throw new InvalidOperationException($"DirectoryService did not take {left} reports of plays within {limit.TotalSeconds} seconds.");
            }
        }
    }

    public Task<JoinAnswer> JoinAsync(JoinOrder order, CancellationToken cancellationToken)
    {
        var player = byAccount[order.Play.AccountId];
        var shard = Enumerable.Range(0, shardsPerGroup).FirstOrDefault(shard => ShardIdOf(player.Group, shard) == order.Play.ShardId, -1);
        if (order.Play.CharacterId != player.CharacterId || shard < 0 || order.Arriving || order.LoginTokenHash.Length != 64)
        {
            traffic.Wrong(new InvalidDataException($"The directory sent {player.Name} to {order.Play.ShardId} with a wrong order."));
        }

        lock (player)
        {
            if (ended.ContainsKey(order.Play.PlayId))
            {
                return Task.FromResult(new JoinAnswer(JoinOutcome.PlayEnded));
            }

            if (player.Playing is { } playing && playing.Id != order.Play.PlayId)
            {
                return Task.FromResult(JoinAnswer.OtherPlay(ReportOf(player, playing, PlayState.InWorld)));
            }

            player.Offered = new DirectoryLoadPlay(order.Play.PlayId, order.Attempt, order.AccountSessionId, shard);
        }

        var now = DateTime.UtcNow;
        return Task.FromResult(JoinAnswer.Issued(new JoinShardResponse(
            DescribeShard(player.Group, shard),
            new SimulationEndpointResponse($"worker-{order.Play.ShardId}", "runtime-1", "127.0.0.1", 7_000 + shard, 1, "simulation-1", "collision-1"),
            player.CharacterId,
            Guid.NewGuid(),
            RandomNumberGenerator.GetBytes(32),
            now.AddSeconds(30),
            new DateTimeOffset(now).ToUnixTimeMilliseconds(),
            IsReconnect: false)));
    }

    // Everything ends whose character is not in the World, as in the group's own rule.
    public Task<IReadOnlyList<PlayReport>> SettleAsync(IReadOnlyCollection<PlayAttempt> plays, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PlayReport>>([.. plays.Select(asked =>
        {
            var player = byAccount[asked.Play.AccountId];
            lock (player)
            {
                if (player.Playing is { } playing && playing.Id == asked.Play.PlayId)
                {
                    return ReportOf(player, playing, PlayState.InWorld);
                }

                if (player.Offered is { } offered && offered.Id == asked.Play.PlayId)
                {
                    if (offered.Attempt > asked.Attempt)
                    {
                        return new PlayReport(asked.Play, PlayState.OnItsWay, offered.Attempt);
                    }

                    player.Offered = null;
                }

                ended[asked.Play.PlayId] = true;
                return new PlayReport(asked.Play, PlayState.Ended, asked.Attempt);
            }
        })]);

    public Task DisconnectAsync(PlayAttempt play, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<CharacterPreview>> ReadPreviewsAsync(IReadOnlyCollection<Guid> characterIds, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return Task.FromResult<IReadOnlyList<CharacterPreview>>(
            [.. characterIds.Select(id => DirectoryLoadData.PreviewOf(byCharacter[id], now))]);
    }

    public Task<IReadOnlyList<PlayReport>> ReadOpenAsync(Guid afterPlayId, int maximum, CancellationToken cancellationToken) => throw NotAsked();

    public Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(Guid afterAccountId, int maximum, CancellationToken cancellationToken) => throw NotAsked();

    public Task<CharacterAppearanceCatalogResponse> ReadAppearancesAsync(CancellationToken cancellationToken) => throw NotAsked();

    public Task<NewCharacterAnswer> PrepareAsync(
        string? bodyModel, IReadOnlyList<CharacterLookChoice>? choices, CancellationToken cancellationToken) => throw NotAsked();

    public async ValueTask DisposeAsync()
    {
        foreach (var process in processes)
        {
            process.Connection.Dispose();
        }

        await application.DisposeAsync();
    }

    private static InvalidOperationException NotAsked() => new("The load does not make the directory ask this.");

    private HashSet<DirectoryLoadPlayer> ShardOf(DirectoryLoadPlayer player, DirectoryLoadPlay play) =>
        shards[(player.Group * shardsPerGroup) + play.Shard];

    private PlayReport ReportOf(DirectoryLoadPlayer player, DirectoryLoadPlay play, PlayState state) => new(
        new PlayKey(play.Id, player.AccountId, player.CharacterId, ShardIdOf(player.Group, play.Shard)),
        state,
        play.Attempt,
        state == PlayState.InWorld ? play.SessionId : null,
        DescribeShard(player.Group, play.Shard).DisplayName);

    private ShardGroupReport Report(int group) =>
        new([.. Enumerable.Range(0, shardsPerGroup).Select(shard => DescribeShard(group, shard))], SessionLeaseSeconds);

    private ShardResponse DescribeShard(int group, int shard) => new(
        ShardIdOf(group, shard), $"Shard {group + 1}-{shard + 1}", "starter-world", "fleet-1", "Fleet 1", "eu-north", "standard",
        IsOnline: true, shards[(group * shardsPerGroup) + shard].Count, ShardCapacity);

    private void Tell(DirectoryLoadPlayer player, PlayReport report)
    {
        // The process that served the player. The other one hears of nothing.
        var process = processes[(player.Group * ProcessesPerGroup) + (player.Number / Count % ProcessesPerGroup)];
        if (process.Add(report))
        {
            traffic.Start(0, () => ReportPlaysAsync(process));
        }
    }

    // In batches while there is something to report, as SimulationPlayReporter does. What the directory
    // did not take comes again.
    private async Task ReportPlaysAsync(Process process)
    {
        while (process.Next(ReportBatch) is { Length: > 0 } batch && !traffic.IsStopping)
        {
            // One report for each play, how it stands now.
            var reports = batch.GroupBy(report => report.Play.PlayId).Select(play => play.Last()).ToArray();
            var ended = reports.Where(report => report.State == PlayState.Ended).ToArray();
            var isPreviewed = ended.Length == 0 || await CallAsync("preview-report", LoadClock.Now, ct => process.Directory.ReportPreviewsAsync(
                IdOf(process.Group),
                [.. ended.Select(report => DirectoryLoadData.PreviewOf(byCharacter[report.Play.CharacterId], DateTime.UtcNow))], ct));
            var taken = isPreviewed
                ? await traffic.CallNowAsync("play-report", ct => process.Directory.ReportAsync(IdOf(process.Group), reports, ct)) : null;
            if (!process.Take(batch, taken?.ToHashSet() ?? []))
            {
                await Task.Delay(TimeSpan.FromSeconds(RetrySeconds));
            }
        }
    }

    private async Task ReadNotesAsync(Process process, long due)
    {
        var notes = await traffic.CallAsync("notes", due, due, ct => process.Directory.ReadAsync(IdOf(process.Group), [], NoteBatch, ct));
        if (notes is { Count: > 0 })
        {
            await CallAsync("notes-confirm", LoadClock.Now,
                ct => process.Directory.ConfirmAsync(IdOf(process.Group), [.. notes.Select(note => note.Id)], ct));
        }
    }

    // A worker's players, for whom the directory says which logins have ended.
    private async Task ReportPlayingLoginsAsync(int shard, long due)
    {
        var process = processes[(shard / shardsPerGroup * ProcessesPerGroup) + (shard % ProcessesPerGroup)];
        DirectoryLoadPlayer[] players;
        lock (shards[shard])
        {
            players = [.. shards[shard]];
        }

        var logins = players
            .Select(player => player.Playing is { } play ? new PlayingLogin(player.AccountId, play.SessionId, 0) : null)
            .OfType<PlayingLogin>().ToArray();
        if (logins.Length == 0)
        {
            return;
        }

        var answers = await traffic.CallAsync("playing-logins", due, due,
            ct => process.Directory.ReportPlayingLoginsAsync(IdOf(process.Group), logins, ct));
        if (answers is null)
        {
            return;
        }

        // A login may end once its player has left the World, and not before.
        if (answers.Count != logins.Length
            || answers.FirstOrDefault(answer => answer.EndReason is not null
                && byAccount[answer.AccountId].Playing?.SessionId == answer.AccountSessionId) is not null)
        {
            throw new InvalidDataException(
                $"The directory answered about {answers.Count} of {logins.Length} playing logins, or said that one of them had ended.");
        }
    }

    private async Task<bool> CallAsync(string kind, long due, Func<CancellationToken, Task> call) =>
        await traffic.CallAsync<object>(kind, due, due, async ct =>
        {
            await call(ct);
            return true;
        }) is not null;

    // One GameService process of a group, with the plays that the directory has not taken yet.
    private sealed class Process(int group, ServiceConnection connection, DirectoryClient directory)
    {
        private readonly List<PlayReport> reports = [];
        private bool reporting;

        public int Group { get; } = group;
        public ServiceConnection Connection { get; } = connection;
        public DirectoryClient Directory { get; } = directory;

        public int Waiting
        {
            get
            {
                lock (reports)
                {
                    return reports.Count;
                }
            }
        }

        // Whether nobody reports yet.
        public bool Add(PlayReport report)
        {
            lock (reports)
            {
                reports.Add(report);
                return !reporting && (reporting = true);
            }
        }

        public PlayReport[] Next(int count)
        {
            lock (reports)
            {
                reporting = reports.Count > 0;
                return [.. reports.Take(count)];
            }
        }

        // Whether everything was taken.
        public bool Take(PlayReport[] batch, HashSet<Guid> taken)
        {
            lock (reports)
            {
                var done = batch.Where(report => taken.Contains(report.Play.PlayId)).ToHashSet(ReferenceEqualityComparer.Instance);
                return reports.RemoveAll(done.Contains) == batch.Length;
            }
        }
    }

    // Public because DispatchProxy derives from it.
    public class NotPartOfTheLoad : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw NotAsked();
    }
}
