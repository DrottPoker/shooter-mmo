using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Items.Presentation;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Presentation of another player, in the body model, look, and garments the server sends for
    // it. Its only collider is a runtime trigger capsule of the movement capsule's size, so the
    // pointer can pick the player; it never blocks anything.
    // With the body tint setting on, the body is tinted orange for a person and blue for a
    // development bot, so neither can be taken for the purple local player.
    [DisallowMultipleComponent]
    public sealed class RemotePlayerView : MonoBehaviour
    {
        private const string PointerTargetName = "PointerTargetBounds";

        private readonly RemoteMovementPresenter movement = new RemoteMovementPresenter();
        private readonly RendererConcealment concealment = new RendererConcealment();
        private CharacterLocomotionAnimator body;
        private CapsuleCollider pointerTarget;
        private int presentedDiscontinuities;

        // The local player's collision chunks, which ground this player where they are loaded.
        private UnityWorldCollisionStream collisionStream;

        public ulong NetworkEntityId { get; private set; }

#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
        internal RealtimeEntitySpawn ReplaySpawn(RealtimeCharacterAppearance appearance)
        {
            if (!movement.TryGetNewestState(out var tick, out var pose))
            {
                throw new System.InvalidOperationException("Missing remote player pose at capture.");
            }
            var state = new RealtimePlayerState(pose.PositionX, pose.PositionY, pose.PositionZ,
                pose.VelocityX, pose.VelocityY, pose.VelocityZ, pose.YawDegrees, pose.IsGrounded);
            return new RealtimeEntitySpawn(NetworkEntityId, RealtimeEntityKind.Player, PersistentId,
                DisplayName, ArchetypeId, tick, state, appearance);
        }
#endif

        // Whether the presented pose ran out of snapshots while this player moved.
        public bool IsMovementStarved
        {
            get { return movement.IsStarved; }
        }

        // The animated body of the player, or null without one. A body that left the player, as
        // when its body slot shows another model, is looked up again.
        public CharacterLocomotionAnimator Body
        {
            get
            {
                if (body == null || !body.transform.IsChildOf(transform))
                {
                    body = GetComponentInChildren<CharacterLocomotionAnimator>(true);
                }

                return body;
            }
        }

        public string PersistentId { get; private set; }

        public string DisplayName { get; private set; }

        public string ArchetypeId { get; private set; }

        public bool IsDevelopmentBot => ArchetypeId == RealtimePlayerArchetypeIds.DevelopmentBot;

        // The height of the movement capsule above the root, the player's ground point.
        public float TargetHeight { get; private set; }

        // The radius of the movement capsule.
        public float TargetRadius { get; private set; }

        // Whether the building cutaway conceals the player, who stands on a hidden storey: nothing
        // of it draws and the pointer cannot pick it, while it keeps moving and animating.
        public bool IsConcealed
        {
            get { return concealment.IsConcealed; }
        }

        // Called again while concealed, with the time since the last call, it also conceals the
        // renderers that arrived since.
        public void SetConcealed(bool concealed, float deltaTime = 0f)
        {
            concealment.Apply(transform, concealed, deltaTime);
            if (pointerTarget != null && pointerTarget.enabled == concealed)
            {
                pointerTarget.enabled = !concealed;
            }
        }

        public static bool SupportsArchetype(string archetypeId)
        {
            return string.Equals(archetypeId, RealtimePlayerArchetypeIds.Player, System.StringComparison.Ordinal)
                || string.Equals(archetypeId, RealtimePlayerArchetypeIds.DevelopmentBot, System.StringComparison.Ordinal);
        }

        // The collision stream is the joined session's, whose loaded chunks ground the player and
        // whose revision tells when they changed; null for none.
        public void Initialize(
            ulong networkEntityId,
            string persistentId,
            string displayName,
            string archetypeId,
            int simulationTickRateHz,
            int snapshotRateHz,
            UnityWorldCollisionStream worldCollisionStream,
            CharacterCollisionSettings characterCollision)
        {
            NetworkEntityId = networkEntityId;
            PersistentId = persistentId;
            DisplayName = displayName;
            ArchetypeId = archetypeId;
            collisionStream = worldCollisionStream;
            movement.Configure(
                simulationTickRateHz,
                snapshotRateHz,
                collisionStream != null ? collisionStream.CollisionWorld : null,
                characterCollision);
            name = "RemotePlayer_" + networkEntityId + "_" + displayName;
            ConfigurePointerTarget(characterCollision);
        }

        // The look the server sent last, or null before one arrived.
        public RealtimeCharacterAppearance Appearance { get; private set; }

        // Puts in the body of the model, the default for none or an unknown name, before the body
        // is combined and given its look and tint; true when it put in a new body.
        public bool ShowBody(string bodyModel)
        {
            var slot = GetComponentInChildren<PlayerBodySlot>(true);
            return slot != null && slot.Models != null && slot.Show(slot.Models.NamedOrDefault(bodyModel));
        }

        public void ApplyBodyTint(bool tinted, PlayerBodyMaterials materials)
        {
            var appearance = GetComponentInChildren<PlayerBodyAppearance>(true);
            if (appearance != null)
            {
                appearance.ApplyTint(tinted, PlayerBodyColors.ForRemote(ArchetypeId), materials);
            }
        }

        // Shows the look the server sent, dressed in the garments of the items others see.
        public void ApplyAppearance(
            RealtimeCharacterAppearance appearance,
            ItemPresentationCatalogIndex presentation,
            PlayerBodyMaterials materials)
        {
            Appearance = appearance;
            var body = GetComponentInChildren<PlayerBodyAppearance>(true);
            if (body != null)
            {
                body.ApplyLook(DressedLook(appearance, body.Catalog, presentation), materials);
            }
        }

        // The look of a character as others see it: its own look, its hair, and the garments of
        // its visible items, with its headwear as it wears it, holding the tool it uses.
        public static BodyLook DressedLook(
            RealtimeCharacterAppearance appearance,
            BodyAppearanceCatalog catalog,
            ItemPresentationCatalogIndex presentation)
        {
            return appearance == null
                ? BodyLook.Default
                : EquipmentGarments.Dress(
                    CharacterLooks.LookOf(appearance.Choices),
                    catalog,
                    CharacterLooks.EquipmentOf(appearance),
                    presentation,
                    appearance.HeadwearLowered,
                    appearance.ToolInUse);
        }

        // The initial state of the spawn.
        public void PushSnapshot(uint serverTick, RealtimePlayerState state)
        {
            if (state != null)
            {
                Push(serverTick, RemoteMovementPresenter.ToMovementState(state));
            }
        }

        // A record of a remote snapshot.
        public void PushSnapshot(uint serverTick, RealtimeEntitySnapshot record)
        {
            if (record != null)
            {
                Push(serverTick, RemoteMovementPresenter.ToMovementState(record));
            }
        }

        private void Push(uint serverTick, PlayerMovementState state)
        {
            if (NetworkEntityId == 0)
            {
                return;
            }

            var hadPose = movement.HasPose;
            if (movement.Push(serverTick, state) && !hadPose)
            {
                ApplyPresentedPose();
            }
        }

        // A player that stands where its newest state stands rests: it does no work and keeps its
        // pose until its next state, or until a collision chunk loaded or unloaded and it lands on
        // the ground there.
        private void Update()
        {
            if (movement.Advance(
                    Time.unscaledDeltaTime,
                    Time.deltaTime,
                    collisionStream != null ? collisionStream.Revision : 0))
            {
                ApplyPresentedPose();
            }
        }

        private void ConfigurePointerTarget(CharacterCollisionSettings characterCollision)
        {
            if (characterCollision == null)
            {
                TargetHeight = 0f;
                TargetRadius = 0f;
                return;
            }

            TargetHeight = characterCollision.Height;
            TargetRadius = characterCollision.Radius;
            var boundsTransform = transform.Find(PointerTargetName);
            if (boundsTransform == null)
            {
                boundsTransform = new GameObject(PointerTargetName).transform;
                boundsTransform.SetParent(transform, false);
            }

            var capsule = boundsTransform.GetComponent<CapsuleCollider>();
            if (capsule == null)
            {
                capsule = boundsTransform.gameObject.AddComponent<CapsuleCollider>();
            }

            capsule.isTrigger = true;
            capsule.direction = 1;
            capsule.radius = characterCollision.Radius;
            capsule.height = characterCollision.Height;
            capsule.center = new Vector3(0f, characterCollision.Height * 0.5f, 0f);
            capsule.enabled = !IsConcealed;
            pointerTarget = capsule;
        }

        private void ApplyPresentedPose()
        {
            transform.SetPositionAndRotation(movement.Position, movement.Rotation);
            if (movement.Discontinuities != presentedDiscontinuities)
            {
                // The pose jumped: the loose cloth is carried along rather than swung by it.
                presentedDiscontinuities = movement.Discontinuities;
                ClothChainSolver.NotifyDiscontinuity(gameObject);
            }
        }
    }
}
