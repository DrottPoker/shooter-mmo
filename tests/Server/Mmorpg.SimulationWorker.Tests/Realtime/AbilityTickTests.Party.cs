using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Realtime;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;
using Kind = Mmorpg.GameProtocol.RealtimePartyIntentKind;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed partial class AbilityTickTests
{
    [Fact]
    public void PartyMembershipStopsAttacksAllowsMendAndEndsImmediatelyOnLeave()
    {
        using var fixture = Fixture();
        var (caster, friend) = Pair(fixture);
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), friend.EntityId));
        Assert.Equal(friend.EntityId, fixture.CombatantOf(caster).TargetEntityId);
        Group(fixture, caster, friend);
        fixture.RunTick();
        Assert.Equal(0ul, fixture.CombatantOf(caster).TargetEntityId);
        fixture.SendCombatIntent(friend, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), caster.EntityId));
        Assert.Equal(0ul, fixture.CombatantOf(friend).TargetEntityId);
        fixture.CombatantOf(friend).Health = 40;
        Use(fixture, caster, Mend, friend.EntityId);
        Assert.Equal(friend.EntityId, fixture.CombatantOf(caster).Cast!.Value.TargetEntityId);
        RunTicks(fixture, (int)MendCast + fixture.TickRateHz);
        Assert.Equal(65, fixture.CombatantOf(friend).Health);
        Assert.Equal(65, PartyState(caster).Members[1].Health);
        Assert.Equal(85, PartyState(friend).Members[0].Mana);

        PartyAction(fixture, friend, Kind.Leave, PartyState(friend).Members[1].SeatId);
        Assert.Empty(PartyState(friend).Members);
        Assert.Empty(PartyState(caster).Members);
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), friend.EntityId));
        Assert.Equal(friend.EntityId, fixture.CombatantOf(caster).TargetEntityId);
    }

    [Fact]
    public void PartyMembershipIsCheckedAgainAtImpactAndMendRelease()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var release = Use(fixture, caster, FireBolt, target.EntityId) + FireBoltCast;
        RunTicks(fixture, (int)FireBoltCast);
        var bolt = Assert.Single(EventsOfTick(caster, release), e => e.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.True(bolt.Tick > release);
        Group(fixture, caster, target);
        var health = fixture.CombatantOf(target).Health;
        RunTicks(fixture, (int)(bolt.Tick - release));
        Assert.Equal(health, fixture.CombatantOf(target).Health);

        fixture.CombatantOf(caster).Health = 40;
        Use(fixture, target, Mend, caster.EntityId);
        Assert.Equal(caster.EntityId, fixture.CombatantOf(target).Cast!.Value.TargetEntityId);
        PartyAction(fixture, target, Kind.Leave, PartyState(target).Members[1].SeatId);
        RunTicks(fixture, (int)MendCast);
        Assert.Equal(40, fixture.CombatantOf(caster).Health);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartyImpactChecksTheDepartedCastersCurrentSeat(bool keepSeat)
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var release = Use(fixture, caster, FireBolt, target.EntityId) + FireBoltCast;
        RunTicks(fixture, (int)FireBoltCast);
        var bolt = Assert.Single(EventsOfTick(caster, release), e => e.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.True(bolt.Tick > release);
        Group(fixture, caster, target);
        fixture.Core.Registries.Hooks.RaisePlayerRemoved(caster.Context, caster.Entity.Session, caster.EntityId);
        Assert.False(fixture.Combat.TryGetCombatant(caster.EntityId, out _));
        var state = PartyState(target);
        Assert.False(state.Members[0].Connected);
        if (!keepSeat)
        {
            PartyAction(fixture, target, Kind.Remove, state.Members[0].SeatId);
        }

        var health = fixture.CombatantOf(target).Health;
        RunTicks(fixture, (int)(bolt.Tick - release));
        Assert.Equal(keepSeat, health == fixture.CombatantOf(target).Health);
    }

    [Fact]
    public void PartyInvitationsAreLimitedAndOldOffersCannotCancelANewerInvitersOffer()
    {
        using var fixture = Fixture();
        var (first, second) = Pair(fixture);
        var third = fixture.Join(3, "Third");
        fixture.ShowEveryoneToEveryone();
        for (var index = 0; index < 5; index++)
        {
            PartyAction(fixture, first, Kind.Invite, second.EntityId);
            PartyAction(fixture, second, Kind.Decline, Invitation(second));
        }

        PartyAction(fixture, first, Kind.Invite, third.EntityId);
        Assert.Equal(RealtimePartyNoticeKind.Throttled, LatestNotice(first));
        PartyAction(fixture, third, Kind.Invite, second.EntityId);
        var fresh = Invitation(second);
        fixture.Core.Registries.Hooks.RaiseConnectionEnded(first.Context, first.Entity.Session, first.Entity);
        Assert.Equal(fresh, Invitation(second));
        PartyAction(fixture, second, Kind.Accept, fresh);
        Assert.Equal(2, PartyState(third).Members.Length);
    }

    [Fact]
    public void PartyLastSeatIsAwardedOnceAndOnlyTheLeaderManagesOthers()
    {
        using var fixture = Fixture();
        var (first, second) = Pair(fixture);
        var third = fixture.Join(3, "Third");
        var fourth = fixture.Join(4, "Fourth");
        var fifth = fixture.Join(5, "Fifth");
        fixture.ShowEveryoneToEveryone();
        Group(fixture, first, second);
        PartyAction(fixture, second, Kind.Invite, third.EntityId);
        Assert.Equal(RealtimePartyNoticeKind.LeaderOnly, LatestNotice(second));
        Group(fixture, first, third);
        PartyAction(fixture, first, Kind.Invite, fourth.EntityId);
        PartyAction(fixture, first, Kind.Invite, fifth.EntityId);
        PartyAction(fixture, fourth, Kind.Accept, Invitation(fourth));
        PartyAction(fixture, fifth, Kind.Accept, Invitation(fifth));
        Assert.Equal(RealtimePartyNoticeKind.Full, LatestNotice(fifth));
        var state = PartyState(first);
        Assert.Equal(4, state.Members.Length);
        Assert.Equal(state.Revision, PartyState(fourth).Revision);
        PartyAction(fixture, second, Kind.Remove, state.Members[2].SeatId);
        Assert.Equal(RealtimePartyNoticeKind.LeaderOnly, LatestNotice(second));
        PartyAction(fixture, first, Kind.Promote, state.Members[1].SeatId);
        Assert.Equal(state.Members[1].SeatId, PartyState(third).LeaderSeatId);
        PartyAction(fixture, second, Kind.Remove, state.Members[2].SeatId);
        Assert.Empty(PartyState(third).Members);
        Assert.Equal(RealtimePartyNoticeKind.Removed, LatestNotice(third));
        Assert.Equal(3, PartyState(first).Members.Length);
    }

    [Fact]
    public void PartyOffersAreBoundToRecipientAndExpireAcrossTickWrap()
    {
        using var fixture = Fixture(startTick: uint.MaxValue - 300);
        var (first, second) = Pair(fixture);
        PartyAction(fixture, first, Kind.Invite, second.EntityId);
        var old = Invitation(second);
        PartyAction(fixture, first, Kind.Accept, old);
        Assert.Equal(RealtimePartyNoticeKind.Expired, LatestNotice(first));
        PartyAction(fixture, second, Kind.Decline, old);
        Assert.Equal(RealtimePartyNoticeKind.Declined, LatestNotice(first));
        PartyAction(fixture, first, Kind.Invite, second.EntityId);
        var current = Invitation(second);
        Assert.NotEqual(old, current);
        PartyAction(fixture, second, Kind.Accept, old);
        Assert.Equal(current, Invitation(second));
        RunTicks(fixture, 61 * fixture.TickRateHz);
        Assert.Equal(0ul, Invitation(second));
        Assert.Equal(RealtimePartyNoticeKind.Expired, LatestNotice(second));
    }

    [Fact]
    public void PartyLeaderDisconnectKeepsTheSeatAndPromotesTheOldestConnectedMember()
    {
        using var fixture = Fixture();
        var (first, second) = Pair(fixture);
        Group(fixture, first, second);
        var hooks = fixture.Core.Registries.Hooks;
        hooks.RaiseConnectionEnded(first.Context, first.Entity.Session, first.Entity);
        var state = PartyState(second);
        Assert.False(state.Members[0].Connected);
        Assert.Equal(state.Members[1].SeatId, state.LeaderSeatId);
        hooks.RaisePlayerJoined(first.Context, first.Entity);
        Assert.True(PartyState(first).Members[0].Connected);
        Assert.Equal(state.LeaderSeatId, PartyState(first).LeaderSeatId);
        hooks.RaisePlayerRemoved(first.Context, first.Entity.Session, first.EntityId);
        Assert.Equal(0ul, PartyState(second).Members[0].EntityId);
        RunTicks(fixture, 299 * fixture.TickRateHz);
        Assert.Equal(2, PartyState(second).Members.Length);
        RunTicks(fixture, 2 * fixture.TickRateHz);
        Assert.Empty(PartyState(second).Members);
    }

    private static void Group(CombatTickFixture fixture, CombatTickPlayer leader, CombatTickPlayer member)
    {
        PartyAction(fixture, leader, Kind.Invite, member.EntityId);
        PartyAction(fixture, member, Kind.Accept, Invitation(member));
    }

    private static ulong Invitation(CombatTickPlayer player) =>
        player.Received<RealtimePartyInvitation>(RealtimeMessageType.PartyInvitation, RealtimeProtocol.TryDecodePartyInvitation)[^1].InvitationId;

    private static RealtimePartyState PartyState(CombatTickPlayer player) =>
        player.Received<RealtimePartyState>(RealtimeMessageType.PartyState, RealtimeProtocol.TryDecodePartyState)[^1];

    private static RealtimePartyNoticeKind LatestNotice(CombatTickPlayer player) =>
        player.Received<RealtimePartyNotice>(RealtimeMessageType.PartyNotice, RealtimeProtocol.TryDecodePartyNotice)[^1].Kind;

    private static void PartyAction(CombatTickFixture fixture, CombatTickPlayer player, Kind kind, ulong target)
    {
        var route = fixture.Core.Registries.Routes.Authenticated.Single(entry => entry.Type == RealtimeMessageType.PartyIntent);
        Assert.Equal(RealtimeProtocol.SocialChannel, route.Channel);
        route.Handler(new RealtimeInboundMessage(
            player.Peer, player.Context, route.Type, RealtimeProtocol.EncodePartyIntent(new RealtimePartyIntent(kind, target)),
            route.Channel, route.Delivery));
    }
}
