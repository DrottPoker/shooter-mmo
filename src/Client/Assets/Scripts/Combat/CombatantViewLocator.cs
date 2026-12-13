using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Networking;
using Mmorpg.Client.WorldActors;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Where a combatant is presented: its root, the ground point, its height above it, and how
    // far its bounds reach along the ground.
    public readonly struct CombatantView
    {
        public CombatantView(Transform root, float height, string displayName, float radius)
        {
            Root = root;
            Height = height;
            DisplayName = displayName ?? string.Empty;
            Radius = radius;
        }

        public Transform Root { get; }

        public float Height { get; }

        // How far the combatant's bounds reach from the root along the ground, or 0 when unknown.
        public float Radius { get; }

        public string DisplayName { get; }

        public Vector3 Position
        {
            get { return Root.position; }
        }

        public Vector3 Top
        {
            get { return Root.position + (Vector3.up * Height); }
        }

        public Vector3 Center
        {
            get { return Root.position + (Vector3.up * (Height * 0.5f)); }
        }
    }

    // Finds the presentation of a combatant by network entity id in the open World scene:
    // the local player, another player, or a world actor. Presentation only; the worker
    // decides range and line of sight from its own state.
    public sealed class CombatantViewLocator
    {
        public const string LocalPlayerName = "You";
        private const float FallbackHeight = 1.8f;
        private static readonly Dictionary<ulong, RemotePlayerView> NoRemotePlayers =
            new Dictionary<ulong, RemotePlayerView>();
        private static readonly Dictionary<ulong, WorldActorView> NoWorldActors =
            new Dictionary<ulong, WorldActorView>();

        private readonly IRealtimeMovementChannel realtimeMovement;
        private readonly WorldSceneContext sceneContext;
        private readonly WorldActorPresentationController actorPresentation;

        public CombatantViewLocator(
            IRealtimeMovementChannel realtimeMovement,
            WorldSceneContext sceneContext,
            WorldActorPresentationController actorPresentation)
        {
            this.realtimeMovement = realtimeMovement;
            this.sceneContext = sceneContext;
            this.actorPresentation = actorPresentation;
        }

        // The local player of the joined session, or null before it spawned.
        public LocalPlayerController LocalPlayer
        {
            get { return sceneContext != null ? sceneContext.LocalPlayer : null; }
        }

        public ulong ControlledEntityId
        {
            get
            {
                var session = realtimeMovement != null ? realtimeMovement.MovementSession : null;
                return session != null ? session.ControlledEntityId : 0;
            }
        }

        // The camera of the local player, which every screen-space presentation uses.
        public Camera PlayerCamera
        {
            get
            {
                var player = LocalPlayer;
                return player != null && player.PlayerCamera != null
                    ? player.PlayerCamera.Camera
                    : null;
            }
        }

        // The presentations of the other players in view.
        public Dictionary<ulong, RemotePlayerView>.ValueCollection RemotePlayers
        {
            get { return sceneContext != null ? sceneContext.RemotePlayers : NoRemotePlayers.Values; }
        }

        // The presentations of the world actors in view, such as the Mobs. A collection of the
        // dictionary's own type, so a foreach over it allocates nothing.
        public Dictionary<ulong, WorldActorView>.ValueCollection WorldActors
        {
            get { return actorPresentation != null ? actorPresentation.Views : NoWorldActors.Values; }
        }

        // Whether the combatant is a Mob, visible or not.
        public bool IsMob(ulong entityId)
        {
            return actorPresentation != null
                && actorPresentation.TryGetView(entityId, out var actor)
                && actor is MobView;
        }

        // The visible view of a Mob, or false for a player, another actor kind, a hidden Mob, or a
        // Mob that the building cutaway conceals.
        public bool TryGetMob(ulong entityId, out MobView mob)
        {
            mob = null;
            if (actorPresentation == null || !actorPresentation.TryGetView(entityId, out var actor))
            {
                return false;
            }

            mob = actor as MobView;
            return mob != null && mob.gameObject.activeInHierarchy && !mob.IsConcealed;
        }

        // A visible presentation of the combatant, or false when it has none right now,
        // such as a hidden dead Mob, an actor whose view waits to be made, or a character that
        // the building cutaway conceals.
        public bool TryGetView(ulong entityId, out CombatantView view)
        {
            return TryFind(entityId, false, out view);
        }

        // The root of the combatant's body, also while the building cutaway conceals it, so its
        // animation goes on unseen and is right when it shows again. For everything that shows,
        // use TryGetView.
        public bool TryGetBodyRoot(ulong entityId, out Transform root)
        {
            var found = TryFind(entityId, true, out var view);
            root = found ? view.Root : null;
            return found;
        }

        private bool TryFind(ulong entityId, bool alsoConcealed, out CombatantView view)
        {
            view = default(CombatantView);
            if (entityId == 0)
            {
                return false;
            }

            if (entityId == ControlledEntityId)
            {
                var player = LocalPlayer;
                if (player == null)
                {
                    return false;
                }

                var collision = realtimeMovement.MovementSession.Settings.CharacterCollision;
                view = new CombatantView(
                    player.transform,
                    collision.Height,
                    LocalPlayerName,
                    collision.Radius);
                return true;
            }

            if (sceneContext != null
                && sceneContext.TryGetRemotePlayer(entityId, out var remote)
                && remote.gameObject.activeInHierarchy
                && (alsoConcealed || !remote.IsConcealed))
            {
                view = new CombatantView(
                    remote.transform,
                    remote.TargetHeight > 0f ? remote.TargetHeight : FallbackHeight,
                    remote.DisplayName,
                    remote.TargetRadius);
                return true;
            }

            if (actorPresentation != null
                && actorPresentation.TryGetView(entityId, out var actor)
                && actor.gameObject.activeInHierarchy
                && (alsoConcealed || !actor.IsConcealed))
            {
                view = new CombatantView(
                    actor.transform,
                    actor.TargetHeight > 0f ? actor.TargetHeight : FallbackHeight,
                    actor.TargetDisplayName,
                    actor.TargetRadius);
                return true;
            }

            return false;
        }
    }
}
