using Dapper;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// An offer is a short-lived pointer to a friend's confirmed location. It never
// grants admission. Only the normal DirectoryService join can make a ticket.
internal sealed record ShardOffer(Guid Id, Guid Friendship, Guid Source, Guid SourceConnection, string Character,
    string ShardId, string Shard, long Expires)
{
    internal bool ValidFor(SocialPeer recipient, Registry registry, long now) =>
        now < Expires && registry.Find(Source) is { } source && source.Connection == SourceConnection &&
        source.ShardId == ShardId && source.Character == Character && source.Shard == Shard &&
        !recipient.Closed && recipient.Friends.Any(c => c.Id == Friendship && c.Other == Source) &&
        CanInvite(source, recipient.ToParty());

    internal static bool CanInvite(Party source, Party recipient) =>
        source.Invites && recipient.Invites && source.Known && recipient.Known && !source.Invisible && !recipient.Invisible &&
        source is { ShardId.Length: > 0, Shard.Length: > 0, Character.Length: > 0 } && source.ShardId != recipient.ShardId;
}

// An open offer as the database has it.
internal sealed class StoredOffer
{
    public Guid Id { get; init; }
    public Guid Friendship { get; init; }
    public Guid Source { get; init; }
    public Guid Target { get; init; }
    public Guid SourceConnection { get; init; }
    public Guid TargetConnection { get; init; }
    public string Character { get; init; } = "";
    public string Shard { get; init; } = "";
    public string ShardId { get; init; } = "";
    public double Seconds { get; init; }
}

internal sealed partial class SocialPeer
{
    internal Dictionary<Guid, ShardOffer> Offers { get; } = [];
    internal ShardOffer? Accepted { get; set; }

    internal void PruneOffers(Registry registry, long now)
    {
        foreach (var (id, offer) in Offers)
        {
            if (!offer.ValidFor(this, registry, now))
            {
                Offers.Remove(id);
                registry.Withdrawn.Add(id);
                Wake();
            }
        }
    }

    private Guid? ProjectOffers(Registry registry, List<Row> changed, HashSet<Guid> removed)
    {
        var now = Environment.TickCount64;
        PruneOffers(registry, now);
        foreach (var offer in Offers.Values)
        {
            removed.Remove(offer.Id);
            if (!sent.ContainsKey(offer.Id))
            {
                var row = new Row(offer.Id, "shardInvite", offer.Character, Shard: offer.Shard, ShardId: offer.ShardId);
                changed.Add(row);
                sent.Add(offer.Id, row);
            }
        }

        // A slow writer may have waited behind other frames since acceptance.
        var accepted = Accepted;
        Accepted = null;
        if (accepted is null || accepted.ValidFor(this, registry, now))
        {
            return accepted?.Id;
        }

        Notify("inviteExpired");
        return null;
    }
}

internal sealed partial class SocialStore
{
    private const string OfferColumns = """
        select id, friendship, source, target, source_connection as "SourceConnection", target_connection as "TargetConnection",
               character, shard, shard_id as "ShardId", extract(epoch from now() - created)::float8 as seconds
        from shard_offers
        """;

    // At most six offers a minute, and one to each friend.
    private const string TooManyOffers = """
        (select count(*) >= 6 or coalesce(bool_or(target = @target), false) from shard_offers
            where source = @source and created > now() - interval '1 minute')
        """;

    private const string StillFriends = """
        exists (select from contacts where id = @friendship and friends_since is not null
            and ((sender = @source and recipient = @target) or (sender = @target and recipient = @source)))
        """;

    public async Task<bool> OffersSpentAsync(Guid source, Guid target, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition($"select {TooManyOffers}", new { source, target }, cancellationToken: ct));
    }

    // Checks the friendship, both connections and the limits once more under both locks. The sender's
    // confirmed place is saved with the offer, so the recipient's instance never sees an older one.
    public async Task<(StoredOffer? Offer, bool Limited)> OfferAsync(Party source, Party target, Guid friendship, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var (id, limited) = (await LockedAsync<(Guid? Id, bool Limited)>(connection, $"""
            with place as (
                update connections set character = @Character, shard = @Shard, shard_id = @ShardId
                where account_id = @source and id = @sourceConnection returning account_id
            ), made as (
                insert into shard_offers (friendship, source, target, source_connection, target_connection, character, shard, shard_id)
                select @friendship, @source, @target, @sourceConnection, @targetConnection, @Character, @Shard, @ShardId from place
                where {From("@target", "@targetConnection")} and not {TooManyOffers}
                    and (select count(*) from shard_offers
                        where target = @target and open and created > now() - interval '1 minute') < 8
                    and {StillFriends}
                    and not exists (select from preferences where account_id in (@source, @target) and visibility = 'invisible')
                returning id
            ), told as (
                insert into notes (instance, kind, accounts, about)
                select c.instance, {(short)NoteKind.Offer}, array[@target, @source], made.id
                from made join connections c on c.account_id = @target and c.instance <> @Instance
            )
            select (select id from made), {TooManyOffers};
            """,
            new
            {
                locked = new[] { source.Account, target.Account },
                source = source.Account,
                target = target.Account,
                sourceConnection = source.Connection,
                targetConnection = target.Connection,
                source.Character,
                source.Shard,
                source.ShardId,
                friendship,
                Instance
            }, ct))[0];
        return (id is null ? null : new StoredOffer
        {
            Id = id.Value,
            Friendship = friendship,
            Source = source.Account,
            Target = target.Account,
            SourceConnection = source.Connection,
            TargetConnection = target.Connection,
            Character = source.Character!,
            Shard = source.Shard!,
            ShardId = source.ShardId!
        }, limited);
    }

    // Closes the offer, which only one answer can do. Whether both friends still have their connections.
    public async Task<bool> CloseOfferAsync(ShardOffer offer, SocialPeer recipient, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await LockedAsync<bool>(connection, $"""
            update shard_offers set open = false
            where id = @Id and target = @target and open and created > now() - interval '1 minute'
            returning {StillFriends} and {From("@target", "@targetConnection")} and {From("@source", "@sourceConnection")}
                and not exists (select from preferences where account_id in (@source, @target) and visibility = 'invisible');
            """,
            new
            {
                locked = new[] { offer.Source, recipient.Id },
                offer.Id,
                friendship = offer.Friendship,
                source = offer.Source,
                sourceConnection = offer.SourceConnection,
                target = recipient.Id,
                targetConnection = recipient.Connection
            }, ct)) is [true];
    }

    public async Task WithdrawAsync(Guid[] offers, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "update shard_offers set open = false where id = any(@offers) and open", new { offers }, cancellationToken: ct));
    }

    public async Task PurgeOffersAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "delete from shard_offers where created <= now() - interval '1 minute'", cancellationToken: ct));
    }
}

internal sealed partial class SocialHub
{
    private async Task HandleInvitationAsync(SocialPeer peer, Intent intent, Contact? contact, CancellationToken ct)
    {
        if (intent.Action == "inviteShard")
        {
            await InviteAsync(peer, contact, ct);
            return;
        }

        ShardOffer? offer;
        lock (sync)
        {
            if (!Current(peer) || peer.Closed)
            {
                return;
            }

            peer.PruneOffers(registry, Environment.TickCount64);
            offer = peer.Offers.GetValueOrDefault(intent.Id);
            if (offer is null)
            {
                if (intent.Action == "acceptShard")
                {
                    peer.Notify("inviteExpired");
                }

                return;
            }
        }

        if (intent.Action == "declineShard")
        {
            lock (sync)
            {
                peer.Offers.Remove(offer.Id);
                peer.Wake();
            }

            await store.CloseOfferAsync(offer, peer, ct);
            return;
        }

        await locks.RunAsync(offer.Source, peer.Id, async () =>
        {
            Party? source;
            Party recipient;
            lock (sync)
            {
                source = registry.Find(offer.Source);
                recipient = peer.ToParty();
            }

            var confirmed = source is not null && await ConfirmAsync(source, recipient, ct);
            var both = await store.CloseOfferAsync(offer, peer, ct);
            lock (sync)
            {
                var open = peer.Offers.Remove(offer.Id);
                if (open && confirmed && both && Current(peer) && peer.Accepted is null
                    && offer.ValidFor(peer, registry, Environment.TickCount64))
                {
                    peer.Accepted = offer;
                    peer.Wake();
                }
                else
                {
                    peer.Notify("inviteExpired");
                }
            }
        }, ct);
    }

    private async Task InviteAsync(SocialPeer peer, Contact? contact, CancellationToken ct)
    {
        Party? recipient = null;
        lock (sync)
        {
            if (!Current(peer) || peer.Closed)
            {
                return;
            }

            if (contact?.Kind == "friend")
            {
                recipient = registry.Find(contact.Other);
            }

            if (recipient is null || !ShardOffer.CanInvite(peer.ToParty(), recipient))
            {
                peer.Notify("unavailable");
                return;
            }
        }

        if (await store.OffersSpentAsync(peer.Id, recipient.Account, ct))
        {
            lock (sync)
            {
                peer.Notify("limited");
            }

            return;
        }

        await locks.RunAsync(peer.Id, recipient.Account, async () =>
        {
            Party source;
            lock (sync)
            {
                source = peer.ToParty();
            }

            var confirmed = ShardOffer.CanInvite(source, recipient) && await ConfirmAsync(source, recipient, ct);
            var (offer, limited) = confirmed ? await store.OfferAsync(source, recipient, contact!.Id, ct) : (null, false);
            lock (sync)
            {
                // The place that came with the offer may be older than one that was saved meanwhile.
                if (Current(peer))
                {
                    peer.Saved = null;
                    unsaved[peer.Id] = peer;
                }

                if (offer is null)
                {
                    peer.Notify(limited ? "limited" : "unavailable");
                    return;
                }

                Receive(offer);
                peer.Notify("invited");
            }
        }, ct);
    }

    private void Receive(StoredOffer offer)
    {
        if (registry.Peers.TryGetValue(offer.Target, out var peer) && peer.Connection == offer.TargetConnection)
        {
            peer.Offers.TryAdd(offer.Id, new ShardOffer(offer.Id, offer.Friendship, offer.Source, offer.SourceConnection,
                offer.Character, offer.ShardId, offer.Shard, Environment.TickCount64 + 60_000 - (long)(offer.Seconds * 1000)));
            peer.Wake();
        }
    }

    // Whether DirectoryService has both players where this instance believes that they are.
    private async Task<bool> ConfirmAsync(Party source, Party recipient, CancellationToken ct)
    {
        try
        {
            var fresh = await directory.ValidateAsync([source.Session, recipient.Session], ct);
            return Matches(source, fresh) && Matches(recipient, fresh);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested &&
            failure is HttpRequestException or OperationCanceledException)
        {
            // Location is unconfirmed. Keep gameplay independent of this request.
            return false;
        }
    }

    private static bool Matches(Party party, SocialAccount[] fresh) =>
        fresh.Any(account => account.SessionId == party.Session && account.AccountId == party.Account
            && account.ShardId == party.ShardId && account.Character == party.Character && account.Shard == party.Shard);
}
