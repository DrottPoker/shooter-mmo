using System;
using System.Collections.Generic;
using System.Linq;

namespace Mmorpg.Client.Networking
{
    [Serializable]
    public sealed class MailSettings
    {
        public string[] names;
        public string character;
        public bool everyone;
        public string mutedUntil;
    }

    [Serializable]
    public sealed class MailThread
    {
        public string id;
        public string name;
        public string own;
        public bool muted;
        public int unread;
        public string cursor;
    }

    [Serializable]
    public sealed class PrivateLetter
    {
        public string id;
        public string conversation;
        public string author;
        public string body;
        public string sent;
        public bool mine;
        public int receipt;
    }

    [Serializable]
    public sealed class InboxPage
    {
        public MailThread[] threads;
        public bool more;
        public int unread;
        public int alerts;
        public PrivateLetter[] delivery;
    }

    [Serializable]
    public sealed class HistoryPage
    {
        public MailThread thread;
        public PrivateLetter[] messages;
        public bool more;
    }

    [Serializable]
    internal sealed class MailConfirmation
    {
        public string id;
        public string message;
    }

    // One account owns the pending send, even while scenes or sockets change.
    public sealed class PrivateMailbox
    {
        private static readonly string Empty = Guid.Empty.ToString();
        private readonly Func<SocialIntent, bool> send;
        private readonly HashSet<string> read = new HashSet<string>();
        private SocialIntent pending;
        private string chosen;
        private bool inboxBusy;
        private bool inboxDirty;
        private bool historyBusy;
        private bool browsing;
        private bool fromFriend;
        private bool historyDirty;

        internal PrivateMailbox(Func<SocialIntent, bool> queue) => send = queue;

        public MailSettings Settings { get; private set; }
        public InboxPage Inbox { get; private set; }
        public HistoryPage History { get; private set; }
        public string Error { get; private set; }
        public string Draft { get; set; } = "";
        public string Address { get; private set; }
        public string Name { get; private set; }
        public string InboxBefore { get; private set; } = Empty;
        public string HistoryBefore { get; private set; } = Empty;
        public bool OlderInbox => InboxBefore != Empty;
        public bool OlderHistory => HistoryBefore != Empty;
        public bool Writing => Name != null;
        public bool Sending => pending != null;
        public string AsName => !string.IsNullOrEmpty(Settings?.character) ? Settings.character : chosen;

        public void NextCharacter()
        {
            var names = Settings?.names;
            if (names != null && names.Length > 0 && string.IsNullOrEmpty(Settings.character))
            {
                chosen = names[(Array.IndexOf(names, chosen) + 1) % names.Length];
            }
        }

        public void Offline()
        {
            Settings = null;
            Inbox = null;
            History = null;
            inboxBusy = historyBusy = false;
            inboxDirty = historyDirty = false;
            read.Clear();
        }

        internal void Sync(SocialUpdate update)
        {
            if (update.mail?.names != null)
            {
                Settings = update.mail;
                if (!Settings.names.Contains(chosen))
                {
                    chosen = Settings.names.FirstOrDefault();
                }
            }

            var snapshot = update.type == "snapshot";
            if (snapshot && pending != null)
            {
                send(pending);
            }

            inboxDirty |= snapshot || update.inboxChanged;
            historyDirty |= snapshot || update.inboxChanged || update.receiptsChanged;
            Flush();
        }

        public void Flush()
        {
            if (Settings == null)
            {
                return;
            }

            if (inboxDirty && !inboxBusy && send(new SocialIntent { action = "inbox", before = InboxBefore }))
            {
                inboxBusy = true;
                inboxDirty = false;
            }

            if (historyDirty && !historyBusy && browsing &&
                send(new SocialIntent { action = "history", id = Address, before = HistoryBefore }))
            {
                historyBusy = true;
                historyDirty = false;
            }
        }

        public void PageInbox(string before = null)
        {
            InboxBefore = before ?? Empty;
            inboxDirty = true;
            Flush();
        }

        public void PageHistory(string before = null)
        {
            HistoryBefore = before ?? Empty;
            History = null;
            read.Clear();
            historyDirty = true;
            Flush();
        }

        public void Open(string name = null, string id = null, bool existing = false, bool friend = false)
        {
            if (Sending)
            {
                return;
            }

            Address = id;
            Name = name;
            browsing = existing || friend;
            fromFriend = friend;
            Error = null;
            Draft = "";
            PageHistory();
        }

        public bool Submit()
        {
            if (Sending || string.IsNullOrWhiteSpace(Draft) || !Writing || string.IsNullOrEmpty(AsName))
            {
                return false;
            }

            var intent = new SocialIntent
            {
                action = "send", id = Address ?? Empty, to = Address == null ? Name : null, asName = AsName,
                sendId = Guid.NewGuid().ToString(), value = Draft
            };
            if (!send(intent))
            {
                Error = "limited";
                return false;
            }

            pending = intent;
            Error = null;
            return true;
        }

        public void MarkDisplayed(List<string> ids)
        {
            if (ids.Count == 0)
            {
                return;
            }

            var fresh = ids.Where(id => !read.Contains(id)).ToArray();
            if (fresh.Length > 0 && send(new SocialIntent { action = "read", ids = fresh }))
            {
                read.UnionWith(fresh);
            }
        }

        internal bool Apply(SocialUpdate update)
        {
            switch (update.type)
            {
                case "inbox":
                    inboxBusy = false;
                    if (update.before == InboxBefore && update.inbox != null)
                    {
                        Inbox = update.inbox;
                        var delivery = Inbox.delivery;
                        if (delivery != null && delivery.Length > 0)
                        {
                            var ids = delivery.Select(m => m.id).ToArray();
                            inboxDirty |= !send(new SocialIntent { action = "delivered", ids = ids });
                            Inbox.delivery = null;
                        }
                    }

                    break;
                case "history":
                    historyBusy = false;
                    if (browsing && update.id == Address && update.before == HistoryBefore)
                    {
                        History = update.history;
                        if (History?.thread == null || string.IsNullOrEmpty(History.thread.id))
                        {
                            History = null;
                            if (!fromFriend && !Sending)
                            {
                                Open();
                                Error = "unavailable";
                                PageInbox();
                            }
                        }
                        else
                        {
                            if (fromFriend)
                            {
                                Address = History.thread.id;
                                fromFriend = false;
                            }

                            Name = History.thread.name;
                            read.IntersectWith(History.messages.Select(m => m.id));
                        }
                    }

                    break;
                case "sent":
                    if (pending == null || pending.sendId != update.sendId)
                    {
                        return true;
                    }

                    pending = null;
                    Error = update.error;
                    if (!string.IsNullOrEmpty(update.result?.message))
                    {
                        Open(Name, update.result.id, true);
                        PageInbox();
                    }

                    break;
                default:
                    return false;
            }

            Flush();
            return true;
        }
    }
}
