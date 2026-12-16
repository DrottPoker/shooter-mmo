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

        [TestCase("https://play.example:8443", "wss://play.example:8443/social")]
        [TestCase("http://localhost:5000", "ws://localhost:5010/social")]
        public void AddressContainsNoCredentials(string game, string expected)
        {
            Assert.That(SocialClient.Address(game).AbsoluteUri, Is.EqualTo(expected));
        }
    }
}
