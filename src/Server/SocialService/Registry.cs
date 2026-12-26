namespace Mmorpg.SocialService;

// An online account as another one may use it, whichever instance it is connected to.
internal sealed record Party(Guid Account, Guid Connection, Guid Session, bool Invites, bool Known, bool Invisible,
    string? Character, string? Shard, string? ShardId);

// Who is connected here, and what is known about their friends on other instances. The hub's lock
// protects it. A connection here always counts before what the database said about the account.
internal sealed class Registry
{
    private sealed class Watched
    {
        public Remote? State { get; set; }
        public bool Read { get; set; }

        // With the friendship that each of them has with the account.
        public List<(SocialPeer Peer, Guid Friendship)> Watchers { get; } = [];
    }

    private readonly Dictionary<Guid, Watched> watched = [];

    public Dictionary<Guid, SocialPeer> Peers { get; } = [];

    // Connections that register and load. They already hear of changes, and nobody sees them yet.
    public Dictionary<Guid, SocialPeer> Joining { get; } = [];

    // Offers that stopped being valid, to be closed in the database.
    public HashSet<Guid> Withdrawn { get; } = [];
    public HashSet<string>? OnlineShards { get; set; }

    // The other instances that say that they hear nothing from DirectoryService.
    private HashSet<Guid> lostInstances = [];

    // The database has been away too long to show anyone on another instance.
    public bool Cut { get; private set; }

    public ICollection<Guid> WatchedAccounts => watched.Keys;

    public bool Concerns(Guid account) => Peers.ContainsKey(account) || watched.ContainsKey(account);

    public IEnumerable<SocialPeer> Of(Guid account)
    {
        if (Peers.TryGetValue(account, out var peer))
        {
            yield return peer;
        }

        if (Joining.TryGetValue(account, out var next))
        {
            yield return next;
        }
    }

    // Follows the friends of the peer's profile, and returns those that have to be looked up first. What is
    // known about a friend that the peer followed before stays known.
    public Guid[] Watch(SocialPeer peer)
    {
        var before = peer.Watching.ToArray();
        peer.Watching.Clear();
        var unread = new List<Guid>();
        foreach (var edge in peer.Friends)
        {
            if (!watched.TryGetValue(edge.Other, out var friend))
            {
                watched.Add(edge.Other, friend = new Watched());
            }

            friend.Watchers.Add((peer, edge.Id));
            peer.Watching.Add(edge.Other);
            if (!friend.Read && Peers.GetValueOrDefault(edge.Other) is null or { Closed: true })
            {
                unread.Add(edge.Other);
            }
        }

        Unwatch(peer, before);
        return unread.ToArray();
    }

    public void Unwatch(SocialPeer peer)
    {
        Unwatch(peer, peer.Watching);
        peer.Watching.Clear();
    }

    // The first entry of the peer is its oldest one.
    private void Unwatch(SocialPeer peer, IEnumerable<Guid> accounts)
    {
        foreach (var account in accounts)
        {
            var friend = watched[account];
            friend.Watchers.RemoveAt(friend.Watchers.FindIndex(watcher => watcher.Peer == peer));
            if (friend.Watchers.Count == 0)
            {
                watched.Remove(account);
            }
        }
    }

    // Takes what the database said about an account.
    public void Learn(Remote state, Guid self)
    {
        if (watched.TryGetValue(state.Account, out var friend))
        {
            friend.Read = true;
            friend.State = state.Instance == self && state.Connection is not null ? null : state;
            Changed(friend);
        }
    }

    // The account connected here, so what the database said about it before is out of date.
    public void Forget(Guid account)
    {
        if (watched.TryGetValue(account, out var friend))
        {
            friend.State = null;
        }
    }

    public void SetLost(HashSet<Guid> instances)
    {
        if (!instances.SetEquals(lostInstances))
        {
            lostInstances = instances;
            AllChanged();
        }
    }

    public void SetCut(bool cut)
    {
        if (Cut != cut)
        {
            Cut = cut;
            AllChanged();
        }
    }

    public Party? Find(Guid account)
    {
        if (Peers.TryGetValue(account, out var peer) && !peer.Closed)
        {
            return peer.ToParty();
        }

        if (RemoteState(account) is not { Connection: { } connection } state)
        {
            return null;
        }

        var online = InWorld(state);
        return new Party(account, connection, state.Session, state.Version >= 3, KnownPlace(state), false,
            online ? state.Character : null, online ? state.Shard : null, online ? state.ShardId : null);
    }

    public Row Project(Contact edge)
    {
        if (Peers.TryGetValue(edge.Other, out var peer) && !peer.Closed)
        {
            return peer.Project(edge);
        }

        if (RemoteState(edge.Other) is not { Connection: not null } state)
        {
            return SocialPeer.Offline(LastSeen(edge));
        }

        var online = InWorld(state);
        return SocialPeer.Online(edge, state.Visibility, state.Away, KnownPlace(state),
            online ? state.Character : null, online ? state.Shard : null, online ? state.ShardId : null);
    }

    private Remote? RemoteState(Guid account) => Cut ? null : watched.GetValueOrDefault(account)?.State;

    private bool KnownPlace(Remote state) => state.Known && !lostInstances.Contains(state.Instance);

    private bool InWorld(Remote state) => state.ShardId is null || OnlineShards?.Contains(state.ShardId) != false;

    // Two clocks name the same moment a little differently, which is no reason to tell the client.
    private Contact LastSeen(Contact edge) =>
        watched.GetValueOrDefault(edge.Other)?.State?.LastVisible is { } seen
            && (edge.LastVisible is null || seen - edge.LastVisible > TimeSpan.FromSeconds(2))
            ? edge with { LastVisible = seen } : edge;

    private void AllChanged()
    {
        foreach (var friend in watched.Values)
        {
            Changed(friend);
        }
    }

    // After the set of answering Shards changed.
    public void PlacesChanged()
    {
        foreach (var friend in watched.Values)
        {
            if (friend.State is { Connection: not null, ShardId: not null })
            {
                Changed(friend);
            }
        }
    }

    private static void Changed(Watched friend)
    {
        foreach (var (peer, friendship) in friend.Watchers)
        {
            peer.PresenceChanged(friendship);
        }
    }
}
