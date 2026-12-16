#nullable disable
using System;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    public static partial class RealtimeProtocolGolden
    {
        private static void RegisterSocial(Registry r)
        {
            r.Vector("Social/ChatSend/sample", RealtimeMessageType.ChatSend, () => RealtimeProtocol.EncodeChatSend(
                new RealtimeChatSend(1, RealtimeChatChannel.Say, "A")));
            r.Vector("Social/ChatMessage/sample", RealtimeMessageType.ChatMessage, () => RealtimeProtocol.EncodeChatMessage(
                new RealtimeChatMessage(G(1), RealtimeChatChannel.Say, 1, "A", "B")));
            r.Vector("Social/ChatResult/sample", RealtimeMessageType.ChatResult, () => RealtimeProtocol.EncodeChatResult(
                new RealtimeChatResult(1, RealtimeChatOutcome.Sent, 0)));
            r.Vector("Social/ChatSilence/sample", RealtimeMessageType.ChatSilence, () => RealtimeProtocol.EncodeChatSilence(
                new RealtimeChatSilence(G(1), "A")));
            r.Rejects("Social/ChatSend/unknown", Wire.Message(RealtimeMessageType.ChatSend).U64(1).U8(4).U8(0).U8(0));
            r.RejectsEncode("Social/ChatSend/long", () => RealtimeProtocol.EncodeChatSend(
                new RealtimeChatSend(1, RealtimeChatChannel.Say, new string('A', 401))));

            const RealtimeMessageType intent = RealtimeMessageType.PartyIntent;
            const RealtimeMessageType state = RealtimeMessageType.PartyState;
            const RealtimeMessageType invitation = RealtimeMessageType.PartyInvitation;
            const RealtimeMessageType notice = RealtimeMessageType.PartyNotice;

            r.Vector("Social/PartyIntent/accept", intent, () => RealtimeProtocol.EncodePartyIntent(
                new RealtimePartyIntent(RealtimePartyIntentKind.Accept, 3)));
            r.Vector("Social/PartyState/roster", state, () => RealtimeProtocol.EncodePartyState(
                new RealtimePartyState(1, 2, new[]
                {
                    new RealtimePartyMember(2, G(1), 4, "A", 5, 6, 7, 8, 9, false, true),
                    new RealtimePartyMember(3, G(2), 0, "B", 1, 0, 7, 0, 9, true, false)
                })));
            r.Vector("Social/PartyState/clear", state, () => RealtimeProtocol.EncodePartyState(
                new RealtimePartyState(2, 0, Array.Empty<RealtimePartyMember>())));
            r.Vector("Social/PartyInvitation/offer", invitation, () => RealtimeProtocol.EncodePartyInvitation(
                new RealtimePartyInvitation(3, "A")));
            r.Vector("Social/PartyLootRoll/open", RealtimeMessageType.PartyLootRoll, () => RealtimeProtocol.EncodePartyLootRoll(
                new RealtimePartyLootRoll(3, "a", 1, RealtimePartyLootStatus.Open, 30)));
            r.Vector("Social/PartyNotice/full", notice, () => RealtimeProtocol.EncodePartyNotice(
                new RealtimePartyNotice(RealtimePartyNoticeKind.Full)));

            r.Rejects("Social/PartyIntent/unknown", Wire.Message(intent).U8(9).U64(3));
            r.Rejects("Social/PartyIntent/no target", Wire.Message(intent).U8(1).U64(0));
            r.Rejects("Social/PartyState/fifth seat", Wire.Message(state).U64(1).U64(1).U8(5));
            r.Rejects("Social/PartyNotice/unknown", Wire.Message(notice).U8(12));
            r.RejectsEncode("Social/PartyState/fifth seat", () => RealtimeProtocol.EncodePartyState(
                new RealtimePartyState(1, 1, new RealtimePartyMember[5])));
            r.RejectsEncode("Social/PartyInvitation/long name", () => RealtimeProtocol.EncodePartyInvitation(
                new RealtimePartyInvitation(1, new string('A', 49))));
        }
    }
}
