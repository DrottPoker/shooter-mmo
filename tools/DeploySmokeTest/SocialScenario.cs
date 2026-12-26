using System.Diagnostics;
using System.Net.Security;
using System.Security.Cryptography;

namespace Mmorpg.Tools.DeploySmokeTest;

// Four players who are all friends and write to each other all the time, while the instances of
// SocialService stop, are killed, and come back one at a time. The proxy divides them over the
// instances. It prints WRITING once everyone sees everyone online, runs until the caller makes the stop
// file, and then every letter must have arrived once and been read, with everyone online again. When
// an instance is back nobody returns to it by itself, so two of them reconnect when the caller makes the
// spread file, which is deleted once everyone is online again.
public sealed class SocialScenario(
    SmokeOptions options, StackApi api, RemoteCertificateValidationCallback trust, SmokeReport report, TextWriter output)
{
    public const string WritingMarker = "WRITING";
    public const string SpreadSuffix = ".spread";
    private const int Players = 4;

    // One letter a second is what a player may write for long.
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(1500);
    private const string PasswordAlphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await report.StepAsync("social", () => PlayAsync(cancellationToken));
    }

    private async Task PlayAsync(CancellationToken cancellationToken)
    {
        var stopFile = options.StopFile
            ?? throw new SmokeException("social needs --stop-file, which tells it that the caller is done.");
        var players = new List<SocialPlayer>();
        for (var index = 0; index < Players; index++)
        {
            var account = await api.RegisterAsync(
                $"social{index}.{options.RunId}@example.test",
                $"social{index}{options.RunId}",
                RandomNumberGenerator.GetString(PasswordAlphabet, 24),
                cancellationToken);
            var character = await api.CreateCharacterAsync(
                account.SessionToken, $"Social{(char)('A' + index)}{options.RunId}", cancellationToken);
            players.Add(new SocialPlayer(api, trust, account, character.Name));
        }

        using var running = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var writing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var connections = players.Select(player => player.RunAsync(running.Token)).ToArray();
        try
        {
            await UntilAsync(() => players.All(player => player.IsConnected), 30, "everyone connected", cancellationToken);
            await BefriendAsync(players, cancellationToken);
            output.WriteLine(WritingMarker);
            output.Flush();

            var writers = players.Select((player, index) => WriteAsync(player, players, index, writing.Token)).ToArray();
            var deadline = Stopwatch.GetTimestamp() + (long)(options.Timeout.TotalSeconds * Stopwatch.Frequency);
            while (!File.Exists(stopFile) && Stopwatch.GetTimestamp() < deadline)
            {
                if (File.Exists(stopFile + SpreadSuffix))
                {
                    await SpreadAsync(players, cancellationToken);
                    File.Delete(stopFile + SpreadSuffix);
                }

                await Task.Delay(250, cancellationToken);
            }

            report.Check(
                "wrote to the end",
                File.Exists(stopFile),
                $"the caller ended the letters, not the limit of {options.Timeout.TotalSeconds:0} s");
            await writing.CancelAsync();
            await Task.WhenAll(writers).WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            await FinishAsync(players, cancellationToken);
        }
        finally
        {
            await running.CancelAsync();
            await Task.WhenAll(connections).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private static async Task BefriendAsync(List<SocialPlayer> players, CancellationToken cancellationToken)
    {
        for (var first = 0; first < players.Count; first++)
        {
            for (var second = first + 1; second < players.Count; second++)
            {
                var (from, to) = (players[first], players[second]);
                await from.RequestAsync(to, cancellationToken);
                await UntilAsync(() => to.RowOf(from) is not null, 10, $"{to.Name} has the request of {from.Name}", cancellationToken);
                await to.AcceptAsync(to.RowOf(from)!.Id, cancellationToken);
            }
        }

        await UntilAsync(() => AllOnline(players), 15, "everyone sees everyone online", cancellationToken);
    }

    // One at a time, because the proxy sends each to the instance that has the fewest then.
    private static async Task SpreadAsync(List<SocialPlayer> players, CancellationToken cancellationToken)
    {
        foreach (var player in players.Take(Players / 2))
        {
            var before = player.Connections;
            player.Reconnect();
            await UntilAsync(() => player.Connections > before && player.IsConnected, 30, $"{player.Name} connected again", cancellationToken);
        }

        await UntilAsync(() => AllOnline(players), 15, "everyone sees everyone online", cancellationToken);
    }

    // Finishes the letter that it began.
    private static async Task WriteAsync(
        SocialPlayer player, List<SocialPlayer> players, int index, CancellationToken stop)
    {
        for (var number = 0; !stop.IsCancellationRequested; number++)
        {
            var friend = players[(index + 1 + (number % (players.Count - 1))) % players.Count];
            await player.WriteAsync(friend, $"{player.Name} letter {number}", CancellationToken.None);
            await Task.Delay(Interval, stop).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private async Task FinishAsync(List<SocialPlayer> players, CancellationToken cancellationToken)
    {
        var confirmed = players.SelectMany(player => player.Confirmed).ToArray();
        await ReachedAsync(
            "every letter arrived",
            () => confirmed.Except(players.SelectMany(player => player.Received.Values)).Any() is false,
            30,
            () => $"{players.Sum(player => player.Received.Count)} of {confirmed.Length} letters",
            cancellationToken);
        var received = players.SelectMany(player => player.Received.Values).ToArray();
        report.Check(
            "no letter twice",
            confirmed.Length > 0 && received.Length == received.Distinct().Count(),
            $"{received.Length} letters with {received.Distinct().Count()} texts");
        await ReachedAsync(
            "everyone online again",
            () => AllOnline(players),
            30,
            () => string.Join(", ", players.Select(player => $"{player.Name} connected {player.Connections} times")),
            cancellationToken);

        var unread = new List<string>();
        foreach (var player in players)
        {
            foreach (var friend in players.Where(friend => friend != player))
            {
                var read = false;
                for (var attempt = 0; attempt < 10 && !read; attempt++)
                {
                    read = await player.SeesReadAsync(friend, cancellationToken);
                    if (!read)
                    {
                        await Task.Delay(500, cancellationToken);
                    }
                }

                if (!read)
                {
                    unread.Add($"{player.Name} to {friend.Name}");
                }
            }
        }

        report.Check(
            "every receipt arrived",
            unread.Count == 0,
            unread.Count == 0 ? "the newest letters of every pair are read" : $"not read: {string.Join(", ", unread)}");
        var longest = players.Max(player => player.LongestAway);
        report.Check(
            "nobody away for long",
            longest < options.LongestAway,
            $"the longest without a connection was {longest.TotalSeconds:0.0} s, and {options.LongestAway.TotalSeconds:0} s is too long");
    }

    private static bool AllOnline(List<SocialPlayer> players)
    {
        return players.All(player => players.All(friend => friend == player || player.SeesOnline(friend)));
    }

    private async Task ReachedAsync(
        string check, Func<bool> reached, int seconds, Func<string> detail, CancellationToken cancellationToken)
    {
        report.Check(check, await WaitAsync(reached, seconds, cancellationToken), detail());
    }

    private static async Task UntilAsync(Func<bool> reached, int seconds, string what, CancellationToken cancellationToken)
    {
        if (!await WaitAsync(reached, seconds, cancellationToken))
        {
            throw new SmokeException($"Not within {seconds} s: {what}.");
        }
    }

    private static async Task<bool> WaitAsync(Func<bool> reached, int seconds, CancellationToken cancellationToken)
    {
        for (var waited = Stopwatch.StartNew(); !reached(); await Task.Delay(100, cancellationToken))
        {
            if (waited.Elapsed.TotalSeconds > seconds)
            {
                return false;
            }
        }

        return true;
    }
}
