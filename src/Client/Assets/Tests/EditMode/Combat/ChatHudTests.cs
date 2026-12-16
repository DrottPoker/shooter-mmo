using System;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class ChatHudTests
    {
        [TestCase("/s hello", RealtimeChatChannel.Say)]
        [TestCase(" /say hello ", RealtimeChatChannel.Say)]
        [TestCase("/P hello", RealtimeChatChannel.Party)]
        [TestCase("/party hello", RealtimeChatChannel.Party)]
        [TestCase("/shard hello", RealtimeChatChannel.Shard)]
        [TestCase("hello", RealtimeChatChannel.Shard)]
        public void CommandsPickOneChannel(string draft, RealtimeChatChannel expected)
        {
            Assert.That(ChatHud.Parse(draft, RealtimeChatChannel.Shard, out var channel, out var text), Is.True);
            Assert.That(channel, Is.EqualTo(expected));
            Assert.That(text, Is.EqualTo("hello"));
            Assert.That(ChatHud.Parse("/whisper hello", channel, out _, out _), Is.False);
        }

        [Test]
        public void ServerEchoIsPlainTextAndTheSayFilterAlsoHidesItsBubble()
        {
            using var world = new JoinedCombatWorld();
            var hud = Create(world);
            var input = hud.GetComponentsInChildren<TMP_InputField>().Single(field => field.name == "Draft");
            input.text = "/s <b>hello</b>";
            input.onSubmit.Invoke(input.text);
            Assert.That(world.Harness.Hub.Chat.History, Is.Empty);
            world.Harness.Deliver(RealtimeProtocol.EncodeChatResult(new RealtimeChatResult(1, RealtimeChatOutcome.SlowDown, 0)));
            Assert.That(input.text, Is.EqualTo("/s <b>hello</b>"));
            input.onSubmit.Invoke(input.text);
            world.Harness.Deliver(RealtimeProtocol.EncodeChatResult(new RealtimeChatResult(2, RealtimeChatOutcome.Sent, 0)));
            Assert.That(input.text, Is.Empty);
            world.Harness.Deliver(RealtimeProtocol.EncodeChatMessage(new RealtimeChatMessage(
                Guid.NewGuid(), RealtimeChatChannel.Say, JoinedCombatWorld.FriendId, "Ada", "<b>hello</b>")));
            hud.Refresh();
            var line = hud.GetComponentInChildren<ChatLine>();
            var label = line.GetComponent<TMP_Text>();
            Assert.That(label.richText, Is.False);
            Assert.That(label.text, Does.Contain("Ada").And.Contain("<b>hello</b>"));
            var speech = hud.transform.Find("SpeechCanvas/Speech");
            Assert.That(speech.GetComponentInChildren<TMP_Text>().richText, Is.False);
            hud.transform.Find("ChatCanvas/Chat/Say Button").GetComponent<Button>().onClick.Invoke();
            hud.Refresh();
            Assert.That(line.gameObject.activeSelf, Is.False);
            Assert.That(speech.gameObject.activeSelf, Is.False);
            world.Harness.Hub.Session.Abort();
            Assert.That(world.Harness.Hub.Chat.History, Is.Empty);
        }

        private static ChatHud Create(JoinedCombatWorld world)
        {
            var hud = world.Hud.gameObject.AddComponent<ChatHud>();
            hud.Initialize(AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath),
                world.Harness.Hub.Chat, world.Harness.Hub.Party, world.Views, world.Focus, new GameMessageLog(),
                world.Texts, "My Shard");
            typeof(ChatHud).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(hud, null);
            return hud;
        }
    }
}
