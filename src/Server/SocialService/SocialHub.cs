using System.Net.WebSockets;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// One instance. Account locks serialize a roster change with sign-in and sign-out.
// The registry lock protects only local state, never a database or network wait.
internal sealed partial class SocialHub(SocialStore store, GameGateway game)
{
    private readonly Lock sync = new();
    private readonly Dictionary<Guid, SocialPeer> peers = [];
    private readonly Dictionary<Guid, Budget> limits = [];
    private readonly SemaphoreSlim[] locks = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1)).ToArray();

    private sealed class Budget(long now)
    {
        public long LastTicket { get; set; }
        public long Window { get; set; } = now;
        public long Disconnected { get; set; }
        public int Commands { get; set; }
        public int MailCommands { get; set; }
        public Queue<(Guid Friend, long At)> Invitations { get; } = new();
        public int Lookups { get; set; }
    }

    private static int Stripe(Guid id) => id.GetHashCode() & 255;

    private async Task LockedAsync(Guid first, Guid second, Func<Task> work, CancellationToken ct)
    {
        int a = Math.Min(Stripe(first), Stripe(second)), b = Math.Max(Stripe(first), Stripe(second));
        await locks[a].WaitAsync(ct);
        try
        {
            if (a != b)
            {
                await locks[b].WaitAsync(ct);
            }

            try
            {
                await work();
            }
            finally
            {
                if (a != b)
                {
                    locks[b].Release();
                }
            }
        }
        finally
        {
            locks[a].Release();
        }
    }

    public async Task<SocialPeer?> AttachAsync(SocialAccount account, long verified, CancellationTokenSource lifetime, int version = 1)
    {
        SocialPeer? peer = null;
        await LockedAsync(account.AccountId, account.AccountId, async () =>
        {
            var profile = await store.LoadAsync(account.AccountId, lifetime.Token);
            lock (sync)
            {
                var id = account.AccountId;
                if (!limits.TryGetValue(id, out var budget))
                {
                    limits.Add(id, budget = new Budget(verified));
                }

                if (account.Generation <= budget.LastTicket || Environment.TickCount64 - verified >= 45_000)
                {
                    return;
                }

                budget.LastTicket = account.Generation;
                if (peers.TryGetValue(id, out var old))
                {
                    old.Close();
                }

                peer = new SocialPeer(account, profile, verified, lifetime, version);
                peers[id] = peer;
                peer.Wake();
                Broadcast(peer);
            }
        }, lifetime.Token);
        return peer;
    }

    public Task DetachAsync(SocialPeer peer) => LockedAsync(peer.Id, peer.Id, async () =>
    {
        lock (sync)
        {
            if (!Current(peer))
            {
                return;
            }

            peers.Remove(peer.Id);
            limits[peer.Id].Disconnected = Environment.TickCount64;
            if (peer.Invisible)
            {
                return;
            }

            Broadcast(peer, DateTime.UtcNow);
        }

        await store.SeenAsync(peer.Id, CancellationToken.None);
    }, CancellationToken.None);

    private bool Current(SocialPeer peer) => peers.GetValueOrDefault(peer.Id) == peer;

    private void Broadcast(SocialPeer source, DateTime? hiddenAt = null)
    {
        foreach (var edge in source.Friends)
        {
            if (peers.TryGetValue(edge.Other, out var friend))
            {
                if (hiddenAt is not null)
                {
                    var contacts = friend.Profile.Contacts;
                    var index = Array.FindIndex(contacts, item => item.Id == edge.Id);
                    if (index >= 0)
                    {
                        contacts[index] = contacts[index] with { LastVisible = hiddenAt };
                    }
                }

                friend.PresenceChanged(edge.Id);
            }
        }
    }

    public Task? Send(SocialPeer peer, WebSocket socket, CancellationToken ct)
    {
        lock (sync)
        {
            return Current(peer) && !peer.Closed && !peer.ChangingContacts ? peer.Send(socket, peers, ct) : null;
        }
    }

    public async Task HandleAsync(SocialPeer peer, Intent intent, CancellationToken ct)
    {
        var mail = peer.SupportsMail && intent.Action is "inbox" or "history" or "audience" or "mute"
            or "send" or "delivered" or "read";
        var lookup = intent.Action is "request" or "block" && intent.Id == Guid.Empty;
        var now = Environment.TickCount64;
        Contact? contact;
        string? sender = null;
        lock (sync)
        {
            if (!Current(peer) || peer.Closed)
            {
                return;
            }

            var budget = limits[peer.Id];
            if (now - budget.Window >= 60_000)
            {
                budget.Window = now;
                budget.Commands = budget.MailCommands = budget.Lookups = 0;
            }

            if (mail && ++budget.MailCommands > 360)
            {
                peer.Close();
                return;
            }

            if (!mail && (++budget.Commands > 60 || (lookup && ++budget.Lookups > 12)))
            {
                peer.Notify("limited");
                return;
            }

            if (intent.Action == "hint")
            {
                peer.NextCheck = Math.Min(peer.NextCheck, Math.Max(now, peer.LastHint + 2_000));
                peer.LastHint = now;
                return;
            }

            if (intent.Action == "activity")
            {
                var away = intent.Value == "away";
                if (peer.Away != away)
                {
                    peer.Away = away;
                    Broadcast(peer);
                }

                return;
            }

            contact = peer.Profile.Contacts.FirstOrDefault(c => c.Id == intent.Id);
        }

        if (peer.SupportsInvites && intent.Action is "inviteShard" or "acceptShard" or "declineShard")
        {
            await HandleInvitationAsync(peer, intent, contact, ct);
            return;
        }

        if (mail)
        {
            await MailAsync(peer, intent, ct);
            return;
        }

        if (intent.Action == "visibility" && intent.Value is "visible" or "dnd" or "invisible")
        {
            await LockedAsync(peer.Id, peer.Id, async () =>
            {
                await store.SetVisibilityAsync(peer.Id, intent.Value, ct);
                lock (sync)
                {
                    var hide = !peer.Invisible && intent.Value == "invisible";
                    peer.Profile = peer.Profile with { Visibility = intent.Value };
                    peer.Wake();
                    Broadcast(peer, hide ? DateTime.UtcNow : null);
                }
            }, ct);
            return;
        }

        SocialCharacter? target = null;
        if (lookup && intent.Value?.Trim() is { Length: > 0 and <= 48 } name)
        {
            try
            {
                target = await game.LookupAsync(name, ct);
                if (intent.Action == "request")
                {
                    // A name can be created or retired between periodic checks.
                    var accounts = await game.ValidateAsync([peer.Account.SessionId], ct);
                    if (accounts.SingleOrDefault() is not { } current || current.AccountId != peer.Id)
                    {
                        peer.Close();
                        return;
                    }

                    sender = current.Character ?? current.Names.FirstOrDefault();
                }
            }
            catch (Exception failure) when (!ct.IsCancellationRequested &&
                failure is HttpRequestException or OperationCanceledException)
            {
                target = null;
            }
        }
        else if (contact is not null && (intent.Action is "remove" or "accept" or "unblock"
            || (intent.Action == "block" && contact.Kind != "block")))
        {
            target = new SocialCharacter(contact.Other, contact.Name);
        }

        if (target is null)
        {
            lock (sync)
            {
                peer.Notify("unavailable");
            }

            return;
        }

        await LockedAsync(peer.Id, target.AccountId, async () =>
        {
            SocialPeer? other;
            lock (sync)
            {
                if (!Current(peer) || peer.Closed)
                {
                    return;
                }

                // Suppress both writers until a removal or block has replaced both views.
                peer.ChangingContacts = true;
                other = peers.GetValueOrDefault(target.AccountId);
                if (other is not null)
                {
                    other.ChangingContacts = true;
                }
            }

            try
            {
                if (!await store.ChangeAsync(peer.Id, intent.Action, intent.Id, target, sender, ct))
                {
                    lock (sync)
                    {
                        peer.Notify("unavailable");
                    }

                    return;
                }

                await ReloadLockedAsync(peer.Id);
                await ReloadLockedAsync(target.AccountId);
            }
            catch
            {
                // A failed commit or reload has an unknown outcome. Reconnect for a snapshot.
                peer.Close();
                other?.Close();
                throw;
            }
            finally
            {
                lock (sync)
                {
                    peer.ChangingContacts = false;
                    peer.Wake();
                    if (other is not null)
                    {
                        other.ChangingContacts = false;
                        other.Wake();
                    }
                }
            }
        }, ct);
    }

    public Task ReloadAsync(Guid id, CancellationToken ct) =>
        LockedAsync(id, id, () => ReloadLockedAsync(id), ct);

    private async Task ReloadLockedAsync(Guid id)
    {
        SocialPeer? peer;
        lock (sync)
        {
            if (!peers.TryGetValue(id, out peer))
            {
                return;
            }
        }

        try
        {
            var profile = await store.LoadAsync(id, CancellationToken.None);
            lock (sync)
            {
                peer.Profile = profile;
                peer.Wake();
            }
        }
        catch
        {
            peer.Close();
            throw;
        }
    }

    public SocialPeer[] Due(long now, int count)
    {
        lock (sync)
        {
            var due = new List<SocialPeer>(count);
            foreach (var peer in peers.Values)
            {
                peer.PruneOffers(peers, now);
                if (now - peer.Verified >= 45_000)
                {
                    peer.Close();
                }
                else if (due.Count < count && !peer.Closed && !peer.Checking && peer.NextCheck <= now)
                {
                    peer.Checking = true;
                    peer.NextCheck = now + 15_000;
                    due.Add(peer);
                }
            }

            foreach (var (id, budget) in limits)
            {
                if (!peers.ContainsKey(id) && now - budget.Disconnected > 60_000)
                {
                    limits.Remove(id);
                }
            }

            return due.ToArray();
        }
    }

    public void Apply(SocialPeer[] batch, SocialAccount[]? results, long sent)
    {
        var bySession = results?.ToDictionary(r => r.SessionId);
        lock (sync)
        {
            foreach (var peer in batch)
            {
                if (!Current(peer) || peer.Closed || sent < peer.Verified)
                {
                    continue;
                }

                peer.Checking = false;
                var before = peer.Account;
                var current = bySession?.GetValueOrDefault(before.SessionId);
                if (Environment.TickCount64 - peer.Verified >= 45_000 ||
                    (bySession is not null && current?.AccountId != peer.Id))
                {
                    peer.Close();
                    continue;
                }

                var changed = peer.Known != (current is not null) || before.Character != current?.Character
                    || before.Shard != current?.Shard || before.ShardId != current?.ShardId;
                peer.Known = current is not null;
                if (current is not null)
                {
                    peer.Verified = sent;
                    peer.Account = current;
                    if (peer.SupportsMail && (before.ChatMutedUntil != current.ChatMutedUntil
                        || before.Character != current.Character || !before.Names.SequenceEqual(current.Names)))
                    {
                        peer.Wake();
                    }
                }

                if (changed)
                {
                    peer.Wake();
                    Broadcast(peer);
                }
            }
        }
    }
}
