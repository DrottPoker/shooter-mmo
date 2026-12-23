using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.SimulationWorker.Sessions;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;
using Channel = Mmorpg.GameProtocol.RealtimeChatChannel;
using Outcome = Mmorpg.GameProtocol.RealtimeChatOutcome;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed partial class AbilityTickTests
{
    [Fact]
    public void ChatUsesServerIdentityRangeMembershipAndConnection()
    {
        using var fixture = Fixture();
        var (sender, member) = Pair(fixture);
        var other = fixture.Join(3, "Other");
        Assert.Equal(Outcome.NoParty, Say(fixture, sender, Channel.Party));
        Group(fixture, sender, member);
        fixture.Teleport(sender, -12, -9, 0);
        fixture.Teleport(member, 12, 9, 0);
        fixture.Teleport(other, 12, 10, 0);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say, "  A\u030A <b>  "));
        var echo = Assert.Single(Chat(sender));
        Assert.NotEqual(Guid.Empty, echo.MessageId);
        Assert.Equal("Å <b>", echo.Text);
        Assert.Equal("Caster", echo.Name);
        Assert.Equal(sender.EntityId, echo.SenderEntityId);
        Assert.Equal(echo.MessageId, Assert.Single(Chat(member)).MessageId);
        Assert.Empty(Chat(other));
        fixture.Teleport(member, 12, 11, 0);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Party));
        Assert.Equal(2, Chat(member).Count);
        Assert.Empty(Chat(other));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard));
        Assert.Equal(2, Chat(sender).Count);
        fixture.Leave(member);
        var later = fixture.Join(4, "Late");
        fixture.RunTick();
        Assert.Equal(Chat(sender)[^1].MessageId, Assert.Single(Chat(other)).MessageId);
        Assert.Equal(2, Chat(member).Count);
        Assert.Empty(Chat(later));
    }

    [Fact]
    public void ChatSilenceRequiresDeliveryAndStopsPendingChatAndInvitations()
    {
        using var fixture = Fixture();
        var (sender, listener) = Pair(fixture);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        var id = Assert.Single(Chat(listener)).MessageId;
        var stranger = fixture.Join(3, "Other");
        Assert.Equal(Outcome.Unavailable, Silence(fixture, stranger, id));
        Assert.Equal(Outcome.Unavailable, Silence(fixture, sender, id));
        PartyAction(fixture, sender, RealtimePartyIntentKind.Invite, listener.EntityId);
        Assert.NotEqual(0ul, Invitation(listener));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard));
        Assert.Equal(Outcome.Silenced, Silence(fixture, listener, id));
        Assert.Equal(0ul, Invitation(listener));
        PartyAction(fixture, sender, RealtimePartyIntentKind.Invite, listener.EntityId);
        Assert.Equal(RealtimePartyNoticeKind.Invited, LatestNotice(sender));
        Assert.Equal(0ul, Invitation(listener));
        fixture.RunTick();
        Assert.Single(Chat(listener));
        Assert.Single(Chat(stranger));
        Assert.Equal(Outcome.Cleared, Silence(fixture, listener, Guid.Empty));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        Assert.Equal(2, Chat(listener).Count);
    }

    [Fact]
    public void ChatDeliveryAndPartyInvitesReadNewFiltersEvenOnAnExistingPeer()
    {
        using var fixture = Fixture();
        var (sender, listener) = Pair(fixture);
        void Apply(long revision, Guid[] blocked) =>
            ApplyFacts(fixture, listener.Entity.Session, new SimulationSessionFacts(null, null, null, revision, blocked));

        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard));
        Apply(2, [sender.Entity.Session.AccountId]);
        Apply(1, []);
        fixture.RunTick();
        Assert.Empty(Chat(listener));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        Assert.Empty(Chat(listener));
        PartyAction(fixture, sender, RealtimePartyIntentKind.Invite, listener.EntityId);
        Assert.Equal(RealtimePartyNoticeKind.Invited, LatestNotice(sender));
        Assert.Empty(listener.Received<RealtimePartyInvitation>(RealtimeMessageType.PartyInvitation, RealtimeProtocol.TryDecodePartyInvitation));
        Apply(3, []);
        var packet = RealtimeProtocol.EncodeChatSilence(new RealtimeChatSilence(Guid.Empty, sender.Entity.Session.CharacterName));
        DispatchChat(fixture, listener, RealtimeMessageType.ChatSilence, packet);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        Assert.Empty(Chat(listener));
        Apply(5, []);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        Assert.Single(Chat(listener));
    }

    // Applies the facts as a change that a registry heartbeat answer names.
    private static void ApplyFacts(CombatTickFixture fixture, ActiveSimulationSession session, SimulationSessionFacts facts)
    {
        fixture.SessionStore.ApplyChanges([new SimulationSessionChange(session.SimulationSessionId, 1, session.Generation, facts)]);
        Assert.Contains(
            fixture.SessionStore.ListChangeConfirmations(1_000),
            confirmation => confirmation.SimulationSessionId == session.SimulationSessionId);
    }

    [Fact]
    public void ChatMuteOnlyStopsWriting()
    {
        using var fixture = Fixture();
        var (sender, listener) = Pair(fixture);
        var end = DateTime.UtcNow.AddMinutes(2);
        void Mute(DateTime? until) => ApplyFacts(
            fixture, sender.Entity.Session, new SimulationSessionFacts(null, until, until == null ? null : "spam", 0, null));
        Mute(end);
        Assert.Equal(Outcome.Muted, Say(fixture, sender, Channel.Say));
        Assert.Equal(new DateTimeOffset(end).ToUnixTimeSeconds(), Result(sender).MutedUntil);
        Assert.Equal(Outcome.Muted, Say(fixture, sender, Channel.Shard));
        Assert.Equal(Outcome.Sent, Say(fixture, listener, Channel.Say));
        Assert.Single(Chat(sender));
        Mute(null);
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard));
    }

    [Fact]
    public void ChatNormalizesAndCountsScalarsWhileRejectingControlsAndEmptyLines()
    {
        var limit = string.Concat(Enumerable.Repeat("\U0001F332", 200));
        Assert.Equal(limit, ChatFeature.Normalize(limit));
        Assert.Null(ChatFeature.Normalize(new string('a', 201)));
        foreach (var invalid in new[] { "   ", "a\tb", "\nhello", "a\r", "x\u2028y", "\u202Efoo", "a\u0000" })
        {
            Assert.Null(ChatFeature.Normalize(invalid));
        }
    }

    [Fact]
    public void ChatLimitsSurviveReconnectCharacterSwitchAndApplyTogether()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        var limits = new ChatLimits(time);
        var young = RealtimeTestSessions.Create() with { AccountCreatedAt = time.GetUtcNow().UtcDateTime };
        var other = young with { CharacterId = Guid.NewGuid() };
        Assert.Equal(Outcome.Sent, limits.Admit(young, Channel.Shard));
        Assert.Equal(Outcome.NewAccount, limits.Admit(other, Channel.Shard));
        time.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(Outcome.Sent, limits.Admit(other, Channel.Shard));
        var old = young with { AccountCreatedAt = time.GetUtcNow().UtcDateTime.AddDays(-1) };
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(Outcome.Sent, limits.Admit(old, Channel.Party));
        }

        Assert.Equal(Outcome.SlowDown, limits.Admit(old with { SimulationSessionId = Guid.NewGuid() }, Channel.Say));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(Outcome.Sent, limits.Admit(old, Channel.Shard));
        }

        Assert.Equal(Outcome.SlowDown, limits.Admit(old, Channel.Shard));
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(Outcome.Sent, limits.Admit(old, Channel.Shard));
        for (var i = 0; i < 9; i++)
        {
            Assert.Equal(Outcome.Sent, limits.Admit(old with { CharacterId = Guid.NewGuid() }, Channel.Shard));
        }

        Assert.Equal(Outcome.ShardBusy, limits.Admit(old, Channel.Shard));
        Assert.Equal(Outcome.Sent, limits.Admit(other, Channel.Party));
    }

    [Fact]
    public void ChatFullQueueKeepsSayAndPartyAvailableAndDrainsShardInOrder()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        using var fixture = new CombatTickFixture(TestRules(), TestCatalog(), chatClock: time);
        var (sender, member) = Pair(fixture);
        Group(fixture, sender, member);
        for (var index = 0; index < 16; index++)
        {
            Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard, $"line {index}"));
            time.Advance(TimeSpan.FromSeconds(15));
        }

        Assert.Empty(Chat(member));
        Assert.Equal(Outcome.ShardBusy, Say(fixture, sender, Channel.Shard));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Party));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Say));
        Assert.Equal(2, Chat(member).Count);
        fixture.RunTick();
        Assert.Equal(Enumerable.Range(0, 16).Select(index => $"line {index}"), Chat(member).Skip(2).Select(line => line.Text));
        Assert.Equal(Chat(sender).Select(line => line.MessageId), Chat(member).Select(line => line.MessageId));
        Assert.Equal(Outcome.Sent, Say(fixture, sender, Channel.Shard));
    }

    [Fact]
    public void ChatEvidenceExpiresEvenWithoutNewMessages()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        var evidence = new ChatEvidence(time);
        var sender = Guid.NewGuid();
        var recipient = Guid.NewGuid();
        var message = new RealtimeChatMessage(Guid.NewGuid(), Channel.Shard, 1, "A", "B");
        evidence.Delivered(evidence.Begin(message, sender), recipient);
        Assert.Equal(sender, evidence.SenderOf(message.MessageId, recipient));
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(evidence.SenderOf(message.MessageId, recipient));
    }

    private static IReadOnlyList<RealtimeChatMessage> Chat(CombatTickPlayer player) =>
        player.Received<RealtimeChatMessage>(RealtimeMessageType.ChatMessage, RealtimeProtocol.TryDecodeChatMessage);

    private static RealtimeChatResult Result(CombatTickPlayer player) =>
        player.Received<RealtimeChatResult>(RealtimeMessageType.ChatResult, RealtimeProtocol.TryDecodeChatResult)[^1];

    private static Outcome Say(CombatTickFixture fixture, CombatTickPlayer player, Channel channel, string text = "hello") =>
        ChatAction(fixture, player, RealtimeMessageType.ChatSend, RealtimeProtocol.EncodeChatSend(new RealtimeChatSend(1, channel, text)));

    private static Outcome Silence(CombatTickFixture fixture, CombatTickPlayer player, Guid id) =>
        ChatAction(fixture, player, RealtimeMessageType.ChatSilence, RealtimeProtocol.EncodeChatSilence(new RealtimeChatSilence(id, "")));

    private static Outcome ChatAction(CombatTickFixture fixture, CombatTickPlayer player, RealtimeMessageType type, byte[] packet)
    {
        DispatchChat(fixture, player, type, packet);
        return Result(player).Outcome;
    }

    private static void DispatchChat(CombatTickFixture fixture, CombatTickPlayer player, RealtimeMessageType type, byte[] packet)
    {
        var route = fixture.Core.Registries.Routes.Authenticated.Single(entry => entry.Type == type);
        Assert.Equal(RealtimeProtocol.SocialChannel, route.Channel);
        route.Handler(new RealtimeInboundMessage(player.Peer, player.Context, type, packet, route.Channel, route.Delivery));
    }
}
