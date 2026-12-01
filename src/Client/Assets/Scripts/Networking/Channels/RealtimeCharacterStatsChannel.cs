using System;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // The stat sheet of the controlled character: every stat and its Gear Power. The worker sends
    // every value as it computed them; the client never computes a stat or a Gear Power itself.
    public interface IRealtimeCharacterStatsChannel
    {
        // The worker sent the controlled character's sheet: after every join, and whenever its
        // stats or its Gear Power changed.
        event Action<RealtimeOwnerCharacterStats> CharacterStatsChanged;

        // The controlled character's latest sheet, or null before the first one of a joined
        // session.
        RealtimeOwnerCharacterStats CharacterStats { get; }
    }

    internal sealed class RealtimeCharacterStatsChannel : IRealtimeCharacterStatsChannel, IRealtimeSessionScoped
    {
        private readonly RealtimeSession session;

        public RealtimeCharacterStatsChannel(RealtimeSession session, RealtimeMessageTable messages)
        {
            this.session = session;
            session.Track(this);
            messages.Register(
                RealtimeMessageType.OwnerCharacterStats,
                HandleOwnerCharacterStats,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_owner_character_stats",
                "An owner stat sheet arrived without an active simulation session.");
        }

        public event Action<RealtimeOwnerCharacterStats> CharacterStatsChanged;

        public RealtimeOwnerCharacterStats CharacterStats { get; private set; }

        public void ClearSessionState()
        {
            CharacterStats = null;
        }

        private void HandleOwnerCharacterStats(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeOwnerCharacterStats(packet, out var sheet, out var error))
            {
                session.FailProtocol("invalid_owner_character_stats", error);
                return;
            }

            CharacterStats = sheet;
            CharacterStatsChanged?.Invoke(sheet);
        }
    }
}
