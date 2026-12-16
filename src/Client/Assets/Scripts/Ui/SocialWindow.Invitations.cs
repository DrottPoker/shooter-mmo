using System.Collections;
using System.Linq;
using Mmorpg.Client.Networking;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    public sealed partial class SocialWindow
    {
        private WorldExit worldExit;
        private ShardVisit accepting;
        private bool leaving;
        private string leaveError;
        internal SocialClient Social => client;

        private bool CanInvite(SocialRow friend) =>
            !string.IsNullOrEmpty(client.CurrentShardId) && client.Visibility != "invisible"
            && friend.status != "offline" && friend.status != "online" && friend.shardId != client.CurrentShardId;

        private void RefreshInvitationState()
        {
            if (tab == 1 && confirmName == null && client.Rows.Any(r => r.kind == "shardInvite"))
            {
                description.text = texts.Get("ui/visit/explain");
            }

            if (leaving || accepting != null)
            {
                feedback.text = texts.Get(leaving ? "ui/game-menu/leaving" : "ui/visit/checking");
            }
            else if (!string.IsNullOrEmpty(leaveError))
            {
                feedback.text = leaveError;
            }
            else if (client.Connected && !client.Pending && client.Notice == "invited")
            {
                feedback.text = texts.Get("ui/visit/sent");
            }
            else if (client.Connected && client.Notice == "inviteExpired")
            {
                feedback.text = texts.Get("ui/visit/expired");
            }
        }

        private void DrawInvitation(Transform row, SocialRow item)
        {
            Label(row, "ShardInvitation", item.name + "\n" + item.shard, theme.AccentColor, 52);
            var ready = accepting == null && !leaving;
            UiFactory.Button(theme, row, texts.Get("ui/visit/accept"), () =>
            {
                if (client.Send("acceptShard", null, item.id))
                {
                    leaveError = null;
                    accepting = new ShardVisit(item, client.CurrentCharacterId, client.CurrentWorldSession);
                    dirty = true;
                }
            }, UiButtonTone.Primary, 130).interactable = ready && !string.IsNullOrEmpty(client.CurrentCharacterId);
            UiFactory.Button(theme, row, texts.Get("ui/social/decline"), () => Submit("declineShard", null, item.id),
                UiButtonTone.Normal, 98).interactable = ready;
        }

        private void Accepted(string id)
        {
            var visit = accepting;
            accepting = null;
            if (!IsOpen || leaving || visit == null ||
                !visit.Matches(id, client.CurrentCharacterId, client.CurrentWorldSession))
            {
                return;
            }

            if (visit.WorldSession == null)
            {
                client.RememberVisit(visit);
                Open(false);
            }
            else if (worldExit != null)
            {
                StartCoroutine(LeaveForFriend(visit));
            }
        }

        private IEnumerator LeaveForFriend(ShardVisit visit)
        {
            leaving = dirty = true;
            yield return worldExit.Leave(error =>
            {
                leaveError = AccountEntryPresentation.ErrorText(error, texts);
            }, () =>
            {
                if (leaveError == null)
                {
                    client.RememberVisit(visit);
                }
            });
            leaving = false;
            dirty = true;
        }
    }
}
