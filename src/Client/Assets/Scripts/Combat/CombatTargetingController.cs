using System;
using System.Collections.Generic;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Owns the character's selected target and combat's part of the world menu, whose options
    // come before world interaction's. A living Mob, or another player when the Shard allows
    // player versus player, offers Attack, which selects it and makes it the attack target, and
    // the character walks into weapon range. A combatant that cannot be attacked offers Select,
    // which only selects it and ends an attack on another. Tab selects the next hostile in front
    // of the camera and attacks it while the character attacks. Any other option except Examine,
    // such as Walk here, ends the attack and keeps the target; ClearTarget, which the interface's
    // Escape runs with nothing open, releases it. While the character is dead combat blocks the
    // whole menu, and the navigator stops on death and on respawn, so a path planned before death
    // never runs from the spawn. The decisions live in CombatTargetModel, CombatClickRules,
    // CombatTargetSelection, TabTargetCycle, and CombatApproachPlanner.
    [DisallowMultipleComponent]
    public sealed class CombatTargetingController : MonoBehaviour, IWorldMenuProvider, ICombatTargetSource
    {
        private const int AttackAction = 1;
        private const int SelectAction = 2;

        private readonly CombatTargetModel target = new CombatTargetModel();
        private readonly CombatTargetSelection selection = new CombatTargetSelection();
        private readonly CombatApproachPlanner approach = new CombatApproachPlanner();
        private readonly FriendWalkPlanner friendWalk = new FriendWalkPlanner();
        private readonly TabTargetCycle tabCycle = new TabTargetCycle();
        private readonly List<TabTargetCandidate> tabCandidates = new List<TabTargetCandidate>();
        private readonly CollisionQueryBuffer lineOfSightQuery = new CollisionQueryBuffer();
        private Func<Vector3, Vector3, bool> lineOfSight;
        private CombatClientController combatController;
        private IRealtimeSession realtimeSession;
        private IRealtimeMovementChannel realtimeMovement;
        private WorldActorClientController actorController;
        private InventoryClientController inventoryController;
        private CombatantViewLocator views;
        private WorldMenuController menu;
        private WorldInputFocus inputFocus;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private IRealtimePartyChannel party;
        private LocalPlayerController localPlayer;
        private IAbilityCastSource castSource;
        private int approachIntentId;
        private ulong notifiedTarget;
        private ulong notifiedAttackTarget;
        private bool subscribed;

        // Raised when the selected target, the attack target, or the latest rejection changes.
        public event Action Changed;

        // The selected target, which the target frame, the target ring, and the abilities use,
        // or 0 without one.
        public ulong TargetEntityId
        {
            get { return target.Selected; }
        }

        // The target the character attacks or is about to attack, or 0 without one.
        public ulong AttackTargetEntityId
        {
            get
            {
                return combatController != null
                    ? selection.EffectiveTarget(combatController.State.Owner)
                    : 0;
            }
        }

        public bool IsAttacking
        {
            get { return AttackTargetEntityId != 0; }
        }

        // The selected target while the character goes for it by itself, attacking it or walking
        // toward it as a friend, or 0. A walk or another order of the player ends that while the
        // target stays selected, so a waiting use of an ability follows this and not the target.
        public ulong PursuedTargetEntityId
        {
            get
            {
                var selected = TargetEntityId;
                return selected == AttackTargetEntityId || selected == friendWalk.FriendEntityId
                    ? selected
                    : 0;
            }
        }

        // The error of the newest attack or clear request the worker rejected, or null.
        public RealtimeError LastRejection
        {
            get { return selection.LastRejection; }
        }

        // Called by the composition root before the component is activated.
        public void Initialize(
            CombatClientController combat,
            IRealtimeSession session,
            IRealtimeMovementChannel movement,
            WorldActorClientController worldActors,
            InventoryClientController inventory,
            CombatantViewLocator combatantViews,
            WorldMenuController worldMenu,
            WorldInputFocus focus,
            TextCatalog uiTexts,
            IRealtimePartyChannel partyChannel = null)
        {
            party = partyChannel;
            combatController = combat;
            realtimeSession = session;
            realtimeMovement = movement;
            actorController = worldActors;
            inventoryController = inventory;
            views = combatantViews;
            menu = worldMenu;
            inputFocus = focus;
            texts = uiTexts;
        }

        // The character's abilities: a cast holds the approach and the walk toward a friend while
        // it runs or is about to start, and a hostile use without an answer ends with the attack;
        // null for none.
        public void SetCastSource(IAbilityCastSource source)
        {
            castSource = source;
        }

        // Whether the entity is hostile to the character by its kind: a Mob, or another player
        // outside the party while the Shard allows player versus player. The target ring and the target frame
        // color by it; whether it can be attacked now is CanAttack.
        public bool IsHostile(ulong entityId)
        {
            return entityId != 0 && CombatClickRules.IsHostile(KindOf(entityId), CanFightPlayer(entityId));
        }

        // Whether the entity can be attacked now, by the rule of the Attack option: a hostile kind
        // whose combat state the client holds and that lives, while the character lives. A Mob
        // that walks home is hostile but cannot be attacked, so it is no target for a hostile
        // ability, and AttackSelectedTarget does not attack it.
        public bool CanAttack(ulong entityId)
        {
            if (entityId == 0 || combatController == null)
            {
                return false;
            }

            var combat = combatController.State;
            combat.TryGetCombatant(entityId, out var state);
            return CombatClickRules.CanAttack(
                new CombatClickTarget(KindOf(entityId), entityId),
                combat.Owner,
                CanFightPlayer(entityId),
                state);
        }

        // Whether the character follows a path or waits for the plan of its newest request, so a
        // walk that is about to start counts as moving; false before the local player is known.
        public bool IsWalking
        {
            get
            {
                return localPlayer != null
                    && (localPlayer.IsFollowingPath
                        || localPlayer.LatestNavigationResult == NavigationResult.Planning);
            }
        }

        // Whether the entity is a friend, whom a friendly ability lands on: another living
        // character that cannot be attacked, as the worker's rule has it.
        public bool IsFriend(ulong entityId)
        {
            return entityId != 0
                && combatController != null
                && (views == null || entityId != views.ControlledEntityId)
                && KindOf(entityId) == CombatClickTargetKind.Player
                && !IsHostile(entityId)
                && combatController.State.TryGetCombatant(entityId, out var state)
                && state.LifeState == RealtimeCombatLifeState.Alive;
        }

        // Walks the character toward the friend until the ability bar's measure to the friend's
        // bounds is within the range, as the bar does for a friendly ability out of range, and
        // follows the friend as FriendWalkPlanner decides until EndFriendWalk. It neither selects,
        // attacks, nor changes the attack target. True when the walk started; false while the
        // character is dead, casts, or waits for an accepted cast to start, when the friend has
        // no view to walk to, and when no ground distance brings a friend above or below the
        // character into the range.
        public bool WalkTowardFriend(ulong entityId, float range)
        {
            if (localPlayer == null
                || !IsFriend(entityId)
                || CombatClickRules.IsDead(combatController.State.Owner)
                || HoldsWalk
                || views == null
                || !views.TryGetView(entityId, out var view)
                || !localPlayer.TryGetAuthoritativePosition(out var position))
            {
                return false;
            }

            var walkRange = FriendWalkPlanner.WalkRange(range, position, view.Position, view.Radius, view.Height);
            if (!walkRange.HasValue)
            {
                return false;
            }

            var intentId = localPlayer.Approach(view.Position, walkRange.Value);
            friendWalk.Started(entityId, range, view.Position, intentId, Time.unscaledTime);
            return true;
        }

        // Ends the walk toward a friend; stop halts it when it still runs as its own request,
        // while a move the player ordered since goes on.
        public void EndFriendWalk(bool stop)
        {
            if (localPlayer == null)
            {
                friendWalk.Reset();
                return;
            }

            var decision = friendWalk.End(localPlayer.NavigationIntentId, IsWalking);
            if (stop && decision.Action == CombatApproachAction.Stop)
            {
                localPlayer.StopMoving();
            }
        }

        public bool SelectPartyMember(ulong entityId)
        {
            if (party?.Member(entityId) == null || !IsFriend(entityId)
                || CombatClickRules.IsDead(combatController.State.Owner)
                || views == null || !views.TryGetView(entityId, out _))
            {
                return false;
            }

            SelectWithoutAttack(entityId);
            return true;
        }

        private bool CanFightPlayer(ulong entityId)
        {
            return realtimeSession != null
                && realtimeSession.ShardRules != null
                && realtimeSession.ShardRules.PlayerVersusPlayer
                && party?.Member(entityId) == null;
        }

        // A step would cancel a cast that runs or that the worker accepted and has not started.
        private bool HoldsWalk
        {
            get { return castSource != null && castSource.HoldsWalk; }
        }

        private void Awake()
        {
            lineOfSight = HasLineOfSight;
        }

        private void OnEnable()
        {
            if (combatController == null || subscribed)
            {
                return;
            }

            combatController.State.IntentCompleted += OnIntentCompleted;
            combatController.State.Died += OnDied;
            combatController.State.Respawned += OnRespawned;
            if (menu != null)
            {
                menu.AddProvider(this, WorldMenuOrder.Combat);
                menu.OptionExecuted += OnMenuOptionExecuted;
            }

            if (realtimeSession != null)
            {
                realtimeSession.SessionJoined += OnSessionJoined;
                realtimeSession.SessionEnded += OnSessionEnded;
            }

            subscribed = true;
        }

        private void OnDisable()
        {
            if (subscribed && combatController != null)
            {
                combatController.State.IntentCompleted -= OnIntentCompleted;
                combatController.State.Died -= OnDied;
                combatController.State.Respawned -= OnRespawned;
            }

            if (subscribed && menu != null)
            {
                menu.RemoveProvider(this);
                menu.OptionExecuted -= OnMenuOptionExecuted;
            }

            if (subscribed && realtimeSession != null)
            {
                realtimeSession.SessionJoined -= OnSessionJoined;
                realtimeSession.SessionEnded -= OnSessionEnded;
            }

            subscribed = false;
        }

        private void Update()
        {
            EnsureLocalPlayer();
            if (combatController == null)
            {
                return;
            }

            // A request dropped with its session never gets a result.
            if (selection.PendingOperationId != Guid.Empty
                && !combatController.State.IsIntentPending(selection.PendingOperationId))
            {
                selection.Reset();
            }

            if (localPlayer != null)
            {
                if (TabPressed())
                {
                    SelectNextHostile();
                }

                UpdateApproach();
                UpdateFriendWalk();
            }

            NotifyIfTargetChanged();
        }

        public void AddWorldMenuOptions(WorldMenuBuilder worldMenu)
        {
            if (combatController == null)
            {
                return;
            }

            var owner = combatController.State.Owner;
            if (CombatClickRules.IsDead(owner))
            {
                worldMenu.Block();
                return;
            }

            var candidates = worldMenu.Candidates;
            for (var index = 0; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                var style = candidate.Player != null ? WorldMenuTargetStyle.Player : WorldMenuTargetStyle.Mob;
                var attackable = AttackableTarget(candidate);
                if (attackable != 0)
                {
                    worldMenu.Add(WorldMenuOption.ForTarget(
                        this,
                        AttackAction,
                        index,
                        candidate,
                        texts.Get("ui/world/attack"),
                        candidate.DisplayName,
                        style,
                        entityId: attackable));
                    continue;
                }

                var selectable = SelectableTarget(candidate);
                if (selectable != 0)
                {
                    worldMenu.Add(WorldMenuOption.ForTarget(
                        this,
                        SelectAction,
                        index,
                        candidate,
                        texts.Get("ui/world/select"),
                        candidate.DisplayName,
                        style,
                        entityId: selectable));
                }
            }
        }

        // The menu may have stayed open, so the target and the character are checked again:
        // a target that died or left, or a character that died, never attacks or is selected.
        public bool ExecuteWorldMenuOption(WorldMenuOption option)
        {
            if (option.EntityId == 0 || combatController == null)
            {
                return false;
            }

            switch (option.Action)
            {
                case AttackAction when AttackableTarget(option.Candidate) == option.EntityId:
                    Attack(option.EntityId);
                    return true;
                case SelectAction when SelectableTarget(option.Candidate) == option.EntityId:
                    SelectWithoutAttack(option.EntityId);
                    return true;
                default:
                    return false;
            }
        }

        private ulong AttackableTarget(WorldPointerCandidate candidate)
        {
            return CombatClickRules.AttackableTarget(
                candidate,
                actorController != null ? actorController.State : null,
                combatController.State,
                CanFightPlayer(candidate.Player != null ? candidate.Player.NetworkEntityId : 0));
        }

        private ulong SelectableTarget(WorldPointerCandidate candidate)
        {
            return CombatClickRules.SelectableTarget(
                candidate,
                actorController != null ? actorController.State : null,
                combatController.State,
                CanFightPlayer(candidate.Player != null ? candidate.Player.NetworkEntityId : 0));
        }

        // Walking away, talking, or gathering ends the attack, or the character would turn back to
        // its target, and the walk toward a friend; a passive option, such as Examine, ends
        // neither. The target stays.
        private void OnMenuOptionExecuted(WorldMenuOption option)
        {
            if (ReferenceEquals(option.Provider, this) || option.IsPassive || combatController == null)
            {
                return;
            }

            EndAttack();
            EndFriendWalk(true);
            NotifyIfTargetChanged();
        }

        // True when the attack was sent or already runs on the target.
        private bool Attack(ulong targetEntityId)
        {
            target.Select(targetEntityId);

            // Attacking the current attack target again only walks into range again.
            if (targetEntityId == AttackTargetEntityId && selection.PendingOperationId == Guid.Empty)
            {
                approach.Reset();
                NotifyIfTargetChanged();
                return true;
            }

            if (!combatController.TryAttackTarget(targetEntityId, out var operationId, out var error))
            {
                // The attack stays where it was, so the one target does too; without an attack
                // the entity stays selected.
                var attacked = AttackTargetEntityId;
                if (attacked != 0)
                {
                    target.Select(attacked);
                }

                LogNotSent(error);
                NotifyIfTargetChanged();
                return false;
            }

            selection.BeginAttack(operationId, targetEntityId);
            NotifyIfTargetChanged();
            return true;
        }

        // Attacks the selected target, whose approach walks the character into weapon range, as
        // the ability bar does for an ability out of range. True when the attack was sent or
        // already runs on the target; false without a target that CanAttack allows, such as a
        // Mob that walks home, while the character is dead, or when the attack could not be sent.
        public bool AttackSelectedTarget()
        {
            var selected = TargetEntityId;
            if (combatController == null
                || selected == 0
                || !CanAttack(selected))
            {
                return false;
            }

            return Attack(selected);
        }

        // The one target is no longer the hostile, so an attack on another ends.
        private void SelectWithoutAttack(ulong targetEntityId)
        {
            target.Select(targetEntityId);
            EndAttack();
            NotifyIfTargetChanged();
        }

        // Releases the selected target and ends the attack. Sends ClearTarget only when there is
        // an attack target, a request to undo, or a hostile use that waits at the worker.
        public void ClearTarget()
        {
            if (combatController == null)
            {
                return;
            }

            target.Release();
            tabCycle.Reset();
            EndAttack();
            NotifyIfTargetChanged();
        }

        private void EndAttack()
        {
            var owner = combatController.State.Owner;
            if (AttackTargetEntityId == 0
                && selection.PendingOperationId == Guid.Empty
                && (owner == null || owner.TargetEntityId == 0)
                && (castSource == null || !castSource.HasUnansweredHostileUse))
            {
                return;
            }

            if (!combatController.TryClearTarget(out var operationId, out var error))
            {
                // The attack goes on, so its target stays the one target.
                var attacked = AttackTargetEntityId;
                if (attacked != 0)
                {
                    target.Select(attacked);
                }

                LogNotSent(error);
                return;
            }

            selection.BeginClear(operationId);
        }

        // Tab is a key of the World: it rests while the interface holds the keyboard, such as
        // while the player types, and while the character is dead.
        private bool TabPressed()
        {
            var input = localPlayer.PlayerInput;
            return input != null
                && input.TargetNextPressedThisFrame
                && (inputFocus == null || !inputFocus.IsKeyboardHeldByInterface)
                && !CombatClickRules.IsDead(combatController.State.Owner);
        }

        // Tab keeps what the character does: while it attacks it attacks the new target, and
        // otherwise it only selects it. Without a candidate nothing happens.
        private void SelectNextHostile()
        {
            CollectTabCandidates();
            var next = tabCycle.Next(tabCandidates, TargetEntityId);
            if (next == 0)
            {
                return;
            }

            if (IsAttacking)
            {
                Attack(next);
                return;
            }

            target.Select(next);
            NotifyIfTargetChanged();
        }

        private void CollectTabCandidates()
        {
            tabCandidates.Clear();
            var playerCamera = views != null ? views.PlayerCamera : null;
            if (playerCamera == null)
            {
                return;
            }

            var owner = combatController.State.Owner;
            var controlled = views.ControlledEntityId;
            var characterPosition = localPlayer.transform.position;
            var combatants = combatController.State.Combatants;
            for (var index = 0; index < combatants.Count; index++)
            {
                var state = combatants[index];
                var entityId = state.EntityId;
                if (entityId == 0 || entityId == controlled || !views.TryGetView(entityId, out var view))
                {
                    continue;
                }

                var center = view.Center;
                if (TabTargetRules.IsCandidate(
                        new CombatClickTarget(KindOf(entityId), entityId),
                        owner,
                        CanFightPlayer(entityId),
                        state,
                        characterPosition,
                        view.Position,
                        center,
                        playerCamera.WorldToViewportPoint(center),
                        lineOfSight))
                {
                    tabCandidates.Add(new TabTargetCandidate(
                        entityId,
                        Vector3.Distance(characterPosition, view.Position)));
                }
            }
        }

        private bool HasLineOfSight(Vector3 eye, Vector3 center)
        {
            var session = realtimeMovement != null ? realtimeMovement.MovementSession : null;
            return session != null
                && TabTargetRules.HasLineOfSight(session.CollisionWorld, lineOfSightQuery, eye, center);
        }

        // A combatant is a Mob when the world actors say so; a combatant that is no world actor
        // is a player.
        private CombatClickTargetKind KindOf(ulong entityId)
        {
            if (actorController != null && actorController.State.TryGet(entityId, out var actor))
            {
                return actor.Kind == RealtimeWorldActorKind.Mob
                    ? CombatClickTargetKind.Mob
                    : CombatClickTargetKind.Other;
            }

            return CombatClickTargetKind.Player;
        }

        private void UpdateApproach()
        {
            var owner = combatController.State.Owner;
            if (CombatClickRules.IsDead(owner)
                || !localPlayer.TryGetAuthoritativePosition(out var position))
            {
                return;
            }

            var attackTarget = AttackTargetEntityId;
            float? weaponRange = null;
            if (inventoryController != null
                && CombatLoadoutRules.TryGetWeaponRange(
                    inventoryController.State.Catalog,
                    inventoryController.State.FullSnapshot,
                    out var range))
            {
                weaponRange = range;
            }

            Vector3? targetPosition = null;
            if (views != null && views.TryGetView(attackTarget, out var view))
            {
                targetPosition = view.Position;
            }

            var ownsNavigation = approachIntentId != 0
                && localPlayer.NavigationIntentId == approachIntentId;
            var isMoving = localPlayer.IsFollowingPath
                || (ownsNavigation && localPlayer.LatestNavigationResult == NavigationResult.Planning);
            RealtimeCombatAttackStatus? status = null;
            if (owner != null && attackTarget != 0 && owner.TargetEntityId == attackTarget)
            {
                status = owner.AttackStatus;
            }

            var decision = approach.Update(new CombatApproachInput(
                attackTarget,
                weaponRange,
                position,
                targetPosition,
                isMoving,
                ownsNavigation,
                status,
                Time.unscaledTime,
                HoldsWalk));
            switch (decision.Action)
            {
                case CombatApproachAction.Approach:
                    approachIntentId = localPlayer.Approach(targetPosition.Value, decision.Range);
                    break;
                case CombatApproachAction.Stop:
                    localPlayer.StopMoving();
                    approachIntentId = 0;
                    break;
            }
        }

        private void UpdateFriendWalk()
        {
            if (friendWalk.FriendEntityId == 0
                || !localPlayer.TryGetAuthoritativePosition(out var position))
            {
                return;
            }

            Vector3? friendPosition = null;
            var friendRadius = 0f;
            var friendHeight = 0f;
            if (views != null && views.TryGetView(friendWalk.FriendEntityId, out var view))
            {
                friendPosition = view.Position;
                friendRadius = view.Radius;
                friendHeight = view.Height;
            }

            var decision = friendWalk.Update(new FriendWalkInput(
                localPlayer.NavigationIntentId,
                position,
                friendPosition,
                friendRadius,
                friendHeight,
                IsWalking,
                HoldsWalk,
                Time.unscaledTime));
            switch (decision.Action)
            {
                case CombatApproachAction.Approach:
                    friendWalk.Replanned(
                        friendPosition.Value,
                        localPlayer.Approach(friendPosition.Value, decision.Range),
                        Time.unscaledTime);
                    break;
                case CombatApproachAction.Stop:
                    localPlayer.StopMoving();
                    break;
            }
        }

        private void OnIntentCompleted(RealtimeCombatIntentResult result)
        {
            if (!selection.ApplyResult(result, combatController.State.Owner))
            {
                return;
            }

            if (!result.Succeeded && result.Error != null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The worker rejected the combat request: " + result.Error.Message);
            }

            // A rejection changes what the readers show even when no target changed.
            if (!NotifyIfTargetChanged())
            {
                Changed?.Invoke();
            }
        }

        // The worker cleared the target and halted the character; a path planned before
        // the death must not run after it.
        private void OnDied(RealtimeOwnerCombatState owner)
        {
            selection.Reset();
            target.Release();
            tabCycle.Reset();
            StopNavigation();
            if (!NotifyIfTargetChanged())
            {
                Changed?.Invoke();
            }
        }

        private void OnRespawned(RealtimeOwnerCombatState owner)
        {
            StopNavigation();
        }

        // A session that ends or starts again keeps no target of the one before.
        private void OnSessionJoined()
        {
            ResetSession();
        }

        private void OnSessionEnded(RealtimeClientError error)
        {
            ResetSession();
        }

        private void ResetSession()
        {
            friendWalk.Reset();
            selection.Reset();
            target.Reset();
            tabCycle.Reset();
            NotifyIfTargetChanged();
        }

        private void StopNavigation()
        {
            approach.Reset();
            friendWalk.Reset();
            approachIntentId = 0;
            if (localPlayer != null)
            {
                localPlayer.StopMoving();
            }
        }

        // The selected target follows the attack target and the combat state first, so every
        // reader sees both agree. Returns whether Changed was raised.
        private bool NotifyIfTargetChanged()
        {
            var attackTarget = AttackTargetEntityId;
            if (combatController != null)
            {
                target.Update(attackTarget, combatController.State);
            }

            var selected = TargetEntityId;
            if (selected == notifiedTarget && attackTarget == notifiedAttackTarget)
            {
                return false;
            }

            notifiedTarget = selected;
            notifiedAttackTarget = attackTarget;
            Changed?.Invoke();
            return true;
        }

        private void EnsureLocalPlayer()
        {
            var player = views != null ? views.LocalPlayer : null;
            if (player == localPlayer)
            {
                return;
            }

            localPlayer = player;
            approach.Reset();
            approachIntentId = 0;
        }

        private static void LogNotSent(string error)
        {
            ClientLog.Warning(ClientLogCategory.Client, "Combat request was not sent: " + error);
        }
    }
}
