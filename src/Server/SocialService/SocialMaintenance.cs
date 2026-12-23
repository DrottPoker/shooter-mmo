using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

internal sealed class SocialMaintenance(SocialHub hub, SocialStore store, GameGateway game,
    ILogger<SocialMaintenance> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ChangesAsync(stoppingToken), ChecksAsync(stoppingToken), FiltersAsync(stoppingToken),
            RetentionAsync(stoppingToken));

    // One request for all connections. GameService names a change until it is confirmed, so the
    // exchange after a missed one, or after a restart of either service, brings it all.
    private async Task ChangesAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try
            {
                bool more;
                do
                {
                    var confirmed = hub.Confirmations();
                    var sent = Environment.TickCount64;
                    more = hub.Learn(await game.ChangesAsync(confirmed, ct), confirmed, sent);
                }
                while (more);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Social changes missed ({Failure})", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task ChecksAsync(CancellationToken ct)
    {
        var pending = new List<Task>();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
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
            result = await game.ValidateAsync(batch.Select(p => p.Account.SessionId).ToArray(), ct);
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
                    if (await game.PublishAsync(filter, token))
                    {
                        await store.AcknowledgeAsync(filter, token);
                        await hub.ReloadAsync(filter.AccountId, token);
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
                await store.PurgeMailAsync(ct);
                foreach (var id in await store.ExpireAsync(ct))
                {
                    await hub.ReloadAsync(id, ct);
                }
            }
            catch (Exception error)
            {
                log.LogWarning("Request cleanup pending retry ({Failure})", error.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
