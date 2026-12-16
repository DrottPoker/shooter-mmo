using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The cover over the World while the local player changes place, as Buildings And Underground
    // in docs/GAME_DESIGN.md decides: the picture fades to black, stays black until the client has
    // arrived, and fades in again. PlaceTransitionPresenter feeds it once a frame; it is a plain
    // class, so tests drive it without a scene. Its alpha goes from 0, clear, to 1, black:
    // 1. The predicted position is inside the volume of a transition end that can be entered: the
    //    alpha rises to 1 over FadeOutSeconds.
    // 2. The worker's OwnerPlaceTransition arrived: the alpha is 1 at once.
    // 3. The place of the presented position changed, for any reason: the alpha is 1 at once. The
    //    first place after Reset is taken without a cover, because the World entry covers it.
    // 4. The cover fades to 0 over FadeInSeconds once a pending message's tick reached an owner
    //    snapshot and a frame has passed since, so the snap is on the transform; once the place
    //    changed without a message and MessageGraceSeconds passed; or, whatever else, once
    //    GiveUpSeconds passed since the cover began. After a give-up rule 1 waits until the
    //    predicted position has left every volume.
    // 5. A new trigger while it fades takes it back to 1 by the rule that fired.
    // 6. While the destination room loads, it stays black regardless of network timeouts.
    public sealed class PlaceTransitionCover
    {
        public const float FadeOutSeconds = 0.25f;
        public const float FadeInSeconds = 0.35f;
        public const float MessageGraceSeconds = 0.3f;
        public const float GiveUpSeconds = 3f;

        private int frame;
        private float time;

        // Whether the cover is wanted: the alpha rises to 1 or stays there.
        private bool covering;
        private float coverStartedAt;

        // Whether the place changed since the cover began, and when.
        private bool placeChanged;
        private float placeChangedAt;

        private bool messagePending;
        private uint messageTick;

        private bool hasSnapshot;
        private uint newestSnapshotTick;

        // The frame in which the pending message's tick reached an owner snapshot, or -1.
        private int releaseArmedFrame = -1;

        // After a give-up, rule 1 waits until the predicted position left every volume.
        private bool waitingToLeaveVolumes;

        public float Alpha { get; private set; }

        public bool IsCovered
        {
            get { return Alpha > 0f; }
        }

        // The place of the presented position, -1 in no place or before the first frame.
        public int Place { get; private set; } = -1;

        public bool HasPlace { get; private set; }

        public bool IsMessagePending
        {
            get { return messagePending; }
        }

        // Forgets everything, as for a new local player: clear, and no place yet.
        public void Reset()
        {
            frame = 0;
            time = 0f;
            covering = false;
            coverStartedAt = 0f;
            placeChanged = false;
            placeChangedAt = 0f;
            messagePending = false;
            messageTick = 0;
            hasSnapshot = false;
            newestSnapshotTick = 0;
            releaseArmedFrame = -1;
            waitingToLeaveVolumes = false;
            Alpha = 0f;
            Place = -1;
            HasPlace = false;
        }

        // Rule 2: the worker moved the character through a transition in the tick.
        public void ReceiveMessage(uint serverTick)
        {
            BeginCover();
            Alpha = 1f;
            messagePending = true;
            messageTick = serverTick;
            releaseArmedFrame = -1;
        }

        // An owner snapshot of the tick was handled; the snapshots from the message's tick on
        // carry the new position.
        public void NoteSnapshot(uint serverTick)
        {
            if (!hasSnapshot || IsAtOrAfter(serverTick, newestSnapshotTick))
            {
                newestSnapshotTick = serverTick;
                hasSnapshot = true;
            }
        }

        // A new movement session counts its ticks anew, so a message of the old one waits for
        // nothing any more and the cover releases by the other rules.
        public void ForgetSession()
        {
            hasSnapshot = false;
            newestSnapshotTick = 0;
            messagePending = false;
            releaseArmedFrame = -1;
        }

        // One frame with the place of the presented position and whether the predicted position is
        // inside a transition end's volume. Returns true when the place changed, also for the
        // first place.
        public bool Advance(float deltaTime, int presentedPlace, bool predictedInVolume, bool loadingRoom = false)
        {
            var delta = Mathf.Max(0f, deltaTime);
            frame++;
            time += delta;

            // The fade moves by what the frame before decided, so a frame in which a rule covers
            // draws black, and a release starts to fade in the frame after it.
            Alpha = covering
                ? Mathf.MoveTowards(Alpha, 1f, delta / FadeOutSeconds)
                : Mathf.MoveTowards(Alpha, 0f, delta / FadeInSeconds);
            var changed = false;
            if (!HasPlace)
            {
                HasPlace = true;
                Place = presentedPlace;
                changed = true;
            }
            else if (presentedPlace != Place)
            {
                Place = presentedPlace;
                changed = true;
                BeginCover();
                Alpha = 1f;
                placeChanged = true;
                placeChangedAt = time;
            }

            if (!predictedInVolume)
            {
                waitingToLeaveVolumes = false;
            }
            else if (!waitingToLeaveVolumes)
            {
                BeginCover();
            }

            if (messagePending
                && releaseArmedFrame < 0
                && hasSnapshot
                && IsAtOrAfter(newestSnapshotTick, messageTick))
            {
                releaseArmedFrame = frame;
            }

            if (covering && ShouldRelease())
            {
                Release();
            }

            // A network timeout can release prediction, but it cannot reveal an unloaded room.
            if (loadingRoom)
            {
                Alpha = 1f;
            }

            return changed;
        }

        // Whether a tick is the other or later, across the wrap of the tick counter.
        public static bool IsAtOrAfter(uint tick, uint other)
        {
            return unchecked((int)(tick - other)) >= 0;
        }

        private void BeginCover()
        {
            if (covering)
            {
                return;
            }

            covering = true;
            coverStartedAt = time;
            placeChanged = false;
        }

        private bool ShouldRelease()
        {
            if (messagePending && releaseArmedFrame >= 0 && frame > releaseArmedFrame)
            {
                return true;
            }

            if (!messagePending && placeChanged && time - placeChangedAt >= MessageGraceSeconds)
            {
                return true;
            }

            // Nothing of the change arrived in time, as when the worker did not move the character
            // or a snapshot was lost with its connection.
            if (time - coverStartedAt >= GiveUpSeconds)
            {
                waitingToLeaveVolumes = true;
                return true;
            }

            return false;
        }

        private void Release()
        {
            covering = false;
            messagePending = false;
            placeChanged = false;
            releaseArmedFrame = -1;
        }
    }
}
