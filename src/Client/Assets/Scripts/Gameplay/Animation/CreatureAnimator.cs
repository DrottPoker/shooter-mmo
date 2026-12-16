using Mmorpg.Client.Networking;
using Mmorpg.GameSimulation;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Plays a creature's own clips on its Animator, after CreatureLocomotion: Idle, Walk, and Run by
    // the speed it moves at in the world, Attack once whenever it attacks, and Death when it dies,
    // holding the last pose. As a corpse it lies in that last pose, or plays on a fall that began on
    // the living creature, so the corpse takes over without a jump.
    [DisallowMultipleComponent]
    public sealed class CreatureAnimator : MonoBehaviour
    {
        // A creature that moves faster than this between two frames was placed, not moved.
        private const float TeleportSpeed = 20f;
        private const float SmoothingSeconds = 0.12f;

        private static readonly int SpeedId = Animator.StringToHash(CreatureLocomotion.SpeedParameter);
        private static readonly int MovingId = Animator.StringToHash(CreatureLocomotion.MovingParameter);
        private static readonly int RateId = Animator.StringToHash(CreatureLocomotion.RateParameter);
        private static readonly int AttackId = Animator.StringToHash(CreatureLocomotion.AttackParameter);
        private static readonly int AttackVariantId = Animator.StringToHash(CreatureLocomotion.AttackVariantParameter);
        private static readonly int DeadId = Animator.StringToHash(CreatureLocomotion.DeadParameter);
        private static readonly int DeathStateId = Animator.StringToHash(CreatureLocomotion.DeathState);

        [SerializeField]
        private Animator animator;

        // The speeds the Walk and Run clips are made for, in meters per second at the model's own
        // size: those of the creature's art asset.
        [SerializeField, Min(0.1f)]
        private float walkSpeed = 1.4f;

        [SerializeField, Min(0.1f)]
        private float runSpeed = 4.5f;

        [SerializeField]
        private bool followGround;

        private NetworkMovementSession groundSession;
        private CollisionQueryBuffer groundQuery;
        private Vector3 sampledPosition;
        private Quaternion sampledRotation;
        private int sampledRevision;
        private bool hasGroundSample;
        private bool hasPreviousPosition;
        private Vector3 previousPosition;
        private float walkCycleSeconds;
        private float runCycleSeconds;
        private float deathLength;
        private float deathStartTime = -1f;
        private bool hasAttack;
        private bool hasAlternateAttack;
        private bool hasWalk;
        private bool playAlternateNext;

        public Animator Animator
        {
            get { return animator; }
        }

        public float WalkSpeed
        {
            get { return walkSpeed; }
        }

        public float RunSpeed
        {
            get { return runSpeed; }
        }

        public bool FollowsGround => followGround;

        // The smoothed ground speed the creature moves at, in meters per second.
        public float Speed { get; private set; }

        public bool IsDead { get; private set; }

        // How far into Death the creature is, in seconds; negative while it lives.
        public float SecondsIntoDeath
        {
            get { return IsDead && deathStartTime >= 0f ? Time.time - deathStartTime : -1f; }
        }

        private bool HasController
        {
            get { return animator != null && animator.runtimeAnimatorController != null; }
        }

        // Binds the Animator, as a prefab does in its own fields; for code that builds a creature.
        public void Bind(Animator target, float walk, float run, bool alignToGround = false)
        {
            animator = target;
            walkSpeed = walk;
            runSpeed = run;
            followGround = alignToGround;
            ReadClips();
        }

        // Only the visual child tilts. The actor pose and interaction bounds stay authoritative.
        public void BindGround(NetworkMovementSession session)
        {
            groundSession = followGround ? session : null;
            if (groundSession == null)
            {
                if (hasGroundSample)
                {
                    animator.transform.localRotation = Quaternion.identity;
                    hasGroundSample = false;
                }

                return;
            }

            hasGroundSample = false;
            AlignWithGround();
        }

        private void LateUpdate()
        {
            if (groundSession != null)
            {
                AlignWithGround();
            }
        }

        private void AlignWithGround()
        {
            var revision = groundSession.CollisionStream.Revision;
            transform.GetPositionAndRotation(out var position, out var rotation);
            if (hasGroundSample && sampledRevision == revision
                && sampledPosition == position && sampledRotation == rotation)
            {
                return;
            }

            sampledRevision = revision;
            sampledPosition = position;
            sampledRotation = rotation;
            hasGroundSample = true;
            AlignModel(groundSession.CollisionWorld, groundSession.Settings.CharacterCollision);
        }

        internal void AlignModel(ICollisionWorld world, CharacterCollisionSettings settings)
        {
            // A replicated rest position can lie a few millimeters below the terrain.
            const float maximumRise = 0.01f;
            var position = transform.position;
            groundQuery ??= new CollisionQueryBuffer();
            var found = KinematicCharacterMotor.TryFindWalkableGroundSurface(
                world, settings, new SimulationVector3(position.x, position.y, position.z),
                maximumRise, settings.GroundSnapDistance, groundQuery, out _, out var normal);
            var up = found ? new Vector3(normal.X, normal.Y, normal.Z) : Vector3.up;
            animator.transform.rotation = Quaternion.FromToRotation(Vector3.up, up) * transform.rotation;
        }

        private void Awake()
        {
            ReadClips();
        }

        private void OnEnable()
        {
            hasPreviousPosition = false;
            playAlternateNext = false;
            Speed = 0f;
        }

        private void ReadClips()
        {
            hasAttack = false;
            hasAlternateAttack = false;
            hasWalk = false;
            playAlternateNext = false;
            if (!HasController)
            {
                return;
            }

            foreach (var clip in animator.runtimeAnimatorController.animationClips)
            {
                switch (clip.name)
                {
                    case CreatureLocomotion.WalkClip:
                        hasWalk = true;
                        walkCycleSeconds = clip.length;
                        break;
                    case CreatureLocomotion.RunClip:
                        runCycleSeconds = clip.length;
                        break;
                    case CreatureLocomotion.AttackClip:
                        hasAttack = true;
                        break;
                    case CreatureLocomotion.AlternateAttackClip:
                        hasAlternateAttack = true;
                        break;
                    case CreatureLocomotion.DeathClip:
                        deathLength = clip.length;
                        break;
                }
            }
        }

        // The creature attacks: Attack plays once over whatever it does. A dead creature does not.
        public void PlayAttack()
        {
            if (HasController && hasAttack && !IsDead)
            {
                // One visual per server release. Select an endpoint, never a mix of the strikes.
                if (hasAlternateAttack)
                {
                    animator.SetFloat(AttackVariantId, playAlternateNext ? 1f : 0f);
                    playAlternateNext = !playAlternateNext;
                }

                animator.SetTrigger(AttackId);
            }
        }

        // The creature dies in view and falls, or lives again. Repeating the state changes nothing.
        public void ShowLifeState(bool dead)
        {
            if (dead == IsDead)
            {
                return;
            }

            IsDead = dead;
            playAlternateNext = false;
            deathStartTime = dead ? Time.time : -1f;
            if (!HasController)
            {
                return;
            }

            if (hasAttack)
            {
                animator.ResetTrigger(AttackId);
            }

            animator.SetBool(DeadId, dead);
            if (dead)
            {
                animator.CrossFadeInFixedTime(DeathStateId, CreatureLocomotion.DeathCrossfadeSeconds, 0);
            }
        }

        // The creature lies dead as a corpse: in Death that many seconds in, such as the rest of a
        // fall that began on the living creature, or in its last pose.
        public void LieDead(float secondsIntoDeath)
        {
            IsDead = true;
            Speed = 0f;
            if (!HasController)
            {
                return;
            }

            var normalized = deathLength > 0f && secondsIntoDeath >= 0f
                ? Mathf.Clamp01(secondsIntoDeath / deathLength)
                : 1f;
            deathStartTime = Time.time - normalized * deathLength;
            animator.SetBool(DeadId, true);
            animator.Play(DeathStateId, 0, normalized);
            // The pose is written at once, though no camera has seen the new corpse yet.
            var culling = animator.cullingMode;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Update(0f);
            animator.cullingMode = culling;
        }

        private void Update()
        {
            var position = transform.position;
            var deltaTime = Time.deltaTime;
            if (hasPreviousPosition && deltaTime > 0f && !IsDead)
            {
                var moved = position - previousPosition;
                moved.y = 0f;
                var measured = moved.magnitude / deltaTime;
                if (measured < TeleportSpeed)
                {
                    Speed = Mathf.Lerp(Speed, measured, 1f - Mathf.Exp(-deltaTime / SmoothingSeconds));
                }
            }

            previousPosition = position;
            hasPreviousPosition = true;
            if (!HasController)
            {
                return;
            }

            // The model may be larger than its asset, such as the Feral Alpha's wolf; the root keeps
            // the actor's own scale, so its interaction bounds stay in meters.
            var scale = animator.transform.lossyScale.y;
            float rate;
            if (!hasWalk)
            {
                // A single Run or Hop cycle, authored at full speed.
                rate = Mathf.Max(Speed / (runSpeed * (scale > 0f ? scale : 1f)), CreatureLocomotion.MinimumRate);
            }
            else
            {
                CreatureLocomotion.Evaluate(
                    Speed, scale, walkSpeed, runSpeed, walkCycleSeconds, runCycleSeconds, out var blend, out rate);
                animator.SetFloat(SpeedId, blend);
            }

            animator.SetBool(MovingId, !IsDead && Speed >= CreatureLocomotion.MovingSpeed);
            animator.SetFloat(RateId, rate);
            animator.SetBool(DeadId, IsDead);
        }
    }
}
