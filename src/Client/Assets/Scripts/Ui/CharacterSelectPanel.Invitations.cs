using System.Collections;
using System.Linq;
using Mmorpg.Client.Networking;
using Mmorpg.WorldData.Text;

namespace Mmorpg.Client.Ui
{
    public sealed partial class CharacterSelectPanel
    {
        private void RefreshShardFriends()
        {
            if (social == null || shardDetails.Count != state.Shards.Count)
            {
                return;
            }

            // Keep the row and its double-click handler while presence changes.
            for (var index = 0; index < shardDetails.Count; index++)
            {
                var shard = state.Shards[index];
                var names = social.Rows.Where(r => r.kind == "friend" && r.shardId == shard.id &&
                        !string.IsNullOrEmpty(r.character))
                    .Select(r => r.character).OrderBy(n => n).ToArray();
                var detail = AccountEntryPresentation.ShardDetail(shard);
                if (names.Length > 0)
                {
                    detail = texts.Get("ui/social/friends") + " (" + names.Length + ")  " +
                        string.Join(", ", names.Take(2)) + AccountEntryPresentation.Separator + detail;
                }

                shardDetails[index].text = detail;
            }
        }

        private bool ProcessVisit()
        {
            var visit = social?.TakeVisit();
            if (visit != null)
            {
                ClearExitNotice();
                BeginOperation(ClientOperation.LoadSelection, PrepareVisit(visit), texts.Get("ui/characters/refreshing"));
                return true;
            }

            if (waiting == null)
            {
                return false;
            }

            if (socialWindow.IsOpen || !state.CanJoinInvitation(waiting.CharacterId, waiting.ShardId))
            {
                CancelVisit();
                return false;
            }

            if (notices != null && notices.TryGetBody(out _, out _))
            {
                return false;
            }

            // One ordinary attempt. A full destination or a longer combat delay
            // leaves the normal selection screen in control.
            waiting = null;
            BeginJoin();
            return true;
        }

        private IEnumerator PrepareVisit(ShardVisit visit)
        {
            yield return RefreshShardsRoutine(visit.ShardId);
            if (operationStepFailed)
            {
                yield break;
            }

            if (!state.CanJoinInvitation(visit.CharacterId, visit.ShardId))
            {
                var target = state.Shards.FirstOrDefault(shard => shard.id == visit.ShardId);
                SetStatus(texts.Get(target != null && !target.isOnline && target.capacity > 0
                    ? "ui/visit/full-select" : "ui/visit/not-available"), TemporaryUiKit.WarningColor);
                yield break;
            }

            waiting = visit;
            SetStatus(texts.Format("ui/visit/wait",
                MessageArgument.Text("shard", state.SelectedShard.displayName)), TemporaryUiKit.TextSecondary);
        }

        private void CancelVisit()
        {
            if (waiting == null)
            {
                return;
            }

            waiting = null;
            SetStatus(AccountEntryPresentation.SelectionSummary(state, texts), TemporaryUiKit.TextSecondary);
            RefreshBusy();
        }
    }
}
