using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // One connection's deliveries only. Never display an optimistic local echo.
    public interface IChatConnection
    {
        IReadOnlyList<RealtimeChatMessage> History { get; }
        long MutedUntil { get; }
        event Action<RealtimeChatMessage> ChatMessageReceived;
        event Action<RealtimeChatResult> ChatResultReceived;
        event Action Cleared;
        bool TrySend(RealtimeChatSend request);
        bool TrySilence(Guid messageId, string pendingName = "");
    }

    internal sealed class ChatConnection : IChatConnection, IRealtimeSessionScoped
    {
        private readonly RealtimeSession session;
        private readonly RealtimeSender sender;
        private readonly List<RealtimeChatMessage> history = new List<RealtimeChatMessage>(100);

        public ChatConnection(RealtimeSession session, RealtimeSender sender, RealtimeMessageTable messages)
        {
            this.session = session;
            this.sender = sender;
            session.Track(this);
            messages.Register(
                RealtimeMessageType.ChatMessage, HandleMessage, RealtimeStates.Joined, RealtimeStates.Leaving,
                "unexpected_chat_message", "A chat message arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.ChatResult, HandleResult, RealtimeStates.Joined, RealtimeStates.Leaving,
                "unexpected_chat_result", "A chat result arrived without an active simulation session.");
        }

        public IReadOnlyList<RealtimeChatMessage> History => history;
        public long MutedUntil { get; private set; }
        public event Action<RealtimeChatMessage> ChatMessageReceived;
        public event Action<RealtimeChatResult> ChatResultReceived;
        public event Action Cleared;

        public bool TrySend(RealtimeChatSend request)
        {
            return sender.TrySendIntent(request, RealtimeProtocol.EncodeChatSend, "Chat", null, Guid.Empty);
        }

        public bool TrySilence(Guid messageId, string pendingName = "")
        {
            return sender.TrySendIntent(new RealtimeChatSilence(messageId, pendingName), RealtimeProtocol.EncodeChatSilence,
                "Chat silence", null, Guid.Empty);
        }

        public void ClearSessionState()
        {
            history.Clear();
            MutedUntil = 0;
            Cleared?.Invoke();
        }

        private void HandleMessage(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeChatMessage(packet, out var message, out var error))
            {
                session.FailProtocol("invalid_chat_message", error);
                return;
            }

            if (history.Count == 100)
            {
                history.RemoveAt(0);
            }

            history.Add(message);
            ChatMessageReceived?.Invoke(message);
        }

        private void HandleResult(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeChatResult(packet, out var result, out var error))
            {
                session.FailProtocol("invalid_chat_result", error);
                return;
            }

            if (result.Outcome == RealtimeChatOutcome.Muted || result.Outcome == RealtimeChatOutcome.Unmuted)
            {
                MutedUntil = result.MutedUntil;
            }

            ChatResultReceived?.Invoke(result);
        }
    }
}
