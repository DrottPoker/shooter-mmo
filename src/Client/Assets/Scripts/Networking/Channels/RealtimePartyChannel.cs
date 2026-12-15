using System;
using System.Collections.Generic;
using System.Diagnostics;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    public interface IRealtimePartyChannel
    {
        RealtimePartyState State { get; }
        RealtimePartyInvitation Invitation { get; }
        RealtimePartyLootRoll PendingRoll { get; }
        int RollSecondsLeft { get; }
        event Action<RealtimePartyLootRoll> PartyLootRollReceived;
        event Action<RealtimePartyState> PartyStateChanged;
        event Action<RealtimePartyInvitation> PartyInvitationChanged;
        event Action<RealtimePartyNotice> PartyNoticeReceived;
        RealtimePartyMember Member(ulong entityId);
        bool TrySendPartyIntent(RealtimePartyIntent intent);
    }

    internal sealed class RealtimePartyChannel : IRealtimePartyChannel, IRealtimeSessionScoped
    {
        private static readonly Func<RealtimePartyIntent, byte[]> EncodeIntent = RealtimeProtocol.EncodePartyIntent;
        private readonly List<(RealtimePartyLootRoll Roll, long Deadline)> pending = new List<(RealtimePartyLootRoll, long)>();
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
                RealtimeMessageType.PartyLootRoll,
                HandleRoll,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_party_loot_roll",
                "A party loot roll arrived without an active simulation session.");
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
        public event Action<RealtimePartyLootRoll> PartyLootRollReceived;

        public RealtimePartyLootRoll PendingRoll => pending.Count == 0 ? null : pending[0].Roll;
        public int RollSecondsLeft => pending.Count == 0 ? 0
            : Math.Max(0, (int)Math.Ceiling((pending[0].Deadline - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency));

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
            pending.Clear();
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

        private void HandleRoll(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodePartyLootRoll(packet, out var roll, out var error))
            {
                session.FailProtocol("invalid_party_loot_roll", error);
                return;
            }

            pending.RemoveAll(entry => entry.Roll.RollId == roll.RollId);
            if (roll.Status == RealtimePartyLootStatus.Open)
            {
                pending.Add((roll, Stopwatch.GetTimestamp() + roll.SecondsLeft * Stopwatch.Frequency));
                pending.Sort((a, b) => a.Deadline.CompareTo(b.Deadline));
            }

            PartyLootRollReceived?.Invoke(roll);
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
