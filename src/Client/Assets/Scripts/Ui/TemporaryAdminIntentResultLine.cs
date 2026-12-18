using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The result line of an Admin menu tab whose tools GameService carries out: it sends through
    // the menu's sender and shows the answer to the tab's own last intent, or why it was not sent.
    public sealed class TemporaryAdminIntentResultLine
    {
        // What the line says when the session ended before the answer came.
        public const string NoAnswerText = "No answer came: the session ended before the worker answered.";

        private readonly Func<RealtimeAdminIntent, string, bool> send;
        private readonly HashSet<Guid> pendingIntents = new HashSet<Guid>();
        private readonly TextMeshProUGUI line;

        // Adds the line at the end of the page. The send function is the menu's, which reports to
        // its footer too and returns whether the intent went out.
        public TemporaryAdminIntentResultLine(RectTransform page, Func<RealtimeAdminIntent, string, bool> send)
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            this.send = send ?? throw new ArgumentNullException(nameof(send));
            line = TemporaryMenuWindow.AddNote(page, string.Empty);
            line.fontStyle = FontStyles.Normal;
            line.gameObject.SetActive(false);
        }

        // The answer to the tab's last intent, or why it was not sent; empty before one.
        public string Text
        {
            get { return line.gameObject.activeSelf ? line.text : string.Empty; }
        }

        public bool Send(RealtimeAdminIntent intent, string description)
        {
            if (!send(intent, description))
            {
                Show(description + " could not be sent.", UiPanelStyle.Default.DangerColor);
                return false;
            }

            pendingIntents.Add(intent.OperationId);
            Show(description + "...", UiPanelStyle.Default.TextSecondary);
            return true;
        }

        // Input the tab refused before sending anything.
        public void ShowInvalid(string error)
        {
            Show(error, UiPanelStyle.Default.WarningColor);
        }

        // The menu hands on every answer; the line shows those to its own intents.
        public void OnIntentCompleted(RealtimeAdminIntentResult answer)
        {
            if (answer == null || !pendingIntents.Remove(answer.OperationId))
            {
                return;
            }

            if (answer.Succeeded)
            {
                Show("Done.", UiPanelStyle.Default.SuccessColor);
            }
            else
            {
                Show(answer.Error != null ? answer.Error.Message : "Refused.", UiPanelStyle.Default.DangerColor);
            }
        }

        // The tools are off or the session ended: no answer comes for what was sent, and the line
        // says so instead of waiting.
        public void ForgetPending()
        {
            if (pendingIntents.Count == 0)
            {
                return;
            }

            pendingIntents.Clear();
            Show(NoAnswerText, UiPanelStyle.Default.WarningColor);
        }

        private void Show(string text, Color color)
        {
            line.text = text;
            line.color = color;
            line.gameObject.SetActive(true);
        }
    }
}
