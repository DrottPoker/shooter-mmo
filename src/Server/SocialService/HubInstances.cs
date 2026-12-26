using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// What this instance tells the others through the database, and what it learns from them. Every set is a
// list of what is left to do, so a step that failed is simply done again.
internal sealed partial class SocialHub
{
    // How long another instance's counter stands still before it counts as dead, and how long the
    // database may be away before nobody on another instance is shown.
    internal const long DeadAfter = 15_000;
    internal const long CutAfter = 15_000;

    // How old the last sign of life and the last answer of DirectoryService may be in an instance that
    // takes new connections. Before the first of both it takes none.
    internal const long WorksFor = 10_000;

    // Longer than this between two reads, and nothing is known about the counters in between.
    private const long ReadGap = 3_000;
    private const long SweepTime = 60_000;
    private const int Batch = 1_000;

    private readonly Dictionary<Guid, Guid> leaving = [];
    private readonly Dictionary<Guid, SocialPeer> unsaved = [];
    private readonly HashSet<Guid> untold = [];

    // Accounts to look up. A connection waits for the urgent ones.
    private readonly HashSet<Guid> urgent = [];
    private readonly HashSet<Guid> wanted = [];
    private readonly HashSet<Guid> offered = [];

    // Contacts notes that were acted on and are not deleted yet.
    private readonly HashSet<long> taken = [];
    private readonly SemaphoreSlim reading = new(1);
    private long looks;

    private readonly Dictionary<Guid, (long Beat, long Since, bool Dead)> neighbors = [];
    private long[] handled = [];
    private long[] handledChecks = [];
    private long? alive;
    private long? heard;
    private long lastRead = Environment.TickCount64;
    private long lastOrphans = Environment.TickCount64;
    private Guid[] sweep = [];
    private int swept;
    private long sweepStarted;

    // Writes what changed here since the last time. Returns whether more is left than one round takes:
    // what arrived meanwhile waits for the next round, so that a round is worth its cost.
    public async Task<bool> FlushAsync(CancellationToken ct)
    {
        KeyValuePair<Guid, Guid>[] left;
        SocialPeer[] peers;
        SocialPeer.Presence[] changed;
        Guid[] withdrawn;
        lock (sync)
        {
            left = leaving.Take(Batch).ToArray();
            withdrawn = registry.Withdrawn.Take(Batch).ToArray();
        }

        if (left.Length > 0)
        {
            var gone = await store.LeaveAsync(left.Select(pair => pair.Value).Distinct().ToArray(),
                left.Select(pair => pair.Key).ToArray(), ct);
            lock (sync)
            {
                untold.UnionWith(gone);
                foreach (var pair in left)
                {
                    leaving.Remove(pair.Key);
                }
            }
        }

        if (withdrawn.Length > 0)
        {
            await store.WithdrawAsync(withdrawn, ct);
            lock (sync)
            {
                registry.Withdrawn.ExceptWith(withdrawn);
            }
        }

        lock (sync)
        {
            peers = unsaved.Values.Take(Batch).ToArray();
            changed = peers.Where(Current).Select(peer => peer.Saved = peer.ToPresence()).ToArray()!;
            foreach (var peer in peers)
            {
                unsaved.Remove(peer.Id);
            }
        }

        if (changed.Length > 0)
        {
            try
            {
                await store.SavePresenceAsync(changed, ct);
            }
            catch
            {
                lock (sync)
                {
                    foreach (var presence in changed)
                    {
                        if (registry.Peers.TryGetValue(presence.Account, out var peer) && peer.Connection == presence.Connection)
                        {
                            peer.Saved = null;
                            unsaved[peer.Id] = peer;
                        }
                    }
                }

                throw;
            }
        }

        Guid[] news;
        lock (sync)
        {
            untold.UnionWith(changed.Select(presence => presence.Account));
            news = untold.Take(Batch).ToArray();
            untold.ExceptWith(news);
        }

        if (news.Length > 0)
        {
            try
            {
                await store.TellPresenceAsync(news, ct);
            }
            catch
            {
                lock (sync)
                {
                    untold.UnionWith(news);
                }

                throw;
            }
        }

        return Math.Max(Math.Max(left.Length, withdrawn.Length), Math.Max(peers.Length, news.Length)) == Batch;
    }

    // Reads the notes and looks up what they name. Returns whether more notes wait.
    public async Task<bool> ReadAsync(CancellationToken ct)
    {
        const int limit = 500;
        var self = store.Instance;
        var (instances, notes) = await store.NotesAsync(handled, limit, ct);
        var now = Environment.TickCount64;
        Guid[] accounts;
        Guid[] offers;
        lock (sync)
        {
            taken.ExceptWith(handled);
            handled = notes.Select(note => note.Id).ToArray();
            if (self == store.Instance && instances.FirstOrDefault(instance => instance.Id == self) is not { Dead: false })
            {
                // The next beat gives the instance a new id. Until then it has no accounts.
                CloseAll();
            }

            Watch(instances.Where(instance => instance.Id != self).ToArray(), now);
            foreach (var note in notes)
            {
                Take(note, now);
            }

            Sweep(now);
            if (registry.Cut)
            {
                wanted.UnionWith(registry.WatchedAccounts);
                wanted.UnionWith(registry.Peers.Keys);
            }

            accounts = urgent.Union(wanted).ToArray();
            offers = offered.ToArray();
        }

        // Only what waits now: connections that load ask for more all the time.
        // One batch each time, since after an outage that is everybody.
        await LookAsync([], offers);
        foreach (var batch in accounts.Chunk(Batch))
        {
            await LookAsync(batch, []);
        }

        lock (sync)
        {
            registry.SetCut(false);
            lastRead = Environment.TickCount64;
        }

        return notes.Length == limit;
    }

    // After a read that failed.
    public void Missed(long now)
    {
        lock (sync)
        {
            if (now - lastRead >= CutAfter)
            {
                registry.SetCut(true);
            }
        }
    }

    // A counter that nobody could read may have stood still because nobody could write either, so a
    // gap starts the waiting over.
    private void Watch(Neighbor[] instances, long now)
    {
        var gap = now - lastRead > ReadGap;
        foreach (var id in neighbors.Keys.Except(instances.Select(instance => instance.Id)).ToArray())
        {
            neighbors.Remove(id);
        }

        foreach (var instance in instances)
        {
            var same = !gap && neighbors.TryGetValue(instance.Id, out var before) && before.Beat == instance.Beat;
            neighbors[instance.Id] = (instance.Beat, same ? neighbors[instance.Id].Since : now, instance.Dead);
        }

        registry.SetLost(instances.Where(instance => instance.Lost).Select(instance => instance.Id).ToHashSet());
    }

    private void Take(Note note, long now)
    {
        var kind = (NoteKind)note.Kind;
        var unknown = !Enum.IsDefined(kind);
        if (unknown || kind is NoteKind.Presence or NoteKind.Offer)
        {
            wanted.UnionWith(note.Accounts.Where(registry.Concerns));
        }

        if (kind == NoteKind.Offer && note.About is { } offer)
        {
            offered.Add(offer);
        }

        if (unknown || kind == NoteKind.Contacts)
        {
            TakeContacts(note);
        }

        foreach (var peer in unknown || kind is not (NoteKind.Presence or NoteKind.Offer) ? note.Accounts.SelectMany(registry.Of).ToArray() : [])
        {
            if (unknown || kind == NoteKind.Inbox)
            {
                peer.Invalidate();
            }

            if (unknown || kind == NoteKind.Receipts)
            {
                peer.Invalidate(receiptsOnly: true);
            }

            if (unknown)
            {
                peer.NextCheck = now;
            }
        }
    }

    // Once for each note. Every look sees it until it is deleted, and a load that started over each time
    // would never end.
    private void TakeContacts(Note note)
    {
        if (taken.Add(note.Id))
        {
            foreach (var peer in note.Accounts.SelectMany(registry.Of).ToArray())
            {
                _ = LoadAsync(peer);
            }
        }
    }

    // Looks up everyone once a minute, a little at a time, for a note that a crash lost.
    private void Sweep(long now)
    {
        if (swept >= sweep.Length && now - sweepStarted >= SweepTime)
        {
            sweep = registry.WatchedAccounts.Union(registry.Peers.Keys).ToArray();
            swept = 0;
            sweepStarted = now;
        }

        var until = (int)Math.Min(sweep.Length, sweep.Length * (now - sweepStarted + 1_000) / SweepTime);
        for (; swept < until; swept++)
        {
            if (registry.Concerns(sweep[swept]))
            {
                wanted.Add(sweep[swept]);
            }
        }
    }

    // Looks up the given accounts and offers, unless somebody else just did, together with others that wait.
    // One look at a time, so an older answer never replaces a newer one.
    private async Task LookAsync(Guid[] accounts, Guid[] offers)
    {
        while (accounts.Length + offers.Length > 0)
        {
            await reading.WaitAsync();
            try
            {
                Guid[] asked;
                Guid[] askedOffers;
                long look;
                lock (sync)
                {
                    accounts = accounts.Where(account => urgent.Contains(account) || wanted.Contains(account)).ToArray();
                    offers = offers.Where(offered.Contains).ToArray();
                    if (accounts.Length + offers.Length == 0)
                    {
                        return;
                    }

                    // What is asked for from here on waits for the next look, as this one may miss it.
                    asked = accounts.Take(Batch).Concat(urgent.Take(Batch)).Concat(wanted.Take(Batch)).Distinct().Take(Batch).ToArray();
                    askedOffers = offered.ToArray();
                    urgent.ExceptWith(asked);
                    wanted.ExceptWith(asked);
                    offered.Clear();
                    look = ++looks;
                }

                try
                {
                    var (states, stored, contacts) = await store.LookUpAsync(asked, askedOffers, CancellationToken.None);
                    lock (sync)
                    {
                        // A block comes before anything that the blocked friend could see after it.
                        foreach (var note in contacts)
                        {
                            TakeContacts(note);
                        }

                        // A note that was deleted while this look read it is not remembered.
                        taken.IntersectWith(contacts.Select(note => note.Id).Concat(handled));

                        foreach (var state in states)
                        {
                            See(state, look);
                        }

                        foreach (var offer in stored)
                        {
                            Receive(offer);
                        }
                    }
                }
                catch
                {
                    lock (sync)
                    {
                        urgent.UnionWith(asked);
                        offered.UnionWith(askedOffers);
                    }

                    throw;
                }
            }
            finally
            {
                reading.Release();
            }
        }
    }

    private void See(Remote state, long look)
    {
        if (registry.Peers.TryGetValue(state.Account, out var peer))
        {
            if (look <= peer.Since)
            {
                return;
            }

            // The account has a newer connection, or none that the others know of.
            if (state.Current != peer.Connection)
            {
                peer.Close();
            }
        }

        registry.Learn(state, store.Instance);
    }

    // One exchange with DirectoryService. A change of an account on another instance becomes a note there,
    // and only then is it confirmed. The notes for this instance are read after the answer: what another
    // instance confirmed before it is among them, so the answer may vouch for the connections.
    public async Task<bool> ExchangeAsync(SocialChanges answer, SocialAccountChange[] confirmed, long sent, CancellationToken ct)
    {
        var here = new HashSet<Guid>();
        if (answer.Changes.Length > 0)
        {
            var connections = await store.ConnectionsAsync(answer.Changes.Select(change => change.AccountId).ToArray(), ct);
            lock (sync)
            {
                here.UnionWith(connections.Where(row => registry.Peers.GetValueOrDefault(row.Key)?.Connection == row.Value)
                    .Select(row => row.Key));
            }

            var elsewhere = answer.Changes.Where(change => connections.ContainsKey(change.AccountId) && !here.Contains(change.AccountId)).ToArray();
            if (elsewhere.Length > 0)
            {
                await store.PassOnAsync(elsewhere, ct);
            }
        }

        var notes = await store.CheckNotesAsync(handledChecks, ct);
        handledChecks = notes.Select(note => note.Id).ToArray();
        lock (sync)
        {
            foreach (var (account, revision) in notes.SelectMany(note => note.Accounts.Zip(note.Revisions ?? [])))
            {
                // This instance usually hears of the change itself too, and has often checked it.
                if (registry.Peers.TryGetValue(account, out var peer) && peer.AnsweredChange != revision)
                {
                    Doubt(peer, revision, sent);
                }
            }

            heard = Environment.TickCount64;
            return Learn(answer, confirmed, sent, here);
        }
    }

    // Shows the others that this instance runs, and marks one that does not. False when the others gave up
    // on this one, which then starts over without connections.
    public async Task<bool> KeepAliveAsync(CancellationToken ct)
    {
        bool silent;
        lock (sync)
        {
            silent = Environment.TickCount64 - exchanged >= PlacedFor;
        }

        var counted = await store.BeatAsync(silent, ct);
        lock (sync)
        {
            alive = counted ? Environment.TickCount64 : null;
        }

        if (!counted)
        {
            CloseAll();
            return false;
        }

        var now = Environment.TickCount64;
        (Guid Id, long Beat)[] still;
        lock (sync)
        {
            still = neighbors.Where(pair => !pair.Value.Dead && now - pair.Value.Since >= DeadAfter && now - lastRead <= ReadGap)
                .Select(pair => (pair.Key, pair.Value.Beat)).ToArray();
        }

        foreach (var (id, beat) in still)
        {
            await store.MarkDeadAsync(id, beat, ct);
        }

        return true;
    }

    // Takes the accounts of dead instances offline, and returns how many. It may take long after a crash,
    // so it never keeps the sign of life waiting.
    public async Task<int> CleanAsync(CancellationToken ct)
    {
        var now = Environment.TickCount64;
        lock (sync)
        {
            if (neighbors.Values.All(neighbor => !neighbor.Dead) && now - lastOrphans < SweepTime)
            {
                return 0;
            }
        }

        var removed = 0;
        while (await store.RemoveAbandonedAsync(500, ct) is { Length: > 0 } gone)
        {
            removed += gone.Length;
            lock (sync)
            {
                untold.UnionWith(gone);
                wanted.UnionWith(gone.Where(registry.Concerns));
            }
        }

        await store.RemoveDeadInstancesAsync(ct);
        lastOrphans = now;
        return removed;
    }

    // Whether a new connection would work here.
    public bool Works(long now)
    {
        lock (sync)
        {
            return now - alive < WorksFor && now - heard < WorksFor;
        }
    }

    public SocialPeer[] Connected()
    {
        lock (sync)
        {
            return registry.Peers.Values.Concat(registry.Joining.Values).ToArray();
        }
    }

    private void CloseAll()
    {
        foreach (var peer in Connected())
        {
            peer.Close();
        }
    }

    // After the last connection closed.
    public async Task QuitAsync(CancellationToken ct)
    {
        while (await FlushAsync(ct))
        {
            // Everyone who left is written before the instance is gone.
        }

        await store.QuitAsync(ct);
    }
}
