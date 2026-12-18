using System.Linq;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class SocialWindowTests
    {
        private GameObject host;
        private SocialClient client;
        private UiWindowManager manager;
        private SocialWindow social;

        [SetUp]
        public void SetUp()
        {
            host = new GameObject("Social test", typeof(EventSystem));
            client = host.AddComponent<SocialClient>();
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            var texts = FixtureTexts.CombatHud();
            manager = host.AddComponent<UiWindowManager>();
            manager.Initialize(theme, texts, null);
            social = host.AddComponent<SocialWindow>();
            social.Initialize(theme, manager, texts, client, null);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(host);
        }

        [Test]
        public void SocialKeyTogglesOnlyOutsideTextFieldsAndEscapeClosesIt()
        {
            manager.Press(UiCommand.ToggleSocial, null);
            Assert.That(social.IsOpen, Is.True);
            Assert.That(manager.OpenEntries.Count, Is.EqualTo(1));
            manager.Press(UiCommand.ToggleSocial, host.GetComponentInChildren<TMP_InputField>());
            Assert.That(social.IsOpen, Is.True);
            manager.Press(UiCommand.ToggleSocial, null);
            Assert.That(social.IsOpen, Is.False);
            manager.Press(UiCommand.ToggleSocial, null);
            manager.Press(UiCommand.Cancel, null);
            Assert.That(social.IsOpen, Is.False);
        }

        [Test]
        public void PresenceUpdatesReuseThePageAndAChangedRecipientGetsNewActions()
        {
            var friend = new SocialRow { id = "ref", name = "Vale", kind = "friend", status = "offline" };
            Assert.That(client.Apply(new SocialUpdate
            {
                type = "snapshot", visibility = "visible", filter = "pending", rows = new[] { friend }, removed = new string[0]
            }), Is.True);
            manager.Press(UiCommand.ToggleSocial, null);
            var label = host.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Player");
            var before = label.text;
            Assert.That(client.Apply(new SocialUpdate
            {
                type = "delta", rows = new[] { new SocialRow { id = "ref", name = "Vale", kind = "friend", status = "online" } },
                removed = new string[0]
            }), Is.True);
            social.Refresh();
            Assert.That(host.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Player"), Is.SameAs(label));
            Assert.That(label.text, Is.Not.EqualTo(before));

            Assert.That(client.Apply(new SocialUpdate
            {
                type = "delta", rows = new[] { new SocialRow { id = "other", name = "Vale", kind = "friend", status = "online" } },
                removed = new[] { "ref" }
            }), Is.True);
            social.Refresh();
            Assert.That(host.GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Player"), Is.Not.SameAs(label));
        }

        [Test]
        public void ReconnectReplacesTheRosterAndDeltasForgetHiddenLocations()
        {
            var friend = new SocialRow { id = "ref", name = "Vale", kind = "friend", status = "world", character = "Ash", shard = "Arena" };
            Assert.That(client.Apply(new SocialUpdate
            {
                type = "snapshot", visibility = "visible", filter = "pending", rows = new[] { friend }, removed = new string[0]
            }), Is.True);
            manager.Press(UiCommand.ToggleSocial, null);
            Assert.That(host.GetComponentsInChildren<TMP_Text>().Any(t => t.text.Contains("Ash / Arena")), Is.True);
            Assert.That(client.Apply(new SocialUpdate
            {
                type = "delta", rows = new[] { new SocialRow { id = "ref", name = "Vale", kind = "friend", status = "offline" } },
                removed = new string[0]
            }), Is.True);
            Assert.That(client.Rows.Single().character, Is.Null);
            Assert.That(client.Pending, Is.True);
            Assert.That(client.Apply(new SocialUpdate
            {
                type = "snapshot", visibility = "invisible", filter = "confirmed",
                rows = new SocialRow[0], removed = new string[0]
            }), Is.True);
            Assert.That(client.Rows, Is.Empty);
            Assert.That(client.Pending, Is.False);
            Assert.That(client.Visibility, Is.EqualTo("invisible"));
        }

        [Test]
        public void VisitRequiresAnExplicitAcceptanceForTheSameOfferCharacterAndWorldSession()
        {
            var offer = new SocialRow { kind = "shardInvite", id = "ref", name = "Vale", shardId = "arena", shard = "Arena" };
            var visit = new ShardVisit(offer, "ash", "session");
            string accepted = null;
            client.ShardAccepted += id => accepted = id;
            client.Apply(new SocialUpdate
            {
                type = "snapshot", rows = new[] { offer }, removed = new string[0], acceptedInvite = "ref"
            });
            Assert.That(accepted, Is.Null);
            Assert.That(client.Rows.Single().shardId, Is.EqualTo("arena"));
            Assert.That(client.TakeVisit(), Is.Null);

            client.Apply(new SocialUpdate
            {
                type = "delta", rows = new SocialRow[0], removed = new[] { "ref" }, acceptedInvite = "ref"
            });
            Assert.That(client.Rows, Is.Empty);
            Assert.That(visit.Matches("other", "ash", "session"), Is.False);
            Assert.That(visit.Matches(accepted, "reed", "session"), Is.False);
            Assert.That(visit.Matches(accepted, "ash", "another"), Is.False);
            Assert.That(visit.Matches(accepted, "ash", "session"), Is.True);
            client.RememberVisit(visit);
            Assert.That(client.TakeVisit(), Is.SameAs(visit));
            Assert.That(client.TakeVisit(), Is.Null);
        }

        [Test]
        public void LostConfirmationRetriesOnceWithTheSameIdentityAndKeepsTheDraftOnRefusal()
        {
            var commands = new System.Collections.Generic.List<SocialIntent>();
            var mailbox = new PrivateMailbox(intent => { commands.Add(intent); return true; });
            var snapshot = new SocialUpdate
            {
                type = "snapshot",
                mail = new MailSettings { names = new[] { "Ash", "Reed" } }
            };
            mailbox.Sync(snapshot);
            mailbox.NextCharacter();
            mailbox.Open("Vale");
            mailbox.Draft = "Hello";
            Assert.That(mailbox.Submit(), Is.True);
            Assert.That(mailbox.Submit(), Is.False);
            mailbox.Offline();
            mailbox.Sync(snapshot);
            var sends = commands.Where(c => c.action == "send").ToArray();
            Assert.That(sends.Length, Is.EqualTo(2));
            Assert.That(sends[0].sendId, Is.EqualTo(sends[1].sendId));
            Assert.That(sends[0].asName, Is.EqualTo("Reed"));
            Assert.That(sends[0].to, Is.EqualTo("Vale"));
            mailbox.Apply(new SocialUpdate { type = "sent", error = "unavailable", sendId = sends[1].sendId });
            Assert.That(mailbox.Draft, Is.EqualTo("Hello"));
            Assert.That(mailbox.Sending, Is.False);
            mailbox.Sync(new SocialUpdate { mail = new MailSettings { names = new[] { "Ash", "Reed" }, character = "Ash" } });
            Assert.That(mailbox.AsName, Is.EqualTo("Ash"));
        }

        [Test]
        public void DeliveryIsSeparateFromReadingAndLatePagesCannotReplaceTheOpenConversation()
        {
            var commands = new System.Collections.Generic.List<SocialIntent>();
            var mailbox = new PrivateMailbox(intent => { commands.Add(intent); return true; });
            var empty = System.Guid.Empty.ToString();
            mailbox.Sync(new SocialUpdate { type = "snapshot", mail = new MailSettings { names = new[] { "Ash" } } });
            var delivery = new[] { new PrivateLetter { id = "One" }, new PrivateLetter { id = "Two" } };
            mailbox.Apply(new SocialUpdate
            {
                type = "inbox", before = empty, inbox = new InboxPage { delivery = delivery, unread = 2 }
            });
            Assert.That(commands.Last().action, Is.EqualTo("delivered"));
            Assert.That(commands.Last().ids, Is.EqualTo(new[] { "One", "Two" }));
            mailbox.Open("Vale", "First", true);
            mailbox.Open("Cliff", "Second", true);
            mailbox.Apply(new SocialUpdate { type = "history", before = empty, id = "First", history = new HistoryPage() });
            Assert.That(mailbox.History, Is.Null);
            Assert.That(commands.Last().id, Is.EqualTo("Second"));
            Assert.That(commands.Any(c => c.action == "read"), Is.False);
            mailbox.MarkDisplayed(new System.Collections.Generic.List<string> { "Two" });
            mailbox.MarkDisplayed(new System.Collections.Generic.List<string> { "Two" });
            Assert.That(commands.Single(c => c.action == "read").ids, Is.EqualTo(new[] { "Two" }));
        }

        [TestCase("https://play.example:8443", "wss://play.example:8443/social")]
        [TestCase("http://localhost:5000", "ws://localhost:5010/social")]
        public void AddressContainsNoCredentials(string game, string expected)
        {
            Assert.That(SocialClient.Address(game).AbsoluteUri, Is.EqualTo(expected));
        }
    }
}
