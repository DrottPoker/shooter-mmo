using System;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // The controlled character's stat sheet for the World session, as the worker sent it: every
    // stat and the character's Gear Power. Every sheet from the worker replaces it and raises
    // Changed once with the message; a reset raises Changed with null. The client never computes a
    // stat or a Gear Power: everything here is what OwnerCharacterStats carried.
    public sealed class CharacterStatsClientState : IDisposable
    {
        private readonly IRealtimeCharacterStatsChannel channel;
        private readonly IRealtimeSession session;

        // A state without a source, for tests that apply sheets by hand.
        public CharacterStatsClientState()
        {
        }

        // A state that follows the stat sheet channel and forgets its sheet when the session
        // joins anew or leaves the World.
        public CharacterStatsClientState(IRealtimeCharacterStatsChannel characterStats, IRealtimeSession realtimeSession)
        {
            channel = characterStats ?? throw new ArgumentNullException(nameof(characterStats));
            session = realtimeSession ?? throw new ArgumentNullException(nameof(realtimeSession));
            CharacterStats = channel.CharacterStats;
            channel.CharacterStatsChanged += Apply;
            session.SessionJoined += Reset;
            session.SessionEnded += OnSessionEnded;
        }

        // Raised once for every change: with the worker's sheet, or with null when the state
        // forgot it.
        public event Action<RealtimeOwnerCharacterStats> Changed;

        // The latest sheet of the session, or null before the first one.
        public RealtimeOwnerCharacterStats CharacterStats { get; private set; }

        public void Dispose()
        {
            if (channel == null)
            {
                return;
            }

            channel.CharacterStatsChanged -= Apply;
            session.SessionJoined -= Reset;
            session.SessionEnded -= OnSessionEnded;
        }

        // Replaces the state with the worker's sheet.
        public void Apply(RealtimeOwnerCharacterStats sheet)
        {
            CharacterStats = sheet ?? throw new ArgumentNullException(nameof(sheet));
            Changed?.Invoke(sheet);
        }

        // Forgets the sheet of the session, so another session never shows it.
        public void Reset()
        {
            if (CharacterStats == null)
            {
                return;
            }

            CharacterStats = null;
            Changed?.Invoke(null);
        }

        private void OnSessionEnded(RealtimeClientError error)
        {
            Reset();
        }
    }
}
