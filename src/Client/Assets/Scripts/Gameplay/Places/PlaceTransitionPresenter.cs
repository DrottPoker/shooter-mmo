using System;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Presents the local player's changes of place, as Buildings And Underground in
    // docs/GAME_DESIGN.md decides: it feeds PlaceTransitionCover each frame with the place of the
    // presented position, whether the predicted position stands in a transition end's volume, the
    // worker's OwnerPlaceTransition, and the tick of the newest owner snapshot, and raises
    // PlaceChanged when the place of the presented position changed, also for the first place of a
    // new local player. When the message arrives it turns the camera, so the camera keeps its angle
    // to the direction of travel, and on a change of place it switches the camera's collision off
    // underground, where the camera passes the walls. While the cover shows, the pointer does not
    // reach the World. The handlers only note what arrived, because their order against the local
    // player's own snapshot handler is not fixed; LateUpdate acts before the cutaway and the camera.
    // Losing the local player releases any streamed room.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.Place)]
    public sealed class PlaceTransitionPresenter : MonoBehaviour, IWorldEntryReadiness
    {
        // How near an opening the room behind it is prepared, several seconds at a run, and how much
        // farther away it is given up.
        private const float RoomAheadDistance = 30f;
        private const float RoomAheadMargin = 10f;

        private UndergroundRoomStream roomStream;

        public bool IsReadyForEntry => roomStream == null || roomStream.IsReady;

        public void SetRoomStream(UndergroundRoomStream stream)
        {
            roomStream?.Dispose();
            roomStream = stream;
        }

        private void OnDestroy()
        {
            roomStream?.Dispose();
        }

        private readonly PlaceTransitionCover cover = new PlaceTransitionCover();
        private WorldPlacesAuthoring places;
        private LocalPlayerSource localPlayers;
        private IRealtimeMovementChannel movement;
        private WorldInputFocus inputFocus;
        private Func<bool> pointerCapture;
        private bool subscribed;

        // The local player the cover belongs to, and the movement session whose ticks it counts.
        private LocalPlayerController player;
        private NetworkMovementSession movementSession;

        // What arrived since the last LateUpdate.
        private bool messageArrived;
        private uint messageTick;
        private float pendingTurnDegrees;
        private bool snapshotHandled;
        private uint snapshotTick;

        // Raised in LateUpdate when the place of the presented position changed, also for the
        // first place of a new local player.
        public event Action PlaceChanged;

        // 0 while the World shows, 1 while it is black.
        public float CoverAlpha
        {
            get { return cover.Alpha; }
        }

        public bool IsCovered
        {
            get { return cover.IsCovered; }
        }

        // The place of the local player's presented position, or -1 in no place or without one.
        public int PlaceIndex
        {
            get { return player != null && cover.HasPlace ? cover.Place : -1; }
        }

        // The kind of that place, one of WorldPlaceKinds; without a place, the surface.
        public string PlaceKind
        {
            get { return places != null ? places.PlaceKind(PlaceIndex) : WorldPlaceKinds.Surface; }
        }

        public bool IsUnderground
        {
            get { return places != null && places.IsUnderground(PlaceIndex); }
        }

        public WorldPlacesAuthoring Places
        {
            get { return places; }
        }

        // The local player whose place this is, or null.
        public LocalPlayerController Player
        {
            get { return player; }
        }

        // Called by the composition root before the component is activated. The places may be null
        // for a scene without them.
        public void Initialize(
            WorldPlacesAuthoring worldPlaces,
            LocalPlayerSource localPlayerSource,
            IRealtimeMovementChannel movementChannel,
            WorldInputFocus focus)
        {
            Unsubscribe();
            places = worldPlaces;
            localPlayers = localPlayerSource;
            movement = movementChannel;
            inputFocus = focus;
            if (isActiveAndEnabled)
            {
                Subscribe();
            }
        }

        // The camera's turn after a transition: the arrival yaw of an end is the way a character
        // faces when it comes out of that end, so walking into the entered end faces the opposite
        // of its arrival yaw. Between -180 and 180 degrees.
        public static float TurnDegrees(float arrivalYaw, float enteredEndArrivalYaw)
        {
            return Mathf.DeltaAngle(0f, arrivalYaw - (enteredEndArrivalYaw + 180f));
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void LateUpdate()
        {
            var current = localPlayers != null ? localPlayers.Controller : null;
            if (!ReferenceEquals(current, player))
            {
                player = current;
                cover.Reset();
                movementSession = null;
                ClearArrivals();
            }

            if (places == null || player == null)
            {
                roomStream?.Show(null, null, 0f);
                ClearArrivals();
                return;
            }

            var session = movement != null ? movement.MovementSession : null;
            if (!ReferenceEquals(session, movementSession))
            {
                movementSession = session;
                cover.ForgetSession();
            }

            var playerCamera = player.PlayerCamera;
            if (messageArrived)
            {
                cover.ReceiveMessage(messageTick);
                if (playerCamera != null)
                {
                    playerCamera.RotateYaw(pendingTurnDegrees);
                }
            }

            if (snapshotHandled)
            {
                cover.NoteSnapshot(snapshotTick);
            }

            ClearArrivals();
            // Only an end that can be entered has a volume: a position at an arrival-only end, or
            // where its document's all-zero volume lies, is in none.
            var inVolume = false;
            if (player.IsServerAuthoritative)
            {
                var predicted = player.PredictedState;
                inVolume = places.TryFindTransitionEnd(
                    new Vector3(predicted.PositionX, predicted.PositionY, predicted.PositionZ),
                    out _,
                    out _);
            }

            var position = player.transform.position;
            var currentPlace = places.FindPlace(position);
            if (roomStream != null)
            {
                var ahead = places.RoomBehindOpening(currentPlace, position, RoomAheadDistance, roomStream.Ahead, RoomAheadMargin);
                roomStream.Show(places.RoomAddress(currentPlace), ahead, Time.unscaledDeltaTime);
            }

            if (!cover.Advance(Time.unscaledDeltaTime, currentPlace, inVolume, !IsReadyForEntry))
            {
                return;
            }

            if (playerCamera != null)
            {
                playerCamera.CollisionEnabled = !IsUnderground;
            }

            PlaceChanged?.Invoke();
        }

        private void OnOwnerPlaceTransitionReceived(RealtimeOwnerPlaceTransition transition)
        {
            if (places == null || transition == null)
            {
                return;
            }

            messageArrived = true;
            messageTick = transition.ServerTick;
            pendingTurnDegrees += TurnOf(transition);
        }

        private void OnOwnerSimulationSnapshotReceived(RealtimeOwnerSimulationSnapshot snapshot)
        {
            if (snapshot == null)
            {
                return;
            }

            if (!snapshotHandled || PlaceTransitionCover.IsAtOrAfter(snapshot.ServerTick, snapshotTick))
            {
                snapshotTick = snapshot.ServerTick;
            }

            snapshotHandled = true;
        }

        // The turn for a transition of the scene's places, or none for one the scene does not know.
        private float TurnOf(RealtimeOwnerPlaceTransition transition)
        {
            var index = places.TransitionIndex(transition.TransitionId);
            if (index < 0 || transition.ArrivalEnd >= WorldPlaces.TransitionEndCount)
            {
                return 0f;
            }

            var entered = WorldPlaces.OtherEnd(transition.ArrivalEnd);
            return TurnDegrees(
                places.Arrival(index, transition.ArrivalEnd).yawDegrees,
                places.Arrival(index, entered).yawDegrees);
        }

        private void ClearArrivals()
        {
            messageArrived = false;
            messageTick = 0;
            pendingTurnDegrees = 0f;
            snapshotHandled = false;
            snapshotTick = 0;
        }

        private void Subscribe()
        {
            if (subscribed)
            {
                return;
            }

            if (movement != null)
            {
                movement.OwnerPlaceTransitionReceived += OnOwnerPlaceTransitionReceived;
                movement.OwnerSimulationSnapshotReceived += OnOwnerSimulationSnapshotReceived;
            }

            pointerCapture ??= () => cover.IsCovered;
            inputFocus?.AddCapture(pointerCapture);
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }

            if (movement != null)
            {
                movement.OwnerPlaceTransitionReceived -= OnOwnerPlaceTransitionReceived;
                movement.OwnerSimulationSnapshotReceived -= OnOwnerSimulationSnapshotReceived;
            }

            inputFocus?.RemoveCapture(pointerCapture);
            subscribed = false;
        }
    }
}
