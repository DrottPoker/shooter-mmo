using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Networking;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // One window per scene, backed by the same account connection.
    public sealed partial class SocialWindow : MonoBehaviour
    {
        private const int PageSize = 8;
        private static readonly string[] Tabs = { "ui/social/friends", "ui/social/requests", "ui/social/blocks", "ui/mail/messages" };
        private static readonly string[] Empty = { "ui/social/empty-friends", "ui/social/empty-requests", "ui/social/empty-blocks" };
        private static readonly string[] Preferences = { "visible", "dnd", "invisible" };
        private UiWindowManager manager;
        private UiTheme theme;
        private TextCatalog texts;
        private SocialClient client;
        private IChatConnection chat;
        private Button toggle;
        private UiWindow window;
        private TMP_InputField nameField;
        private RectTransform root;
        private Transform list;
        private readonly List<ContactView> contacts = new List<ContactView>(PageSize);
        private int displayedPage;
        private int displayedPages;
        private TMP_Text description;
        private TMP_Text feedback;
        private readonly Button[] tabs = new Button[Tabs.Length];
        private readonly Button[] preferences = new Button[3];
        private int tab;
        private int page;
        private float lastActivity;
        private bool dirty;
        private Vector2 fitted;
        private string confirmName;
        private string confirmId;

        public bool IsOpen => window != null && window.IsOpen;

        public void Initialize(UiTheme uiTheme, UiWindowManager windows, TextCatalog catalog,
            SocialClient social, IChatConnection connection, WorldExit exit = null, bool inWorld = true)
        {
            manager = windows;
            theme = uiTheme;
            texts = catalog;
            client = social;
            worldExit = exit;
            client.ShardAccepted += Accepted;
            chat = connection;
            lastActivity = Time.unscaledTime;
            root = (RectTransform)UiCanvas.Create(transform, "SocialCanvas", UiLayer.Social, true).transform;
            toggle = inWorld
                ? UiFactory.HudButton(theme, root, texts.Get("ui/social/toggle"), Toggle)
                : UiFactory.Button(theme, root, texts.Get("ui/social/toggle"), Toggle);
            HudLayout.PlaceSocial((RectTransform)toggle.transform, theme, inWorld);
            manager.SetCommand(UiCommand.ToggleSocial, Toggle);
            client.Changed += Changed;
            Changed();
        }

        private string Status(string status) => texts.Get(status switch
        {
            "visible" => "ui/social/visible",
            "dnd" => "ui/social/dnd",
            "invisible" => "ui/social/invisible",
            "away" => "ui/social/away",
            "select" => "ui/social/select",
            "world" => "ui/social/world",
            "offline" => "ui/social/offline",
            "sent" => "ui/social/sent",
            "incoming" => "ui/social/incoming",
            _ => "ui/social/online"
        });

        private void OnDestroy()
        {
            if (manager != null)
            {
                manager.ClearCommand(UiCommand.ToggleSocial, Toggle);
            }

            if (client != null)
            {
                client.Changed -= Changed;
                client.ShardAccepted -= Accepted;
            }
        }

        private void Update()
        {
            var mouse = Mouse.current;
            if ((Keyboard.current != null && Keyboard.current.anyKey.isPressed) ||
                (mouse != null && (mouse.delta.ReadValue() != Vector2.zero || mouse.leftButton.isPressed ||
                    mouse.rightButton.isPressed || mouse.scroll.ReadValue() != Vector2.zero)))
            {
                lastActivity = Time.unscaledTime;
            }

            client.SetAway(Time.unscaledTime - lastActivity >= 300f);
            if (IsOpen && (dirty || root.rect.size != fitted))
            {
                Refresh();
            }
        }

        private void Changed()
        {
            if (accepting != null && (!client.Connected || client.Notice == "limited" ||
                !client.Rows.Any(r => r.id == accepting.OfferId)))
            {
                accepting = null;
            }

            var requests = client.Rows.Count(r => r.kind == "incoming" || r.kind == "shardInvite") + (client.Mail.Inbox?.alerts ?? 0);
            var badge = client.Visibility == "dnd" || requests == 0 ? "" : " (" + requests + ")";
            UiFactory.SetButtonLabel(toggle, client.Connected ? texts.Get("ui/social/toggle") + badge : texts.Get("ui/social/retry") + " [O]");
            dirty = true;
        }

        private void Toggle() => Open(!IsOpen);

        private void Open(bool show)
        {
            if (window == null)
            {
                Build();
            }

            if (!show)
            {
                accepting = null;
            }

            window.SetOpen(show);
            confirmName = confirmId = null;
            if (show)
            {
                window.Focus();
                Refresh();
            }
        }

        internal void FromChat(string character, bool block)
        {
            Open(true);
            nameField.text = character;
            if (block)
            {
                Confirm(character, null);
            }
            else
            {
                Select(1);
            }
        }

        private void Build()
        {
            window = UiWindow.Create(theme, root, "Social", null, texts.Get("ui/social/title"), 640f);
            window.Place(new Vector2(0.5f, 0.5f), Vector2.zero);
            window.CloseRequested += () => Open(false);
            window.Attach(manager, UiLayer.Windows);
            var presence = Row(window.Body, "Visibility");
            var navigation = Row(window.Body, "Categories");
            for (var i = 0; i < 3; i++)
            {
                var index = i;
                preferences[i] = UiFactory.Button(theme, presence, Status(Preferences[i]),
                    () => Submit("visibility", Preferences[index]));
                tabs[i] = UiFactory.Button(theme, navigation, texts.Get(Tabs[i]), () => Select(index));
            }

            tabs[MailTab] = UiFactory.Button(theme, navigation, texts.Get("ui/mail/messages"), () => Select(MailTab));
            description = Label(window.Body, "Privacy", "", theme.MutedTextColor, 42);
            var search = Row(window.Body, "Find", theme.FieldHeight);
            nameField = UiFactory.Field(theme, search, "CharacterName", "", texts.Get("ui/social/hint"), null, TMP_InputField.ContentType.Standard);
            nameField.characterLimit = 48;
            nameField.textComponent.parseCtrlCharacters = false;
            UiFactory.Button(theme, search, texts.Get("ui/social/add"), () => Submit("request", nameField.text.Trim()), UiButtonTone.Primary, 128);
            UiFactory.Button(theme, search, texts.Get("ui/social/block"), () => Confirm(nameField.text.Trim(), null), UiButtonTone.Danger, 98);
            BuildMail(search);
            feedback = Label(window.Body, "Feedback", "", theme.WarningColor, 28);
            list = UiFactory.Column(window.Body, "Contacts", 6).transform;
        }

        private Transform Row(Transform parent, string name, float height = 36) =>
            UiFactory.Row(parent, name, height, theme.ControlGap).transform;

        private TMP_Text Label(Transform parent, string name, string text, Color color, float height)
        {
            var label = UiFactory.BodyText(theme, parent, name, theme.BodySize, color, TextAlignmentOptions.MidlineLeft, text);
            label.richText = false;
            label.parseCtrlCharacters = false;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.textWrappingMode = TextWrappingModes.Normal;
            UiFactory.Layout(label, 0f, height, 1f);
            return label;
        }

        private void Select(int index)
        {
            accepting = null;
            scrollToTop = true;
            tab = index;
            if (tab == MailTab && !client.Mail.Writing)
            {
                client.Mail.PageInbox();
            }
            page = 0;
            confirmName = confirmId = null;
            dirty = true;
        }

        private void Confirm(string name, string id)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            confirmName = name;
            confirmId = id;
            dirty = true;
        }

        private void Submit(string action, string value = null, string id = null)
        {
            if (!client.Send(action, value, id))
            {
                feedback.text = texts.Get("ui/social/unavailable");
                feedback.gameObject.SetActive(true);
                window.FitBody();
                return;
            }

            if (action == "block" && chat != null)
            {
                var message = chat.History.LastOrDefault(m => string.Equals(m.Name, value, StringComparison.OrdinalIgnoreCase));
                chat.TrySilence(message?.MessageId ?? Guid.Empty, value);
            }

            if (action == "request" || action == "block")
            {
                nameField.text = "";
                Select(action == "request" ? 1 : 2);
            }
        }

        private static int Category(SocialRow row) => row.kind == "friend" ? 0 : row.kind == "block" ? 2 : 1;

        internal void Refresh()
        {
            dirty = false;
            fitted = root.rect.size;
            window.SetMaximumHeight(Mathf.Max(300, fitted.y - 128));
            window.SetDetail(client.Connected ? Status(client.Visibility) : texts.Get("ui/social/retry"));
            for (var i = 0; i < tabs.Length; i++)
            {
                tabs[i].interactable = i != tab;
                var count = i == MailTab ? client.Mail.Inbox?.unread ?? 0 : client.Rows.Count(r => Category(r) == i);
                UiFactory.SetButtonLabel(tabs[i], texts.Get(Tabs[i]) + " (" + count + ")");
            }

            for (var i = 0; i < preferences.Length; i++)
            {
                preferences[i].interactable = client.Connected && client.Visibility != Preferences[i];
            }

            description.text = texts.Get(confirmName != null || tab == 2 ? "ui/social/blocked" :
                client.Visibility == "invisible" ? "ui/social/hidden" :
                client.Visibility == "dnd" ? "ui/social/quiet" : "ui/social/privacy");
            feedback.text = !client.Connected ? texts.Get("ui/social/outage") : client.Pending ? texts.Get("ui/social/pending") :
                client.Notice == "limited" ? texts.Get("ui/social/limited") : client.Notice != null ? texts.Get("ui/social/unavailable") : "";
            RefreshInvitationState();
            RefreshMail();
            feedback.gameObject.SetActive(feedback.text.Length != 0);

            if (!client.Connected || confirmName != null || tab == MailTab)
            {
                ClearList();
            }

            if (confirmName != null)
            {
                var confirm = Row(list, "Confirm");
                Label(confirm, "Target", confirmName, theme.TextColor, 36);
                UiFactory.Button(theme, confirm, texts.Get("ui/social/clear"), () => Select(tab), UiButtonTone.Normal, 84);
                UiFactory.Button(theme, confirm, texts.Get("ui/social/confirm"), () => Submit("block", confirmName, confirmId),
                    UiButtonTone.Danger, 164);
            }
            else if (client.Connected && tab == MailTab)
            {
                DrawMail();
            }
            else if (client.Connected)
            {
                DrawList();
            }

            window.FitBody();
        }

        private void ClearList()
        {
            contacts.Clear();
            UiFactory.ClearChildren(list);
        }

        // Reuse a page only while every button still refers to the same action and recipient.
        // Shard invitations have their own acceptance state and are always bound afresh.
        private sealed class ContactView
        {
            public (string Id, string Kind, string Name, string Character, bool Invite) Actions;
            public TMP_Text Label;
        }

        private (string, string, string, string, bool) ActionsFor(SocialRow item) =>
            (item.id, item.kind, item.name, item.character, item.kind == "friend" && CanInvite(item));

        private bool UpdateContacts(SocialRow[] items, int pages)
        {
            if (contacts.Count == 0 || contacts.Count != items.Length || page != displayedPage || pages != displayedPages)
            {
                return false;
            }

            for (var index = 0; index < items.Length; index++)
            {
                var item = items[index];
                var contact = contacts[index];
                if (contact.Actions != ActionsFor(item))
                {
                    return false;
                }

                contact.Label.text = Describe(item);
                contact.Label.color = ContactColor(item);
            }

            return true;
        }

        private Color ContactColor(SocialRow item) => item.status == "offline" ? theme.MutedTextColor : theme.TextColor;

        private void DrawList()
        {
            var items = client.Rows.Where(r => Category(r) == tab).OrderByDescending(r => r.kind == "shardInvite")
                .ThenBy(r => r.kind == "sent" || r.status == "offline")
                .ThenBy(r => r.name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (items.Length == 0)
            {
                ClearList();
                Label(list, "Empty", texts.Get(Empty[tab]), theme.MutedTextColor, 48);
                return;
            }

            var pages = (items.Length + PageSize - 1) / PageSize;
            page = Mathf.Clamp(page, 0, pages - 1);
            var visible = items.Skip(page * PageSize).Take(PageSize).ToArray();
            if (UpdateContacts(visible, pages))
            {
                return;
            }

            ClearList();
            displayedPage = page;
            displayedPages = pages;
            foreach (var item in visible)
            {
                var row = Row(list, "Contact", 52);
                if (item.kind == "shardInvite")
                {
                    DrawInvitation(row, item);
                    continue;
                }

                contacts.Add(new ContactView
                {
                    Actions = ActionsFor(item),
                    Label = Label(row, "Player", Describe(item), ContactColor(item), 52)
                });
                DrawActions(row, item);
            }

            if (contacts.Count != visible.Length)
            {
                contacts.Clear();
            }

            if (pages > 1)
            {
                var pager = Row(list, "Pages");
                UiFactory.Button(theme, pager, texts.Get("ui/social/previous"), () => { page--; dirty = true; }).interactable = page > 0;
                Label(pager, "Page", (page + 1) + " / " + pages, theme.TextColor, 36).alignment = TextAlignmentOptions.Center;
                UiFactory.Button(theme, pager, texts.Get("ui/social/next"), () => { page++; dirty = true; }).interactable = page + 1 < pages;
            }
        }

        private void DrawActions(Transform row, SocialRow item)
        {
            if (item.kind == "block")
            {
                UiFactory.Button(theme, row, texts.Get("ui/social/unblock"), () => Submit("unblock", null, item.id), UiButtonTone.Normal, 112);
                return;
            }

            if (item.kind == "friend")
            {
                if (CanInvite(item))
                {
                    UiFactory.Button(theme, row, texts.Get("ui/visit/invite"), () => Submit("inviteShard", null, item.id),
                        UiButtonTone.Normal, 112);
                }

                UiFactory.Button(theme, row, texts.Get("ui/mail/message"), () => Compose(item.name, item.id),
                    UiButtonTone.Primary, 100);
            }

            if (item.kind == "incoming")
            {
                UiFactory.Button(theme, row, texts.Get("ui/social/accept"), () => Submit("accept", null, item.id), UiButtonTone.Primary, 92);
            }

            var remove = item.kind == "friend" ? "ui/social/remove" : item.kind == "sent" ? "ui/social/cancel" : "ui/social/decline";
            UiFactory.Button(theme, row, texts.Get(remove), () => Submit("remove", null, item.id), UiButtonTone.Normal, 94);
            UiFactory.Button(theme, row, texts.Get("ui/social/block"), () => Confirm(string.IsNullOrEmpty(item.character) ? item.name : item.character, item.id), UiButtonTone.Danger, 84);
        }

        private string Describe(SocialRow item)
        {
            if (item.kind == "block")
            {
                return item.name;
            }

            var detail = Status(item.kind == "friend" ? item.status : item.kind);
            if (!string.IsNullOrEmpty(item.character))
            {
                if (CanInvite(item))
                {
                    var name = item.name == item.character ? item.name : item.name + " / " + item.character;
                    return name + "\n" + (item.status == "world" ? "" : detail + "   ") + item.shard;
                }

                detail += "   " + item.character + " / " + item.shard;
            }
            else if (DateTime.TryParse(item.lastVisible, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var seen))
            {
                detail += "   " + texts.Format("ui/social/last",
                    MessageArgument.Text("time", seen.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
            }

            return item.name + "\n" + detail;
        }
    }
}
