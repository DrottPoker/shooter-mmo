using System;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    public interface IRealtimePartyChannel
    {
        RealtimePartyState State { get; }
        RealtimePartyInvitation Invitation { get; }
        event Action<RealtimePartyState> PartyStateChanged;
        event Action<RealtimePartyInvitation> PartyInvitationChanged;
        event Action<RealtimePartyNotice> PartyNoticeReceived;
        RealtimePartyMember Member(ulong entityId);
        bool TrySendPartyIntent(RealtimePartyIntent intent);
    }

    internal sealed class RealtimePartyChannel : IRealtimePartyChannel, IRealtimeSessionScoped
    {
        private static readonly Func<RealtimePartyIntent, byte[]> EncodeIntent = RealtimeProtocol.EncodePartyIntent;
        private readonly RealtimeSession session;
        private readonly RealtimeSender sender;

        public RealtimePartyChannel(RealtimeSession session, RealtimeSender sender, RealtimeMessageTable messages)
        {
            this.session = session;
            this.sender = sender;
            session.Track(this);
            messages.Register(
                RealtimeMessageType.PartyState,
                HandleState,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_party_state",
                "A party roster arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.PartyInvitation,
                HandleInvitation,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_party_invitation",
                "A party invitation arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.PartyNotice,
                HandleNotice,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_party_notice",
                "A party notice arrived without an active simulation session.");
        }

        public RealtimePartyState State { get; private set; }
        public RealtimePartyInvitation Invitation { get; private set; }
        public event Action<RealtimePartyState> PartyStateChanged;
        public event Action<RealtimePartyInvitation> PartyInvitationChanged;
        public event Action<RealtimePartyNotice> PartyNoticeReceived;

        public RealtimePartyMember Member(ulong entityId)
        {
            if (entityId != 0 && State != null)
            {
                foreach (var member in State.Members)
                {
                    if (member.EntityId == entityId)
                    {
                        return member;
                    }
                }
            }

            return null;
        }

        public bool TrySendPartyIntent(RealtimePartyIntent intent)
        {
            // Ordered snapshots and notices have no operation id to time.
            return sender.TrySendIntent(intent, EncodeIntent, "Party intent", null, Guid.Empty);
        }

        public void ClearSessionState()
        {
            State = null;
            Invitation = null;
        }

        private void HandleState(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodePartyState(packet, out var state, out var error))
            {
                session.FailProtocol("invalid_party_state", error);
                return;
            }

            if (State == null || state.Revision > State.Revision)
            {
                State = state;
                PartyStateChanged?.Invoke(state);
            }
        }

        private void HandleInvitation(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodePartyInvitation(packet, out var invitation, out var error))
            {
                session.FailProtocol("invalid_party_invitation", error);
                return;
            }

            Invitation = invitation.InvitationId != 0 ? invitation : null;
            PartyInvitationChanged?.Invoke(invitation);
        }

        private void HandleNotice(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodePartyNotice(packet, out var notice, out var error))
            {
                session.FailProtocol("invalid_party_notice", error);
                return;
            }

            PartyNoticeReceived?.Invoke(notice);
        }
    }
}
