using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// An offer is a short-lived pointer to a friend's confirmed location. It never
// grants admission. Only the normal DirectoryService join can make a ticket.
internal sealed record ShardOffer(Guid Id, Guid Friendship, SocialPeer Source, string Character,
    string ShardId, string Shard, long Expires)
{
    internal bool ValidFor(SocialPeer recipient, Dictionary<Guid, SocialPeer> peers, long now) =>
        now < Expires && peers.GetValueOrDefault(Source.Id) == Source &&
        Source.Account.ShardId == ShardId && Source.Account.Character == Character &&
        Source.Account.Shard == Shard && CanInvite(Source, recipient, Friendship);

    internal static bool CanInvite(SocialPeer source, SocialPeer recipient, Guid friendship) =>
        source.SupportsInvites && recipient.SupportsInvites && !source.Closed && !recipient.Closed &&
        source.Known && recipient.Known && !source.Invisible && !recipient.Invisible &&
        source.Account is { ShardId.Length: > 0, Shard.Length: > 0, Character.Length: > 0 } &&
        source.Account.ShardId != recipient.Account.ShardId &&
        source.Friends.Any(c => c.Id == friendship && c.Other == recipient.Id) &&
        recipient.Friends.Any(c => c.Id == friendship && c.Other == source.Id);
}

internal sealed partial class SocialPeer
{
    internal Dictionary<Guid, ShardOffer> Offers { get; } = [];
    internal ShardOffer? Accepted { get; set; }

    internal void PruneOffers(Dictionary<Guid, SocialPeer> peers, long now)
    {
        foreach (var (id, offer) in Offers)
        {
            if (!offer.ValidFor(this, peers, now))
            {
                Offers.Remove(id);
                Wake();
            }
        }
    }

    private Guid? ProjectOffers(Dictionary<Guid, SocialPeer> peers, List<Row> changed, HashSet<Guid> removed)
    {
        var now = Environment.TickCount64;
        PruneOffers(peers, now);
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
        if (accepted is null || accepted.ValidFor(this, peers, now))
        {
            return accepted?.Id;
        }

        Notify("inviteExpired");
        return null;
    }
}

internal sealed partial class SocialHub
{
    private async Task HandleInvitationAsync(SocialPeer peer, Intent intent, Contact? contact, CancellationToken ct)
    {
        var sending = intent.Action == "inviteShard";
        ShardOffer? offer;
        SocialPeer? source;
        SocialPeer? recipient;
        lock (sync)
        {
            if (!Current(peer) || peer.Closed)
            {
                return;
            }

            var now = Environment.TickCount64;
            peer.PruneOffers(peers, now);
            if (intent.Action == "declineShard")
            {
                if (peer.Offers.Remove(intent.Id))
                {
                    peer.Wake();
                }

                return;
            }

            offer = peer.Offers.GetValueOrDefault(intent.Id);
            source = sending ? peer : offer?.Source;
            recipient = !sending ? peer : contact?.Kind == "friend" ? peers.GetValueOrDefault(contact.Other) : null;
            if (source is null || recipient is null || !ShardOffer.CanInvite(source, recipient, sending ? intent.Id : offer!.Friendship))
            {
                peer.Notify(sending ? "unavailable" : "inviteExpired");
                return;
            }

            if (sending)
            {
                var recent = limits[peer.Id].Invitations;
                while (recent.TryPeek(out var entry) && now - entry.At >= 60_000)
                {
                    recent.Dequeue();
                }

                if (recent.Count >= 6 || recent.Any(item => item.Friend == recipient.Id))
                {
                    peer.Notify("limited");
                    return;
                }

                recent.Enqueue((recipient.Id, now));
            }
        }

        var friendship = sending ? intent.Id : offer!.Friendship;
        await LockedAsync(source.Id, recipient.Id, async () =>
        {
            SocialAccount[]? fresh = null;
            try
            {
                fresh = await directory.ValidateAsync([source.Account.SessionId, recipient.Account.SessionId], ct);
            }
            catch (Exception failure) when (!ct.IsCancellationRequested &&
                failure is HttpRequestException or OperationCanceledException)
            {
                // Location is unconfirmed. Keep gameplay independent of this request.
            }

            lock (sync)
            {
                var now = Environment.TickCount64;
                var active = sending || recipient.Offers.Remove(intent.Id);
                if (!sending)
                {
                    recipient.Wake();
                }

                if (!active || !Current(source) || !Current(recipient) || !ShardOffer.CanInvite(source, recipient, friendship)
                    || !Matches(source, fresh) || !Matches(recipient, fresh) || recipient.Accepted is not null
                    || (sending && recipient.Offers.Count >= 8) || (!sending && !offer!.ValidFor(recipient, peers, now)))
                {
                    peer.Notify(sending ? "unavailable" : "inviteExpired");
                    return;
                }

                if (sending)
                {
                    var account = source.Account;
                    var invitation = new ShardOffer(Guid.NewGuid(), friendship, source, account.Character!,
                        account.ShardId!, account.Shard!, now + 60_000);
                    recipient.Offers.Add(invitation.Id, invitation);
                    source.Notify("invited");
                }
                else
                {
                    recipient.Accepted = offer;
                }

                recipient.Wake();
            }
        }, ct);
    }

    private static bool Matches(SocialPeer peer, SocialAccount[]? fresh) =>
        fresh?.Any(account => account.SessionId == peer.Account.SessionId && account.AccountId == peer.Id
            && account.ShardId == peer.Account.ShardId && account.Character == peer.Account.Character
            && account.Shard == peer.Account.Shard) == true;
}
