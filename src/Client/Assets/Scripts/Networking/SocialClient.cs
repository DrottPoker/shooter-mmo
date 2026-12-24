using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using UnityEngine;

namespace Mmorpg.Client.Networking
{
    [Serializable]
    public sealed class SocialRow
    {
        public string id;
        public string name;
        public string kind;
        public string status;
        public string character;
        public string shard;
        public string shardId;
        public string lastVisible;
    }

    [Serializable]
    internal sealed class SocialUpdate
    {
        public string type;
        public string visibility;
        public string filter;
        public SocialRow[] rows;
        public string[] removed;
        public string[] notices;
        public string acceptedInvite;
        public MailSettings mail;
        public bool inboxChanged;
        public bool receiptsChanged;
        public string id;
        public string before;
        public InboxPage inbox;
        public HistoryPage history;
        public string sendId;
        public MailConfirmation result;
        public string error;
    }

    [Serializable]
    internal sealed class SocialIntent
    {
        public int version;
        public string action;
        public string value;
        public string id = Guid.Empty.ToString();
        public string before = Guid.Empty.ToString();
        public string sendId = Guid.Empty.ToString();
        public string to;
        public string asName;
        public string[] ids;
    }

    // One account socket across scenes. All state changes run on the Unity thread.
    public sealed class SocialClient : MonoBehaviour
    {
        private const int MaximumBytes = 256 * 1024;
        private readonly Dictionary<string, SocialRow> rows = new Dictionary<string, SocialRow>();
        private readonly Queue<byte[]> commands = new Queue<byte[]>();
        private IClientSession session;
        private ApiClient api;
        private ClientWebSocket socket;
        private CancellationTokenSource lifetime;
        private Coroutine loop;
        private bool away;
        private int retry;

        private PrivateMailbox mailbox;
        public PrivateMailbox Mail => mailbox ??= new PrivateMailbox(QueueIntent);
        private ShardVisit visit;
        public event Action Changed;
        public event Action<string> ShardAccepted;

        // DirectoryService refused a ticket because the account session ended. SocialService closes the
        // connection when that happens, so the ticket for the next one is what finds out.
        public event Action<ApiError> AccountSessionRefused;
        public string CurrentShardId => session?.ActiveSimulationSession?.shardId;
        public string CurrentCharacterId => session?.ActiveSimulationSession?.characterId ?? session?.SelectedCharacter?.id;
        public string CurrentWorldSession => session?.ActiveSimulationSession?.simulationSessionId;

        public void RememberVisit(ShardVisit destination) => visit = destination;

        public ShardVisit TakeVisit()
        {
            var destination = visit;
            visit = null;
            return destination;
        }

        public IEnumerable<SocialRow> Rows => rows.Values;
        public bool Connected { get; private set; }
        public string Visibility { get; private set; }
        public string Notice { get; private set; }
        public bool Pending { get; private set; }

        public void Initialize(IClientSession account, ApiClient client)
        {
            session = account;
            api = client;
            session.SignedIn += Connect;
            session.SignedOut += Disconnect;
            session.SelectionChanged += Hint;
            session.WorldEntered += Entered;
            session.WorldLeft += Hint;
            if (session.IsAuthenticated)
            {
                Connect();
            }
        }

        public bool Send(string action, string value = null, string id = null)
        {
            if (action == "acceptShard")
            {
                Notice = null;
            }

            return QueueIntent(new SocialIntent { action = action, value = value, id = id ?? Guid.Empty.ToString() });
        }

        private bool QueueIntent(SocialIntent intent)
        {
            if (!Connected || commands.Count >= 16)
            {
                return false;
            }

            commands.Enqueue(Encoding.UTF8.GetBytes(JsonUtility.ToJson(intent)));
            return true;
        }

        public void SetAway(bool idle)
        {
            if (away != idle && Send("activity", idle ? "away" : "active"))
            {
                away = idle;
            }
        }

        private void Entered()
        {
            visit = null;
            Hint();
        }

        private void Hint() => Send("hint");

        private static byte[] Hello(string ticket) =>
            Encoding.UTF8.GetBytes(JsonUtility.ToJson(new SocialIntent { version = 3, action = "hello", value = ticket }));

        private void Connect()
        {
            Disconnect();
            loop = StartCoroutine(Run());
        }

        internal static Uri Address(string gameAddress)
        {
            var uri = new UriBuilder(gameAddress) { Path = "/social", Query = "", Fragment = "" };
            if (uri.Scheme == "https")
            {
                uri.Scheme = "wss";
            }
            else
            {
                uri.Scheme = "ws";
                uri.Port = 5010;
            }

            return uri.Uri;
        }

        private IEnumerator Run()
        {
            retry = 1;
            var url = session.Settings.DirectoryServiceBaseUrl;
            while (session.IsAuthenticated)
            {
                string ticket = null;
                ApiError refusal = null;
                yield return api.CreateSocialTicket(url, session.SessionToken, result => ticket = result.ticket, error => refusal = error);
                if (refusal != null && refusal.IsUnauthorized)
                {
                    AccountSessionRefused?.Invoke(refusal);
                    yield break;
                }

                if (!string.IsNullOrEmpty(ticket))
                {
                    lifetime = new CancellationTokenSource();
                    lifetime.CancelAfter(TimeSpan.FromSeconds(10));
                    var task = Pump(Address(url), ticket, lifetime.Token);
                    while (!task.IsCompleted)
                    {
                        yield return null;
                    }

                    // A connection failure only takes social features offline.
                    _ = task.Exception;
                }

                Clear();
                yield return new WaitForSecondsRealtime(retry);
                retry = Math.Min(30, retry * 2);
            }
        }

        private async Task Pump(Uri address, string ticket, CancellationToken token)
        {
            var connection = socket = new ClientWebSocket();
            await connection.ConnectAsync(address, token);
            await connection.SendAsync(new ArraySegment<byte>(Hello(ticket)),
                WebSocketMessageType.Text, true, token);
            var buffer = new byte[MaximumBytes];
            var count = 0;
            while (!token.IsCancellationRequested)
            {
                var read = connection.ReceiveAsync(new ArraySegment<byte>(buffer, count, buffer.Length - count), token);
                while (!read.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();
                    mailbox?.Flush();
                    if (commands.Count == 0)
                    {
                        await Task.Yield();
                    }
                    else
                    {
                        await connection.SendAsync(new ArraySegment<byte>(commands.Dequeue()),
                            WebSocketMessageType.Text, true, token);
                    }
                }

                var frame = await read;
                token.ThrowIfCancellationRequested();
                if (frame.MessageType != WebSocketMessageType.Text)
                {
                    return;
                }

                count += frame.Count;
                if (frame.EndOfMessage)
                {
                    if (!Apply(JsonUtility.FromJson<SocialUpdate>(Encoding.UTF8.GetString(buffer, 0, count))))
                    {
                        return;
                    }

                    lifetime.CancelAfter(Timeout.Infinite);
                    count = 0;
                }
                else if (count == buffer.Length)
                {
                    return;
                }
            }
        }

        internal bool Apply(SocialUpdate update)
        {
            if (Connected && update != null && Mail.Apply(update))
            {
                Changed?.Invoke();
                return true;
            }

            if (update == null || update.rows == null || update.removed == null)
            {
                return false;
            }

            if (update.type == "snapshot")
            {
                rows.Clear();
                Connected = true;
                retry = 1;
            }
            else if (!Connected || update.type != "delta")
            {
                return false;
            }

            foreach (var id in update.removed)
            {
                rows.Remove(id);
            }

            foreach (var row in update.rows)
            {
                rows[row.id] = row;
            }

            if (!string.IsNullOrEmpty(update.visibility))
            {
                Visibility = update.visibility;
            }

            if (!string.IsNullOrEmpty(update.filter))
            {
                Pending = update.filter == "pending";
            }

            Mail.Sync(update);
            if (update.type == "delta" && !string.IsNullOrEmpty(update.acceptedInvite))
            {
                ShardAccepted?.Invoke(update.acceptedInvite);
            }

            Notice = update.notices != null && update.notices.Length > 0 ? update.notices[0] : null;
            Changed?.Invoke();
            return true;
        }

        private void Clear()
        {
            lifetime?.Cancel();
            socket?.Dispose();
            lifetime?.Dispose();
            lifetime = null;
            socket = null;
            commands.Clear();
            mailbox?.Offline();
            rows.Clear();
            Connected = away = Pending = false;
            Notice = Visibility = null;
            Changed?.Invoke();
        }

        private void Disconnect()
        {
            if (loop != null)
            {
                StopCoroutine(loop);
                loop = null;
            }

            mailbox = null;
            visit = null;
            Clear();
        }

        private void OnDestroy()
        {
            if (session != null)
            {
                session.SignedIn -= Connect;
                session.SignedOut -= Disconnect;
                session.SelectionChanged -= Hint;
                session.WorldEntered -= Entered;
                session.WorldLeft -= Hint;
            }

            Disconnect();
        }
    }
}
