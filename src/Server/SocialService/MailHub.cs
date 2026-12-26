using System.Text.Json;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

internal sealed partial class SocialHub
{
    private void Reply(SocialPeer peer, object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web);
        lock (sync)
        {
            if (Current(peer) && !peer.Closed)
            {
                peer.Enqueue(bytes);
            }
        }
    }

    private async Task MailAsync(SocialPeer peer, Intent intent, CancellationToken ct)
    {
        var id = intent.Id;
        switch (intent.Action)
        {
            case "inbox":
                var inbox = await store.InboxAsync(peer.Id, intent.Before, ct);
                Reply(peer, new { type = "inbox", intent.Before, inbox });
                return;
            case "history":
                Contact? friend;
                lock (sync)
                {
                    friend = peer.Friends.FirstOrDefault(c => c.Id == id);
                }

                var thread = friend == null ? id : await store.FriendConversationAsync(peer.Id, friend.Other, ct);
                var history = thread == Guid.Empty ? null : await store.HistoryAsync(peer.Id, thread, intent.Before, ct);
                Reply(peer, new { type = "history", id, intent.Before, history });
                return;
            case "audience" when intent.Value is "everyone" or "friends":
                await locks.RunAsync(peer.Id, peer.Id, async () =>
                {
                    await store.SetAudienceAsync(peer.Id, intent.Value == "everyone", ct, peer.Connection);
                    await ReloadAsync(peer.Id);
                }, ct);
                return;
            case "mute" when intent.Value is "on" or "off":
                if (await store.MuteAsync(peer.Id, id, intent.Value == "on", ct, peer.Connection))
                {
                    lock (sync)
                    {
                        peer.Invalidate();
                    }
                }

                return;
            case "read" or "delivered" when intent.Ids is { Length: > 0 and <= SocialStore.Page } ids:
                var read = intent.Action == "read";
                var senders = await store.AcknowledgeMessagesAsync(peer.Id, ids, read, ct, peer.Connection);
                lock (sync)
                {
                    foreach (var sender in senders)
                    {
                        registry.Peers.GetValueOrDefault(sender)?.Invalidate(receiptsOnly: true);
                    }

                    if (read || ids.Length == SocialStore.Page)
                    {
                        peer.Invalidate();
                    }
                }

                return;
            case "send":
                var (result, error) = await SendLetterAsync(peer, intent, ct);
                Reply(peer, new { type = "sent", intent.SendId, result, error });
                return;
        }
    }

    private async Task<(Confirmation? Result, string? Error)> SendLetterAsync(
        SocialPeer peer, Intent intent, CancellationToken ct)
    {
        var body = ChatText.Normalize(intent.Value ?? "", 500);
        var name = intent.To?.Trim() ?? "";
        if (intent.SendId == Guid.Empty || body is null || intent.AsName is not { Length: > 0 and <= 48 }
            || name.Length > 48 || (intent.Id == Guid.Empty) != (name.Length > 0))
        {
            return (null, "invalid");
        }

        var address = JsonSerializer.Serialize(new { intent.Id, name, intent.AsName });
        var outcome = await PostLetterAsync(peer, intent, name, intent.AsName, address, body, ct);
        if (outcome.Result is not null)
        {
            return outcome;
        }

        // The same send may have arrived before, with its confirmation lost. That is still answered
        // after a logout, a block or a change of active character.
        var earlier = await store.RetryAsync(peer.Id, intent.SendId, address, body, ct);
        return !earlier.Found ? outcome : (earlier.Result, earlier.Result is null ? "invalid" : null);
    }

    private async Task<(Confirmation? Result, string? Error)> PostLetterAsync(
        SocialPeer peer, Intent intent, string name, string author, string address, string body, CancellationToken ct)
    {
        Destination? route;
        try
        {
            route = await FindRouteAsync(peer, intent.Id, name, ct);
        }
        catch (Exception failure) when (!ct.IsCancellationRequested &&
            failure is HttpRequestException or OperationCanceledException)
        {
            return (null, "unavailable");
        }

        if (route is null || route.Other == peer.Id)
        {
            return (null, "unavailable");
        }

        (Confirmation? Result, string? Error) outcome = (null, "unavailable");
        await locks.RunAsync(peer.Id, route.Other, async () =>
        {
            SocialAccount sender;
            Contact? friend;
            lock (sync)
            {
                if (!Current(peer) || peer.Closed)
                {
                    return;
                }

                sender = peer.Account;
                friend = peer.Friends.FirstOrDefault(edge => edge.Other == route.Other);
            }

            // A character thread never silently changes to an account thread or vice versa.
            var stranger = friend is null;
            if (intent.Id != Guid.Empty && stranger != route.Target.HasValue)
            {
                return;
            }

            Destination destination;
            if (stranger)
            {
                if (await store.FindOpenAsync(route.Other, ct) is not { } recipient)
                {
                    return;
                }

                SocialAccount[] sessions;
                try
                {
                    sessions = await directory.ValidateAsync([sender.SessionId, recipient.Session], ct);
                }
                catch (Exception failure) when (!ct.IsCancellationRequested &&
                    failure is HttpRequestException or OperationCanceledException)
                {
                    return;
                }

                var source = sessions.FirstOrDefault(a => a.SessionId == sender.SessionId && a.AccountId == peer.Id);
                var target = sessions.FirstOrDefault(a => a.SessionId == recipient.Session && a.AccountId == route.Other);
                if (source is null || target is null || target.Character != route.Name
                    || Actor(source, author) is not { } actor || Actor(target, route.Name) is not { } targetId
                    || (route.Target.HasValue && (actor != route.Actor || targetId != route.Target)))
                {
                    return;
                }

                sender = source;
                destination = new Destination(route.Other, route.Name, actor, targetId, recipient.Connection);
            }
            else
            {
                destination = new Destination(route.Other, friend!.Name);
            }

            lock (sync)
            {
                if (peer.Closed || !Current(peer) || Actor(sender, author) is null)
                {
                    return;
                }

                if (sender.ChatMutedUntil > DateTime.UtcNow || peer.Account.ChatMutedUntil > DateTime.UtcNow)
                {
                    outcome = (null, "muted");
                    return;
                }
            }

            var posted = await store.PostAsync(peer.Id, author, destination, intent.SendId, address, body, ct, peer.Connection);
            outcome = (posted.Result, posted.Error);
            if (posted.Stored)
            {
                lock (sync)
                {
                    registry.Peers.GetValueOrDefault(route.Other)?.Invalidate();
                    peer.Invalidate();
                }
            }
        }, ct);
        return outcome;
    }

    private static Guid? Actor(SocialAccount account, string name)
    {
        var index = Array.IndexOf(account.Names, name);
        return index >= 0 && index < account.CharacterIds.Length && (account.Character is null || account.Character == name)
            ? account.CharacterIds[index] : null;
    }

    private async Task<Destination?> FindRouteAsync(SocialPeer peer, Guid id, string name, CancellationToken ct)
    {
        if (id != Guid.Empty)
        {
            lock (sync)
            {
                if (peer.Friends.FirstOrDefault(edge => edge.Id == id) is { } friend)
                {
                    return new Destination(friend.Other, friend.Name);
                }
            }

            return await store.ResolveAsync(peer.Id, id, ct);
        }

        lock (sync)
        {
            if (++limits[peer.Id].Lookups > 12)
            {
                return null;
            }
        }

        var target = await directory.LookupAsync(name, ct);
        return target is null ? null : new Destination(target.AccountId, target.Name);
    }
}
