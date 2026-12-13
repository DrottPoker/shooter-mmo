using System;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.WorldActors
{
    public interface IWorldInteractionTarget
    {
        RealtimeWorldInteractionTargetKind TargetKind { get; }
        ulong TargetEntityId { get; }
        Guid TargetRuntimeId { get; }
        long TargetRevision { get; }
        bool IsTargetActive { get; }
        string TargetDisplayName { get; }

        // Where the player walks to before it asks the worker to open the interaction.
        Vector3 TargetPosition { get; }
    }

    [DisallowMultipleComponent]
    public class WorldActorView : MonoBehaviour, IWorldInteractionTarget
    {
        private readonly RendererConcealment concealment = new RendererConcealment();
        private BoxCollider interactionCollider;

        public ulong TargetEntityId { get; private set; }
        public Guid TargetRuntimeId { get; private set; }
        public long TargetRevision { get; private set; }
        public bool IsTargetActive { get; private set; }
        public string TargetDisplayName { get; private set; } = string.Empty;
        public string ActorDefinitionId { get; private set; } = string.Empty;
        public string PresentationArchetypeId { get; private set; } = string.Empty;

        // A Mob's level and whether it attacks on sight, which its nameplate shows; 0 and None
        // for every other actor kind.
        public int Level { get; private set; }
        public RealtimeWorldActorAggression Aggression { get; private set; }

        // The top of the interaction bounds above the root, where a health bar can sit.
        public float TargetHeight { get; private set; }

        // How far the interaction bounds reach from the root along the ground, such as for a
        // target ring.
        public float TargetRadius { get; private set; }

        public Vector3 TargetPosition
        {
            get { return transform.position; }
        }
        public RealtimeWorldInteractionTargetKind TargetKind
        {
            get { return RealtimeWorldInteractionTargetKind.WorldActor; }
        }

        // Whether the building cutaway conceals the actor, which stands on a hidden storey:
        // nothing of it draws and the pointer cannot pick it, while it keeps moving and animating.
        public bool IsConcealed
        {
            get { return concealment.IsConcealed; }
        }

        // Called again while concealed, with the time since the last call, it also conceals the
        // renderers that arrived since.
        public void SetConcealed(bool concealed, float deltaTime = 0f)
        {
            concealment.Apply(transform, concealed, deltaTime);
            var clickable = IsTargetActive && !concealed;
            if (interactionCollider != null && interactionCollider.enabled != clickable)
            {
                interactionCollider.enabled = clickable;
            }
        }

        public virtual void Initialize(WorldActorClientEntry actor)
        {
            if (actor == null)
            {
                throw new ArgumentNullException(nameof(actor));
            }

            TargetEntityId = actor.EntityId;
            TargetRuntimeId = actor.RuntimeActorId;
            TargetDisplayName = actor.DisplayName;
            ActorDefinitionId = actor.ActorDefinitionId;
            PresentationArchetypeId = actor.PresentationArchetypeId;
            Level = actor.Level;
            Aggression = actor.Aggression;
            var boundsTransform = transform.Find("InteractionTargetBounds");
            if (boundsTransform == null)
            {
                var boundsObject = new GameObject("InteractionTargetBounds");
                boundsTransform = boundsObject.transform;
                boundsTransform.SetParent(transform, false);
            }

            interactionCollider = boundsTransform.GetComponent<BoxCollider>();
            if (interactionCollider == null)
            {
                interactionCollider = boundsTransform.gameObject.AddComponent<BoxCollider>();
            }

            interactionCollider.isTrigger = true;
            interactionCollider.center = new Vector3(
                actor.BoundsCenterX,
                actor.BoundsCenterY,
                actor.BoundsCenterZ);
            interactionCollider.size = new Vector3(
                actor.BoundsSizeX,
                actor.BoundsSizeY,
                actor.BoundsSizeZ);
            TargetHeight = Mathf.Max(0f, actor.BoundsCenterY + (actor.BoundsSizeY * 0.5f));
            TargetRadius = Mathf.Max(
                Mathf.Abs(actor.BoundsCenterX) + (actor.BoundsSizeX * 0.5f),
                Mathf.Abs(actor.BoundsCenterZ) + (actor.BoundsSizeZ * 0.5f));
            Apply(actor);
        }

        public virtual void Apply(WorldActorClientEntry actor)
        {
            if (actor == null
                || actor.EntityId != TargetEntityId
                || actor.RuntimeActorId != TargetRuntimeId)
            {
                throw new InvalidOperationException(
                    "World actor presentation cannot change runtime identity.");
            }

            TargetRevision = actor.InteractionRevision;
            IsTargetActive = actor.IsActive;
            ApplyPose(actor);
            if (interactionCollider != null)
            {
                interactionCollider.enabled = actor.IsActive && !IsConcealed;
            }

            ApplyActivity(actor.IsActive);
        }

        // Places the actor at its replicated pose.
        protected virtual void ApplyPose(WorldActorClientEntry actor)
        {
            transform.SetPositionAndRotation(
                new Vector3(actor.PositionX, actor.PositionY, actor.PositionZ),
                Quaternion.Euler(0f, actor.YawDegrees, 0f));
        }

        // An inactive actor, such as a dead Mob, is hidden until it returns.
        protected virtual void ApplyActivity(bool isActive)
        {
            gameObject.SetActive(isActive);
        }
    }

    public sealed class NpcView : WorldActorView
    {
    }

    // A Mob travels in the snapshots while its pose changes and rests at the pose of its
    // newest reliable state, unless its spawn says that it walked. RemoteActorMovement
    // interpolates the snapshots like a remote player's and settles on the rest pose without a
    // jump.
    public sealed class MobView : WorldActorView
    {
        private readonly RemoteActorMovement movement = new RemoteActorMovement();
        private long appliedStateRevision = long.MinValue;
        private int presentedDiscontinuities;
        private Vector3 restPosition;
        private float restYawDegrees;

        // The snapshot movement of this Mob. Presentation only.
        public RemoteActorMovement Movement
        {
            get { return movement; }
        }

        // The creature with clips of its own that this Mob's prefab shows, such as a wolf, or null.
        // Found once, so presentation that runs every frame never looks it up.
        public CreatureAnimator Creature { get; private set; }

        public override void Initialize(WorldActorClientEntry actor)
        {
            Creature = GetComponent<CreatureAnimator>();
            base.Initialize(actor);
        }

        // Lets the joined session's snapshots move this Mob.
        public void ConfigureMovement(NetworkMovementSession session)
        {
            movement.ConfigureForSession(session);
        }

        // Records of this Mob that showed it away from its pose were lost before this view
        // existed, such as while its prefab loaded: its next snapshot away from that pose shows
        // it where it is instead of sliding there.
        public void StartAtNextSnapshot()
        {
            movement.StartAtNextSnapshot();
        }

        // Buffers a snapshot record of this Mob. A hidden Mob, such as a dead one, ignores it.
        public void PushSnapshot(uint serverTick, RealtimeEntitySnapshot record)
        {
            if (record == null
                || !IsTargetActive
                || !movement.PushSnapshot(
                    serverTick,
                    RemoteMovementPresenter.ToMovementState(record),
                    restPosition,
                    restYawDegrees))
            {
                return;
            }

            ApplyMovementPose();
        }

        protected override void ApplyPose(WorldActorClientEntry actor)
        {
            restPosition = new Vector3(actor.PositionX, actor.PositionY, actor.PositionZ);
            restYawDegrees = actor.YawDegrees;
            if (!actor.IsActive)
            {
                // A hidden Mob starts again from its reliable pose when it returns.
                movement.Clear();
                appliedStateRevision = actor.StateRevision;
                base.ApplyPose(actor);
                return;
            }

            // A rebuild applies every actor again; only a newer state can move this one.
            if (actor.StateRevision == appliedStateRevision)
            {
                return;
            }

            appliedStateRevision = actor.StateRevision;

            // A Mob that walked when its spawn was sent walks on from the spawn's pose, also when
            // its view appears only after its prefab loaded; any other pose is a rest pose.
            if (actor.IsMoving && movement.StartMovingFrom(actor.PoseTick, restPosition, restYawDegrees))
            {
                ApplyMovementPose();
                return;
            }

            if (!movement.TrySettle(restPosition, restYawDegrees))
            {
                base.ApplyPose(actor);
            }
        }

        private void Update()
        {
            if (movement.Advance(Time.unscaledDeltaTime, Time.deltaTime))
            {
                ApplyMovementPose();
            }
        }

        private void ApplyMovementPose()
        {
            transform.SetPositionAndRotation(movement.Position, movement.Rotation);
            if (movement.Discontinuities != presentedDiscontinuities)
            {
                // A teleport or a start from the rest pose: loose cloth is carried along.
                presentedDiscontinuities = movement.Discontinuities;
                ClothChainSolver.NotifyDiscontinuity(gameObject);
            }
        }
    }

    // A depleted resource node stays visible but cannot be targeted until it respawns. An
    // authored prefab provides an "Available" and a "Depleted" child; the development
    // fallback primitive shrinks instead.
    public sealed class ResourceNodeView : WorldActorView
    {
        public const string AvailableModelName = "Available";
        public const string DepletedModelName = "Depleted";
        private const float DepletedFallbackHeight = 0.35f;

        private Transform availableModel;
        private Transform depletedModel;
        private Vector3 fallbackScale;
        private bool resolved;

        public bool IsDepleted { get; private set; }

        protected override void ApplyActivity(bool isActive)
        {
            ResolveModels();
            IsDepleted = !isActive;
            gameObject.SetActive(true);
            if (availableModel != null && depletedModel != null)
            {
                availableModel.gameObject.SetActive(isActive);
                depletedModel.gameObject.SetActive(!isActive);
                return;
            }

            transform.localScale = isActive
                ? fallbackScale
                : new Vector3(fallbackScale.x, fallbackScale.y * DepletedFallbackHeight, fallbackScale.z);
        }

        private void ResolveModels()
        {
            if (resolved)
            {
                return;
            }

            resolved = true;
            availableModel = transform.Find(AvailableModelName);
            depletedModel = transform.Find(DepletedModelName);
            fallbackScale = transform.localScale;
        }
    }
}
