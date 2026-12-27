using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

internal sealed class SocialMaintenance(SocialHub hub, SocialStore store, DirectoryGateway directory,
    ILogger<SocialMaintenance> log) : BackgroundService
{
    // Milliseconds between two exchanges, and between two looks at which checks are due.
    private const int ChangesInterval = 2_000;
    private const int CheckInterval = 100;

    // Between two looks at the notes of the other instances, two rounds of notes to them, and two
    // signs of life.
    private const int NotesInterval = 100;
    private const int AliveInterval = 2_000;
    private const int FailedInterval = 1_000;

    // How long one pass of the message clean-up, which runs every minute, may go on.
    private const int MailBudget = 40_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.WhenAll(ChangesAsync(stoppingToken), ChecksAsync(stoppingToken), FiltersAsync(stoppingToken),
                RetentionAsync(stoppingToken), RepeatAsync("Social presence", NotesInterval, hub.FlushAsync, stoppingToken),
                RepeatAsync("Social notes", NotesInterval, ReadAsync, stoppingToken),
                RepeatAsync("Social sign of life", AliveInterval, KeepAliveAsync, stoppingToken),
                RepeatAsync("Social clean-up", AliveInterval, CleanAsync, stoppingToken));
        }
        finally
        {
            // The connections are closed by now. Another instance cleans up what this does not reach.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try
            {
                await hub.QuitAsync(timeout.Token);
            }
            catch (Exception error)
            {
                log.LogWarning("Social instance left without a word ({Failure})", error.GetType().Name);
            }
        }
    }

    // Runs the step again after the interval, or at once while it says that more is left. A failure is
    // logged when it begins and when it ends.
    private async Task RepeatAsync(string name, int interval, Func<CancellationToken, Task<bool>> step, CancellationToken ct)
    {
        var failed = false;
        while (true)
        {
            var more = false;
            try
            {
                more = await step(ct);
                if (failed)
                {
                    log.LogInformation("{Step} works again", name);
                    failed = false;
                }
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                if (!failed)
                {
                    log.LogWarning("{Step} missed ({Failure})", name, error.GetType().Name);
                    failed = true;
                }
            }

            if (!more)
            {
                await Task.Delay(failed ? FailedInterval : interval, ct);
            }
        }
    }

    private async Task<bool> ReadAsync(CancellationToken ct)
    {
        try
        {
            return await hub.ReadAsync(ct);
        }
        catch
        {
            hub.Missed(Environment.TickCount64);
            throw;
        }
    }

    private async Task<bool> KeepAliveAsync(CancellationToken ct)
    {
        if (!await hub.KeepAliveAsync(ct))
        {
            log.LogWarning("The other social instances gave up on this one. It closed its connections and starts over");
        }

        return false;
    }

    private async Task<bool> CleanAsync(CancellationToken ct)
    {
        if (await hub.CleanAsync(ct) is > 0 and var removed)
        {
            log.LogWarning("Removed {Count} connections of a social instance that is gone", removed);
        }

        return false;
    }

    // One request for all connections. DirectoryService names a change until it is confirmed, so the
    // exchange after a missed one, or after a restart of either service, brings it all. An answer
    // that was full may have left changes out, and the next one has room for them only once some
    // are confirmed, which the checks of their connections do. So it goes as soon as one is, and
    // a restart of a whole region is through in seconds instead of 1,000 accounts per interval.
    private async Task ChangesAsync(CancellationToken ct)
    {
        while (true)
        {
            var sent = Environment.TickCount64;
            var full = false;
            try
            {
                var confirmed = hub.Confirmations();
                full = await hub.ExchangeAsync(await directory.ChangesAsync(confirmed, ct), confirmed, sent, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Social changes missed ({Failure})", error.GetType().Name);
            }

            do
            {
                await Task.Delay(full ? CheckInterval : ChangesInterval, ct);
            }
            while (full && !hub.HasConfirmations && Environment.TickCount64 - sent < ChangesInterval);
        }
    }

    private async Task ChecksAsync(CancellationToken ct)
    {
        var pending = new List<Task>();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(CheckInterval));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                pending.RemoveAll(task => task.IsCompleted);
                var now = Environment.TickCount64;
                foreach (var batch in hub.Due(now, (4 - pending.Count) * 250).Chunk(250))
                {
                    pending.Add(CheckAsync(batch, now, ct));
                }
            }
        }
        finally
        {
            await Task.WhenAll(pending);
        }
    }

    private async Task CheckAsync(SocialPeer[] batch, long sent, CancellationToken ct)
    {
        SocialAccount[]? result = null;
        try
        {
            result = await directory.ValidateAsync(batch.Select(p => p.Account.SessionId).ToArray(), ct);
        }
        catch (Exception error)
        {
            log.LogWarning("Social session check missed ({Failure})", error.GetType().Name);
        }

        hub.Apply(batch, result, sent);
    }

    private async Task FiltersAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try
            {
                var filters = await store.PendingAsync(ct);
                await Parallel.ForEachAsync(filters, new ParallelOptions
                {
                    MaxDegreeOfParallelism = 4,
                    CancellationToken = ct
                }, async (filter, token) =>
                {
                    if (await directory.PublishAsync(filter, token))
                    {
                        await store.AcknowledgeAsync(filter, token);
                        await hub.ReloadAsync(filter.AccountId);
                    }
                });
            }
            catch (Exception error)
            {
                log.LogWarning("Block filters pending retry ({Failure})", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task RetentionAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await PurgeMailAsync(ct);
                await store.PurgeOffersAsync(ct);
                foreach (var id in await store.ExpireAsync(ct))
                {
                    await hub.ReloadAsync(id);
                }
            }
            catch (Exception error)
            {
                log.LogWarning("Request cleanup pending retry ({Failure})", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    // Goes on while the batches are full, so the messages of a busy hour are gone 30 days later however
    // many they were.
    private async Task PurgeMailAsync(CancellationToken ct)
    {
        var started = Environment.TickCount64;
        while (await store.PurgeMailAsync(ct))
        {
            if (Environment.TickCount64 - started >= MailBudget)
            {
                log.LogWarning("Old private messages are left after a full clean-up pass");
                return;
            }
        }
    }
}
