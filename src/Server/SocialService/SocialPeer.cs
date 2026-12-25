using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

internal sealed record Intent(string Action, string? Value = null, Guid Id = default, int Version = 0,
    Guid Before = default, Guid SendId = default, string? To = null, string? AsName = null, Guid[]? Ids = null);
internal sealed record Row(Guid Id, string Kind, string Name, string? Status = null,
    string? Character = null, string? Shard = null, DateTime? LastVisible = null, string? ShardId = null);
internal sealed record Update(string Type, string? Visibility, string? Filter, Row[] Rows, Guid[] Removed, string[] Notices,
    MailSettings? Mail = null, bool InboxChanged = false, bool ReceiptsChanged = false, Guid? AcceptedInvite = null);
internal sealed record MailSettings(string[] Names, string? Character, bool Everyone, DateTime? MutedUntil);

// Mutable connection state is protected by SocialHub. A wakeup is a hint, never a cached
// payload. The writer projects the latest permitted rows just before sending.
internal sealed partial class SocialPeer(SocialAccount account, Profile profile, long now, CancellationTokenSource lifetime, int version = 1)
{
    internal const int MaximumBytes = 256 * 1024;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(1);
    private readonly List<string> notices = [];
    private readonly Dictionary<Guid, Row> sent = [];
    private readonly HashSet<Guid> changedFriends = [];
    private Contact[]? projectedContacts;
    private readonly Queue<byte[]> replies = [];
    private int queuedBytes;
    private bool inboxChanged;
    private bool receiptsChanged;
    private MailSettings? settings;
    private string? visibility;
    private bool? pending;

    internal int QueuedBytes => queuedBytes;
    public bool SupportsMail => version >= 2;
    public bool SupportsInvites => version >= 3;
    // As DirectoryService last answered.
    public SocialAccount Answered { get; private set; } = account;

    // Answered, without the place while the worker of its Shard does not answer.
    public SocialAccount Account { get; private set; } = account;
    public Guid Id => Account.AccountId;
    public Profile Profile { get; set; } = profile;
    public bool Away { get; set; }
    public bool Known { get; set; } = true;
    public long Verified { get; set; } = now;

    // Soon after the connection registered: a change between its ticket and then found no peer.
    public long NextCheck { get; set; } = now + Random.Shared.Next(1, 2_001);
    public long LastHint { get; set; } = now - 2_000;

    // The revision of the change that a check has not answered yet, and the one that the check on
    // its way will answer. 0 for none.
    public long Change { get; set; }
    public long CheckedChange { get; set; }
    public bool ChangingContacts { get; set; }
    public bool Checking { get; set; }
    public bool Closed => lifetime.IsCancellationRequested;
    public bool Invisible => Profile.Visibility == "invisible";
    public IEnumerable<Contact> Friends => Profile.Contacts.Where(c => c.Kind == "friend");
    public void Close() => lifetime.Cancel();

    // Whether the place changed.
    public bool Place(SocialAccount answered, IReadOnlySet<string>? onlineShards)
    {
        var before = Account;
        Answered = answered;
        Account = answered.ShardId is null || onlineShards?.Contains(answered.ShardId) != false
            ? answered : answered with { Character = null, Shard = null, ShardId = null };
        return before.Character != Account.Character || before.Shard != Account.Shard || before.ShardId != Account.ShardId;
    }

    public void Wake() => wake.Writer.TryWrite(true);
    public ValueTask<bool> WaitAsync(CancellationToken ct) => wake.Reader.ReadAsync(ct);

    public void PresenceChanged(Guid friendship)
    {
        if (projectedContacts == Profile.Contacts)
        {
            changedFriends.Add(friendship);
        }

        Wake();
    }

    public void Notify(string notice)
    {
        if (notices.Count >= 32)
        {
            Close();
            return;
        }

        notices.Add(notice);
        Wake();
    }

    public void Invalidate(bool receiptsOnly = false)
    {
        if (SupportsMail)
        {
            receiptsChanged |= receiptsOnly;
            inboxChanged |= !receiptsOnly;
            Wake();
        }
    }

    public void Enqueue(byte[] bytes)
    {
        if (replies.Count >= 16 || queuedBytes + bytes.Length > MaximumBytes)
        {
            Close();
            return;
        }

        replies.Enqueue(bytes);
        queuedBytes += bytes.Length;
        Wake();
    }

    public Row Project(Contact edge)
    {
        if (Invisible || Closed)
        {
            return Offline(edge);
        }

        var status = !Known ? "online" : Profile.Visibility == "dnd" ? "dnd" : Away ? "away" :
            Account.Character is null ? "select" : "world";
        return new Row(edge.Id, edge.Kind, edge.Name, status, Known ? Account.Character : null, Known ? Account.Shard : null,
            ShardId: Known ? Account.ShardId : null);
    }

    public static Row Offline(Contact edge) => new(edge.Id, edge.Kind, edge.Name, "offline", LastVisible: edge.LastVisible);

    public Task? Send(WebSocket socket, Dictionary<Guid, SocialPeer> peers, CancellationToken ct)
    {
        var initial = visibility is null;
        if (!initial && replies.TryDequeue(out var reply))
        {
            queuedBytes -= reply.Length;
            Wake();
            return socket.SendAsync(new ArraySegment<byte>(reply), WebSocketMessageType.Text, true, ct);
        }

        var next = SupportsMail ? new MailSettings(Account.Names, Account.Character, Profile.Everyone, Account.ChatMutedUntil) : null;
        var settingsChanged = next is not null && (settings is null || next.Character != settings.Character
            || next.MutedUntil != settings.MutedUntil || next.Everyone != settings.Everyone
            || !settings.Names.SequenceEqual(next.Names));

        // A reload replaces the array. Offers can also add or remove rows independently.
        // For presence alone, recheck only the affected friendships against live peers.
        var refresh = projectedContacts != Profile.Contacts || Offers.Count != 0;
        var changed = new List<Row>();
        var removed = refresh ? new HashSet<Guid>(sent.Keys) : [];
        var contacts = refresh || changedFriends.Count != 0 ? Profile.Contacts : [];
        foreach (var edge in contacts)
        {
            if (!refresh && !changedFriends.Contains(edge.Id))
            {
                continue;
            }

            var row = edge.Kind != "friend" ? new Row(edge.Id, edge.Kind, edge.Name)
                : peers.TryGetValue(edge.Other, out var other) ? other.Project(edge) : Offline(edge);
            removed.Remove(row.Id);
            if (!sent.TryGetValue(row.Id, out var prior) || prior != row)
            {
                changed.Add(row);
                sent[row.Id] = row;
            }
        }

        var accepted = ProjectOffers(peers, changed, removed);
        projectedContacts = Offers.Count == 0 ? Profile.Contacts : null;
        changedFriends.Clear();
        foreach (var id in removed)
        {
            sent.Remove(id);
        }

        if (accepted is null && !settingsChanged && !inboxChanged && !receiptsChanged && visibility == Profile.Visibility && pending == Profile.Pending
            && changed.Count + removed.Count + notices.Count == 0)
        {
            return null;
        }

        var update = new Update(initial ? "snapshot" : "delta",
            visibility == Profile.Visibility ? null : Profile.Visibility,
            pending == Profile.Pending ? null : Profile.Pending ? "pending" : "confirmed",
            changed.ToArray(), removed.ToArray(), notices.ToArray(),
            settingsChanged ? next : null, inboxChanged, receiptsChanged, accepted);
        settings = next;
        inboxChanged = receiptsChanged = false;
        if (replies.Count != 0)
        {
            Wake();
        }
        visibility = Profile.Visibility;
        pending = Profile.Pending;
        notices.Clear();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(update, JsonSerializerOptions.Web);
        if (bytes.Length > MaximumBytes)
        {
            Close();
            return null;
        }

        return socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }
}
