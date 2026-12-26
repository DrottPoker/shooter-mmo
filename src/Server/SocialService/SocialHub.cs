using System.Net.WebSockets;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// The connections of this instance. Account locks serialize what one account and its friends do here, and
// the database does it across instances. The registry lock protects only local state, never a database or
// network wait.
internal sealed partial class SocialHub(SocialStore store, DirectoryGateway directory)
{
    // How long a connection is trusted after DirectoryService last vouched for it, and its place shown.
    internal const long TrustedFor = 45_000;
    internal const long PlacedFor = 15_000;

    // The regular check only finds what no change named, such as an account session that ran out.
    // Rounded up to whole slots, so many connections share one request.
    internal const long RegularCheck = 600_000;
    private const long CheckSlot = 10_000;
    private const long RetryCheck = 2_000;

    private readonly Lock sync = new();
    private readonly Registry registry = new();
    private readonly Dictionary<Guid, Budget> limits = [];
    private readonly SemaphoreSlim[] locks = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1)).ToArray();

    private sealed class Budget(long now)
    {
        public long LastTicket { get; set; }
        public long Window { get; set; } = now;
        public long Disconnected { get; set; }
        public int Commands { get; set; }
        public int MailCommands { get; set; }
        public int Lookups { get; set; }
    }

    // When the last exchange of changes that left none behind was sent. It vouches for every
    // connection without a change that waits for its check.
    private long exchanged = Environment.TickCount64;
    private bool lost;
    private readonly Dictionary<Guid, long> confirmations = [];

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

    // The connection is known here before it is in the database, so no note about it is missed, and it
    // takes the place of an older one only when it is ready.
    public async Task<SocialPeer?> AttachAsync(SocialAccount account, long verified, CancellationTokenSource lifetime, int version = 1)
    {
        SocialPeer? attached = null;
        await LockedAsync(account.AccountId, account.AccountId, async () =>
        {
            var id = account.AccountId;
            var peer = new SocialPeer(account, new Profile("visible", false, []), verified, lifetime, version)
            { BlockRevision = account.BlockRevision };
            lock (sync)
            {
                if (!limits.TryGetValue(id, out var budget))
                {
                    limits.Add(id, budget = new Budget(verified));
                }

                if (account.Generation <= budget.LastTicket || Environment.TickCount64 - verified >= TrustedFor)
                {
                    return;
                }

                budget.LastTicket = account.Generation;
                registry.Joining[id] = peer;
            }

            var ready = false;
            try
            {
                if (await store.RegisterAsync(peer.Connection, account, version, lifetime.Token))
                {
                    await LoadAsync(peer).WaitAsync(lifetime.Token);
                    ready = true;
                }
            }
            finally
            {
                lock (sync)
                {
                    registry.Joining.Remove(id);
                    if (ready && !peer.Closed)
                    {
                        Enter(peer);
                        attached = peer;
                    }
                    else
                    {
                        peer.Close();
                        registry.Unwatch(peer);
                        leaving[peer.Connection] = id;

                        // An older connection here may have lost its row to this one.
                        wanted.Add(id);
                    }
                }
            }
        }, lifetime.Token);
        return attached;
    }

    private void Enter(SocialPeer peer)
    {
        if (registry.Peers.TryGetValue(peer.Id, out var old))
        {
            old.Close();
            registry.Unwatch(old);
        }

        peer.Saved = peer.ToPresence();
        peer.Since = looks;
        peer.Place(peer.Answered, registry.OnlineShards);
        registry.Peers[peer.Id] = peer;
        registry.Forget(peer.Id);
        untold.Add(peer.Id);

        // A newer connection on another instance may have replaced this one while it loaded.
        wanted.Add(peer.Id);
        peer.Wake();
        Broadcast(peer);
    }

    // The database hears of it with the next flush.
    public void Detach(SocialPeer peer)
    {
        lock (sync)
        {
            leaving[peer.Connection] = peer.Id;
            registry.Unwatch(peer);
            if (!Current(peer))
            {
                return;
            }

            registry.Peers.Remove(peer.Id);
            wanted.Add(peer.Id);
            limits[peer.Id].Disconnected = Environment.TickCount64;
            if (!peer.Invisible)
            {
                Tell(peer, DateTime.UtcNow);
            }
        }
    }

    // Loads the contacts and reads the friends. The caller holds the registry lock or has a peer that
    // nobody else loads. It ends in a closed connection or a profile from after the call.
    private Task LoadAsync(SocialPeer peer)
    {
        lock (sync)
        {
            peer.Loads++;
            if (peer.Loading is null)
            {
                peer.Holds++;
                peer.Loading = Task.Run(() => LoadLatestAsync(peer));
            }

            return peer.Loading;
        }
    }

    private async Task LoadLatestAsync(SocialPeer peer)
    {
        try
        {
            while (true)
            {
                int load;
                lock (sync)
                {
                    load = peer.Loads;
                }

                var profile = await store.LoadAsync(peer.Id, CancellationToken.None, peer.BlockRevision);
                peer.BlockRevision = null;
                Guid[] unread = [];
                lock (sync)
                {
                    // Never shows what a change since then replaced, such as a player who turned invisible.
                    if (peer.Loads != load)
                    {
                        continue;
                    }

                    peer.Profile = profile;
                    if (registry.Of(peer.Id).Contains(peer))
                    {
                        unread = registry.Watch(peer);
                        urgent.UnionWith(unread);
                    }
                }

                await LookAsync(unread, []);
                lock (sync)
                {
                    if (peer.Loads == load)
                    {
                        Loaded(peer);
                        return;
                    }
                }
            }
        }
        catch (Exception)
        {
            // It reconnects for a snapshot. The loops log a database that is away.
            peer.Close();
            lock (sync)
            {
                Loaded(peer);
            }
        }
    }

    private static void Loaded(SocialPeer peer)
    {
        peer.Loading = null;
        peer.Holds--;
        peer.Wake();
    }

    private bool Current(SocialPeer peer) => registry.Peers.GetValueOrDefault(peer.Id) == peer;

    // Shows a change to the friends here at once, and to the other instances with the next flush.
    private void Broadcast(SocialPeer source)
    {
        Tell(source);
        if (source.ToPresence() != source.Saved)
        {
            unsaved[source.Id] = source;
        }
    }

    private void Tell(SocialPeer source, DateTime? hiddenAt = null)
    {
        foreach (var edge in source.Friends)
        {
            if (registry.Peers.TryGetValue(edge.Other, out var friend))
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
            return Current(peer) && !peer.Closed && peer.Holds == 0 ? peer.Send(socket, registry, ct) : null;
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
                if (!await store.SetVisibilityAsync(peer.Id, intent.Value, ct, peer.Connection))
                {
                    peer.Close();
                    return;
                }

                lock (sync)
                {
                    var hide = !peer.Invisible && intent.Value == "invisible";
                    peer.Profile = peer.Profile with { Visibility = intent.Value };
                    peer.Loads++;
                    peer.Wake();
                    Tell(peer, hide ? DateTime.UtcNow : null);
                    untold.Add(peer.Id);
                }
            }, ct);
            return;
        }

        SocialCharacter? target = null;
        if (lookup && intent.Value?.Trim() is { Length: > 0 and <= 48 } name)
        {
            try
            {
                target = await directory.LookupAsync(name, ct);
                if (intent.Action == "request")
                {
                    // A name can be created or retired between periodic checks.
                    var accounts = await directory.ValidateAsync([peer.Account.SessionId], ct);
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
                peer.Holds++;
                other = registry.Peers.GetValueOrDefault(target.AccountId);
                if (other is not null)
                {
                    other.Holds++;
                }
            }

            try
            {
                if (!await store.ChangeAsync(peer.Id, intent.Action, intent.Id, target, sender, ct, peer.Connection))
                {
                    lock (sync)
                    {
                        peer.Notify("unavailable");
                    }

                    return;
                }

                await Task.WhenAll(ReloadAsync(peer.Id), ReloadAsync(target.AccountId));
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
                    peer.Holds--;
                    peer.Wake();
                    if (other is not null)
                    {
                        other.Holds--;
                        other.Wake();
                    }
                }
            }
        }, ct);
    }

    // Loads the contacts of the account's connections here. Another instance has a note of its own.
    public Task ReloadAsync(Guid id)
    {
        lock (sync)
        {
            return Task.WhenAll(registry.Of(id).ToArray().Select(LoadAsync));
        }
    }

    // The changes to confirm with the next exchange.
    public bool HasConfirmations
    {
        get
        {
            lock (sync)
            {
                return confirmations.Count > 0;
            }
        }
    }

    public SocialAccountChange[] Confirmations()
    {
        lock (sync)
        {
            return confirmations.Take(SocialChanges.MaximumChanges)
                .Select(change => new SocialAccountChange(change.Key, change.Value)).ToArray();
        }
    }

    // Applies an exchange that was sent at the given time. A change is only a reason to check the
    // account's connection at once: the check answers what is true now, and confirms the change.
    // Returns whether the answer was full, so DirectoryService may know of more changes. With several
    // instances, here names the accounts whose connection this one has.
    public bool Learn(SocialChanges answer, SocialAccountChange[] confirmed, long sent, IReadOnlySet<Guid>? here = null)
    {
        lock (sync)
        {
            foreach (var change in confirmed)
            {
                if (confirmations.GetValueOrDefault(change.AccountId) == change.Revision)
                {
                    confirmations.Remove(change.AccountId);
                }
            }

            foreach (var change in answer.Changes)
            {
                if (here?.Contains(change.AccountId) == false || !registry.Peers.TryGetValue(change.AccountId, out var peer))
                {
                    // A connection that registers from now on makes a check of its own.
                    confirmations[change.AccountId] = change.Revision;
                }
                else
                {
                    Doubt(peer, change.Revision, sent);
                }
            }

            var complete = answer.Changes.Length < SocialChanges.MaximumChanges;
            if (complete)
            {
                exchanged = Math.Max(exchanged, sent);
            }

            var online = answer.OnlineShards.ToHashSet(StringComparer.Ordinal);
            var shardsChanged = registry.OnlineShards?.SetEquals(online) != true;
            registry.OnlineShards = online;
            if (shardsChanged)
            {
                registry.PlacesChanged();
            }

            foreach (var peer in shardsChanged || (lost && complete) ? registry.Peers.Values.ToArray() : [])
            {
                var known = peer.Known || (complete && peer.Change == 0);
                if (peer.Place(peer.Answered, online) | (known != peer.Known))
                {
                    peer.Known = known;
                    peer.Wake();
                    Broadcast(peer);
                }
            }

            lost &= !complete;
            return !complete;
        }
    }

    private void Doubt(SocialPeer peer, long revision, long now)
    {
        if (peer.Change != revision)
        {
            peer.Verified = VerifiedAt(peer);
            peer.Change = revision;
            peer.NextCheck = now;
        }
    }

    // When DirectoryService last vouched for the connection.
    private long VerifiedAt(SocialPeer peer) => peer.Change == 0 ? Math.Max(peer.Verified, exchanged) : peer.Verified;

    public SocialPeer[] Due(long now, int count)
    {
        lock (sync)
        {
            var due = new List<SocialPeer>(count);
            lost |= now - exchanged >= PlacedFor;
            foreach (var peer in registry.Peers.Values)
            {
                peer.PruneOffers(registry, now);
                var age = now - VerifiedAt(peer);
                if (age >= TrustedFor)
                {
                    peer.Close();
                    continue;
                }

                if (age >= PlacedFor && peer.Known)
                {
                    peer.Known = false;
                    peer.Wake();
                    Broadcast(peer);
                }

                if (due.Count < count && !peer.Closed && !peer.Checking && peer.NextCheck <= now)
                {
                    peer.Checking = true;
                    peer.CheckedChange = peer.Change;
                    peer.NextCheck = (((now + RegularCheck) / CheckSlot) + 1) * CheckSlot;
                    due.Add(peer);
                }
            }

            foreach (var (id, budget) in limits)
            {
                if (!registry.Peers.ContainsKey(id) && !registry.Joining.ContainsKey(id) && now - budget.Disconnected > 60_000)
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
                peer.Checking = false;
                if (!Current(peer) || peer.Closed)
                {
                    continue;
                }

                // A failed check leaves the change waiting. The place turns unknown once it is too
                // old, as for every connection that nobody vouches for.
                if (bySession is null)
                {
                    peer.NextCheck = Math.Min(peer.NextCheck, sent + RetryCheck);
                    continue;
                }

                var before = peer.Answered;
                var current = bySession.GetValueOrDefault(before.SessionId);
                if (Environment.TickCount64 - VerifiedAt(peer) >= TrustedFor || current?.AccountId != peer.Id)
                {
                    peer.Close();
                    continue;
                }

                peer.Verified = Math.Max(peer.Verified, sent);
                if (peer.CheckedChange != 0)
                {
                    confirmations[peer.Id] = peer.CheckedChange;
                    peer.AnsweredChange = peer.CheckedChange;
                    if (peer.Change == peer.CheckedChange)
                    {
                        peer.Change = 0;
                    }
                }

                var changed = peer.Place(current, registry.OnlineShards) | !peer.Known;
                peer.Known = true;
                if (changed || (peer.SupportsMail && (before.ChatMutedUntil != current.ChatMutedUntil
                    || !before.Names.SequenceEqual(current.Names))))
                {
                    peer.Wake();
                }

                // Also a place in a Shard that does not answer is saved: another instance may know better.
                if (changed)
                {
                    Broadcast(peer);
                }
                else if (peer.ToPresence() != peer.Saved)
                {
                    unsaved[peer.Id] = peer;
                }
            }
        }
    }
}
