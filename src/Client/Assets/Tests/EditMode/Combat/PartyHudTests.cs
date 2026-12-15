using System;
using System.Linq;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class PartyHudTests
    {
        private JoinedCombatWorld world;
        private PartyHud hud;

        [SetUp]
        public void SetUp()
        {
            world = new JoinedCombatWorld(playerVersusPlayer: true);
            hud = world.Hud.gameObject.AddComponent<PartyHud>();
            hud.Initialize(
                AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath),
                world.Harness.Hub.Party, world.Targeting, world.Views, null, new GameMessageLog(), world.Texts);
        }

        [TearDown]
        public void TearDown()
        {
            world.Dispose();
        }

        [Test]
        public void InviteNeverReplacesTheDefaultActionAndAStaleOptionCannotInviteAMember()
        {
            var options = Options();
            Assert.That(options.Default.Verb, Is.EqualTo("Attack"));
            var invite = options.Options.Single(option => ReferenceEquals(option.Provider, hud));
            Assert.That(invite.Verb, Is.EqualTo("Invite to party"));
            Assert.That(invite.IsPassive, Is.True);
            Assert.That(hud.ExecuteWorldMenuOption(invite), Is.True);

            ShowParty();
            Assert.That(hud.ExecuteWorldMenuOption(invite), Is.False);
            Assert.That(Options().Options.Single().Verb, Is.EqualTo("Select"));
            Assert.That(world.Targeting.CanAttack(JoinedCombatWorld.FriendId), Is.False);
            Assert.That(world.Targeting.IsFriend(JoinedCombatWorld.FriendId), Is.True);
            world.Harness.Deliver(RealtimeProtocol.EncodePartyState(new RealtimePartyState(2, 0, Array.Empty<RealtimePartyMember>())));
            hud.Refresh();
            Assert.That(Options().Default.Verb, Is.EqualTo("Attack"));
            Assert.That(hud.transform.Find("PartyHudCanvas/PartyRoster").gameObject.activeSelf, Is.False);
        }

        [Test]
        public void TheLeaderHasARendererAndMemberFramesSelectWithoutAttacking()
        {
            ShowParty();
            var roster = hud.transform.Find("PartyHudCanvas/PartyRoster");
            Assert.That(roster.Find("Leader").GetComponent<CanvasRenderer>(), Is.Not.Null);
            var frame = roster.Find("PartyMember");
            Assert.That(frame.Find("Name").GetComponent<TMP_Text>().text, Is.EqualTo(JoinedCombatWorld.FriendName));
            Assert.That(frame.Find("HealthValue").GetComponent<TMP_Text>().text, Is.EqualTo("40 / 80"));
            frame.GetComponent<Button>().onClick.Invoke();
            Assert.That(world.Targeting.TargetEntityId, Is.EqualTo(JoinedCombatWorld.FriendId));
            Assert.That(world.Targeting.IsAttacking, Is.False);
            Assert.That(world.SentCombatIntents(), Is.Empty);
        }

        [Test]
        public void RareChoicesSurviveDisbandAndMoveToTheNextStackAfterAnAnswer()
        {
            ShowParty();
            void Roll(ulong id, RealtimePartyLootStatus status) => world.Harness.Deliver(RealtimeProtocol.EncodePartyLootRoll(
                new RealtimePartyLootRoll(id, "material.wolf_pelt", 2, status, 30)));
            Roll(4, RealtimePartyLootStatus.Open);
            Roll(5, RealtimePartyLootStatus.Open);
            world.Harness.Deliver(RealtimeProtocol.EncodePartyState(new RealtimePartyState(2, 0, Array.Empty<RealtimePartyMember>())));
            hud.Refresh();
            var prompt = hud.transform.Find("PartyHudCanvas/PartyLoot");
            Assert.That(prompt.gameObject.activeSelf, Is.True);
            Assert.That(prompt.Find("Item").GetComponent<TMP_Text>().text, Does.EndWith("x2"));
            Assert.That(prompt.GetComponentsInChildren<Button>(true).Length, Is.EqualTo(2));
            Roll(4, RealtimePartyLootStatus.Answered);
            Roll(4, RealtimePartyLootStatus.Lost);
            hud.Refresh();
            Assert.That(world.Harness.Hub.Party.PendingRoll.RollId, Is.EqualTo(5ul));
            Roll(5, RealtimePartyLootStatus.Won);
            hud.Refresh();
            Assert.That(prompt.gameObject.activeSelf, Is.False);
        }

        private WorldMenuBuilder Options()
        {
            var builder = new WorldMenuBuilder();
            builder.Begin(default, new[] { new WorldPointerCandidate(world.Friend, 1f) });
            world.Targeting.AddWorldMenuOptions(builder);
            hud.AddWorldMenuOptions(builder);
            builder.Finish();
            return builder;
        }

        private void ShowParty()
        {
            world.Harness.Deliver(RealtimeProtocol.EncodePartyState(new RealtimePartyState(1, 1, new[]
            {
                new RealtimePartyMember(1, Guid.NewGuid(), world.Views.ControlledEntityId, "You", 2, 80, 80, 8, 10, false, true),
                new RealtimePartyMember(2, Guid.NewGuid(), JoinedCombatWorld.FriendId, JoinedCombatWorld.FriendName,
                    1, 40, 80, 8, 10, false, true)
            })));
            hud.Refresh();
        }
    }
}
