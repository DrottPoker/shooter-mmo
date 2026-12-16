using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    public sealed partial class SocialWindow
    {
        private const int MailTab = 3;
        private readonly Dictionary<string, RectTransform> unread = new Dictionary<string, RectTransform>();
        private readonly Vector3[] corners = new Vector3[4];
        private readonly List<string> displayed = new List<string>();
        private TMP_InputField draft;
        private Button post;
        private Button write;
        private ScrollRect scroll;
        private bool scrollToTop;
        private int drawn;

        private void BuildMail(Transform search)
        {
            scroll = window.Body.GetComponentInParent<ScrollRect>(true);
            write = UiFactory.Button(theme, search, texts.Get("ui/mail/message"), () =>
                Compose(nameField.text.Trim()), UiButtonTone.Primary, 120);
            draft = UiFactory.Field(theme, window.Footer, "PrivateMessage", "", texts.Get("ui/mail/write"),
                null, TMP_InputField.ContentType.Standard);
            draft.characterLimit = 1000;
            draft.textComponent.parseCtrlCharacters = false;
            draft.onValueChanged.AddListener(value => client.Mail.Draft = value);
            draft.onSubmit.AddListener(_ => SendLetter());
            post = UiFactory.Button(theme, window.Footer, texts.Get("ui/mail/send"), SendLetter, UiButtonTone.Primary, 110);
        }

        internal void Compose(string name, string contact = null)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            Open(true);
            client.Mail.Open(name, contact, friend: contact != null);
            Select(MailTab);
            Refresh();
            draft.ActivateInputField();
        }

        private void SendLetter()
        {
            if (client.Connected && tab == MailTab && client.Mail.Writing)
            {
                client.Mail.Submit();
                dirty = true;
                scrollToTop = true;
            }
        }

        private void RefreshMail()
        {
            unread.Clear();
            var mail = client.Mail;
            var messages = tab == MailTab;
            var composing = messages && mail.Writing;
            var search = nameField.transform.parent;
            search.gameObject.SetActive(!composing);
            foreach (Transform child in search)
            {
                if (child != nameField.transform)
                {
                    child.gameObject.SetActive((child == write.transform) == messages);
                }
            }

            draft.gameObject.SetActive(composing);
            post.gameObject.SetActive(composing);
            description.gameObject.SetActive(!composing);
            if (!messages)
            {
                return;
            }

            description.text = texts.Get("ui/mail/tip");
            draft.SetTextWithoutNotify(mail.Draft);
            draft.interactable = client.Connected && !mail.Sending;
            post.interactable = draft.interactable && !string.IsNullOrEmpty(mail.AsName);
            UiFactory.SetButtonLabel(post, texts.Get(mail.Sending ? "ui/mail/sending" : "ui/mail/send"));
            if (client.Connected && DateTime.TryParse(mail.Settings?.mutedUntil, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var until) && until.ToUniversalTime() > DateTime.UtcNow)
            {
                feedback.text = texts.Get("ui/mail/until") + " " + LocalTime(until);
            }
            else if (client.Connected && !string.IsNullOrEmpty(mail.Error))
            {
                feedback.text = texts.Get(mail.Error == "limited" ? "ui/mail/limited" :
                    mail.Error == "invalid" ? "ui/mail/invalid" : "ui/mail/unavailable");
            }
        }

        private void DrawMail()
        {
            var mail = client.Mail;
            if (mail.Settings == null)
            {
                Label(list, "Loading", texts.Get("ui/mail/loading"), theme.MutedTextColor, 36);
                return;
            }

            if (mail.Writing)
            {
                DrawConversation(mail);
            }
            else
            {
                DrawInbox(mail);
            }
        }

        private void DrawInbox(PrivateMailbox mail)
        {
            var options = Row(list, "Audience");
            Label(options, "Allow", texts.Get("ui/mail/allow"), theme.TextColor, 36);
            UiFactory.Button(theme, options, texts.Get("ui/mail/friends"), () => Submit("audience", "friends"),
                UiButtonTone.Normal, 140).interactable = mail.Settings.everyone;
            UiFactory.Button(theme, options, texts.Get("ui/mail/everyone"), () => Submit("audience", "everyone"),
                UiButtonTone.Normal, 125).interactable = !mail.Settings.everyone;
            var inbox = mail.Inbox;
            if (inbox == null || inbox.threads.Length == 0)
            {
                Label(list, "Empty", texts.Get(inbox == null ? "ui/mail/loading" : "ui/mail/empty"), theme.MutedTextColor, 52);
            }
            else
            {
                foreach (var item in inbox.threads)
                {
                    var row = Row(list, "Thread", 48);
                    var name = item.name + (string.IsNullOrEmpty(item.own) ? "" : "   " + texts.Get("ui/mail/own") + " " + item.own);
                    if (item.muted)
                    {
                        name += "   " + texts.Get("ui/mail/muted");
                    }

                    if (item.unread > 0)
                    {
                        name += "\n" + texts.Get("ui/mail/new") + "   " + item.unread;
                    }

                    Label(row, "Name", name, item.unread > 0 ? theme.AccentColor : theme.TextColor, 48);
                    UiFactory.Button(theme, row, texts.Get("ui/mail/open"), () =>
                    {
                        mail.Open(item.name, item.id, true);
                        scrollToTop = dirty = true;
                    }, UiButtonTone.Primary, 94);
                    MuteButton(row, item);
                }
            }

            Pager(mail.OlderInbox, inbox?.more == true,
                () => mail.PageInbox(), () => mail.PageInbox(inbox.threads.Last().cursor));
        }

        private void MuteButton(Transform parent, MailThread item)
        {
            UiFactory.Button(theme, parent, texts.Get(item.muted ? "ui/mail/unmute" : "ui/mail/mute"),
                () => Submit("mute", item.muted ? "off" : "on", item.id), UiButtonTone.Normal, 110);
        }

        private void DrawConversation(PrivateMailbox mail)
        {
            var header = Row(list, "Conversation");
            UiFactory.Button(theme, header, texts.Get("ui/mail/inbox"), () =>
            {
                mail.Open();
                mail.PageInbox();
                scrollToTop = dirty = true;
            }, UiButtonTone.Normal, 88).interactable = !mail.Sending;
            Label(header, "Recipient", mail.Name, theme.AccentColor, 36);
            var history = mail.History;
            if (history != null)
            {
                MuteButton(header, history.thread);
            }

            var author = Row(list, "Sender");
            Label(author, "WriteAs", texts.Get("ui/mail/as"), theme.MutedTextColor, 36);
            if (mail.Settings.names.Length > 1 && string.IsNullOrEmpty(mail.Settings.character))
            {
                UiFactory.Button(theme, author, mail.AsName + "  >", () =>
                {
                    mail.NextCharacter();
                    dirty = true;
                }, UiButtonTone.Normal, 264).interactable = !mail.Sending;
            }
            else
            {
                Label(author, "Author", mail.AsName ?? texts.Get("ui/mail/none"), theme.TextColor, 36);
            }

            if (history == null || history.messages.Length == 0)
            {
                Label(list, "Start", texts.Get(mail.OlderHistory ? "ui/mail/history" : "ui/mail/start"), theme.MutedTextColor, 44);
            }
            else
            {
                foreach (var message in history.messages)
                {
                    var time = DateTime.TryParse(message.sent, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var sent)
                        ? LocalTime(sent) : "";
                    var state = message.mine ? "   " + texts.Get(message.receipt == 2 ? "ui/mail/read" :
                        message.receipt == 1 ? "ui/mail/delivered" : "ui/mail/sent") : "";
                    Label(list, "By", message.author + "   " + time + state,
                        message.mine ? theme.MutedTextColor : theme.AccentColor, 22);
                    var body = Label(list, "Letter", message.body, theme.TextColor, 28);
                    body.overflowMode = TextOverflowModes.Overflow;
                    var width = window.Body.rect.width > 176 ? window.Body.rect.width - 16 : 560;
                    var height = Mathf.Ceil(body.GetPreferredValues(message.body, width, Mathf.Infinity).y);
                    UiFactory.Layout(body, 0, Mathf.Max(28, height + 4), 1);
                    if (!message.mine && message.receipt < 2)
                    {
                        unread[message.id] = body.rectTransform;
                    }
                }
            }

            drawn = Time.frameCount;
            Pager(mail.OlderHistory, history?.more == true,
                () => mail.PageHistory(), () => mail.PageHistory(history.messages.Last().id));
        }

        private void Pager(bool older, bool more, Action latest, Action next)
        {
            if (!older && !more)
            {
                return;
            }

            var row = Row(list, "MailPages");
            UiFactory.Button(theme, row, texts.Get("ui/mail/latest"), () =>
            {
                latest();
                scrollToTop = dirty = true;
            }).interactable = older;
            UiFactory.Button(theme, row, texts.Get("ui/mail/older"), () =>
            {
                next();
                scrollToTop = dirty = true;
            }).interactable = more;
        }

        private static string LocalTime(DateTime time) => time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        private void LateUpdate()
        {
            if (!IsOpen || scroll == null)
            {
                return;
            }

            if (scrollToTop)
            {
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = 1;
                scrollToTop = false;
            }

            if (tab != MailTab || unread.Count == 0 || drawn == Time.frameCount || !Application.isFocused ||
                manager.Top?.Canvas == null || manager.Top.Canvas.gameObject != window.gameObject)
            {
                return;
            }

            // Only acknowledge rows the player scrolled into the foreground viewport.
            displayed.Clear();
            var viewport = scroll.viewport;
            foreach (var item in unread)
            {
                item.Value.GetWorldCorners(corners);
                var bottom = viewport.InverseTransformPoint(corners[0]).y;
                var top = viewport.InverseTransformPoint(corners[1]).y;
                if (top > viewport.rect.yMin && bottom < viewport.rect.yMax)
                {
                    displayed.Add(item.Key);
                }
            }

            if (displayed.Count != 0)
            {
                client.Mail.MarkDisplayed(displayed);
            }
        }
    }
}
