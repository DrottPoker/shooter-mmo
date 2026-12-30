using System;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // The combat HUD of a joined World: the character's frame in the top left corner, the
    // selected target's frame at the top centre, the ability bar above the experience bar, the
    // action bar directly above it, the message line above both bars and the cast bar above
    // that, which shows while the character casts, the tooltips of both bars, and the pieces over
    // the world that it owns, the health bars over damaged players, the floating damage numbers,
    // and the death overlay. It reads the combat, ability, inventory, and stat states and never
    // decides range, damage, or death: a press of an ability slot always sends the ability, and
    // the worker answers it. The slots show the bars that the worker sent last, and are empty
    // until the first. Every ability slot takes an ability dragged from the Abilities window, and
    // while that window is open the slots can be dragged too, as SlotBarDragDrop describes. While
    // the character casts, the slot of the cast is marked and a press of any ability slot is not
    // sent but says why. A click on an ability slot while a part of a stack rides the pointer uses
    // nothing. The action bar is ActionBarHud's. Only the slots of the bars take the pointer. It
    // places the world pieces after the camera moved, so they stay on the heads they belong to.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(PresentationExecutionOrder.ScreenAnchoredInterface)]
    public sealed class CombatHud : MonoBehaviour
    {
        public const string PlayerFrameName = "PlayerFrame";
        public const string TargetFrameName = "TargetFrame";
        public const string DeathOverlayName = "CombatDeathOverlay";
        public const string HudCanvasName = "CombatHudCanvas";

        // The bottom of the ability bar, the bottom of the action bar directly above it, the
        // bottom of the message line above both, the bottom of the cast bar above that, and the
        // height at the bottom of the screen that the bars and the line keep for themselves. The
        // interaction panel stands above it. Chat and notices sit to its left.
        public const float BarBottom = ExperienceBar.ReservedBottom + 4f;
        public const float BarGap = 2f;
        public const float ActionBarBottom = BarBottom + HudSlotBarView.Height + BarGap;
        public const float MessageBottom = ActionBarBottom + HudSlotBarView.Height + 6f;
        public const float CastBarBottom = MessageBottom + HudMessageLine.Height + 4f;
        public const float ReservedBottom = CastBarBottom + CastBarView.Height + 6f;
        public const float MessageWidth = 640f;

        // How far the pieces between the experience bar and the top of a gained experience
        // label reach to each side of the screen's centre: the bars at their full width, the
        // message line, the cast bar, and that label. A window that stands beside this column
        // covers none of them, however far down it grows.
        public static float ColumnHalfWidth(UiTheme theme)
        {
            return Mathf.Max(
                HudSlotBarView.FullWidth(theme) * 0.5f,
                MessageWidth * 0.5f,
                CastBarView.Width * 0.5f,
                ExperienceBar.GainRightReach(theme));
        }

        // Between the top of the cast bar and the bottom of a slot's tooltip, so a refusal and a
        // cast stay readable while the pointer rests on a slot.
        public const float TooltipGap = 8f;

        private readonly AbilitySlotState[] slotStates = new AbilitySlotState[AbilityBar.SlotCount];
        private readonly AbilityDefinition[] slotAbilities = new AbilityDefinition[AbilityBar.SlotCount];
        private UiTheme theme;
        private CombatClientController combatController;
        private CombatTargetingController targetingController;
        private AbilityClientController abilityController;
        private ActionBarClientController actionBarController;
        private ClientAbilityCatalog abilityCatalog;
        private InventoryClientController inventoryController;
        private CharacterStatsClientState characterStats;
        private ProgressionClientState progression;
        private IClientSession clientSession;
        private IRealtimeMovementChannel realtimeMovement;
        private IRealtimeDiagnostics realtimeDiagnostics;
        private CombatantViewLocator views;
        private WorldInputFocus inputFocus;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private AbilityBar bar;
        private AbilityUseFlow useFlow;
        private Canvas hudCanvas;
        private UnitFrameView playerFrame;
        private UnitFrameView targetFrame;
        private HudSlotBarView barView;
        private HudSlotBarView actionBarView;
        private ActionBarHud actionBar;
        private HudMessageLine messageLine;
        private CastBarView castBar;
        private DeathOverlay deathOverlay;
        private WorldHealthBars healthBars;
        private FloatingDamageNumbers damageNumbers;
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
        public int BenchmarkEffects => damageNumbers?.CreatedEffects ?? 0;
        public void TrackFighter(ulong entity) => damageNumbers.TrackedSource = entity;
        public string VisibleHit => damageNumbers?.VisibleHit;
#endif
        private InventoryWindows inventoryWindows;
        private AbilityDragCoordinator abilityDrag;
        private SlotBarDragDrop<AbilityBar> barDragDrop;
        private Func<bool> pointerCapture;
        private HudSlotView hoveredSlot;
        private AbilityTooltip.Inputs shownTooltipInputs;
        private int shownLevel = int.MinValue;
        private int shownTargetLevel = int.MinValue;
        private ulong shownTargetEntityId;
        private string shownTargetName = string.Empty;
        private bool shownHasAmmunition;
        private int shownAmmunition = int.MinValue;
        private int shownRespawnSeconds = int.MinValue;
        private string respawnText = string.Empty;
        private Func<float> realtimeClock = DefaultClock;
        private bool subscribed;

        public bool IsPlayerFrameVisible
        {
            get { return playerFrame != null && playerFrame.IsVisible; }
        }

        public bool IsTargetFrameVisible
        {
            get { return targetFrame != null && targetFrame.IsVisible; }
        }

        public bool IsAbilityBarVisible
        {
            get { return barView != null && barView.gameObject.activeSelf; }
        }

        public bool IsActionBarVisible
        {
            get { return actionBarView != null && actionBarView.gameObject.activeSelf; }
        }

        public bool IsDeathOverlayVisible
        {
            get { return deathOverlay != null && deathOverlay.IsVisible; }
        }

        public bool IsCastBarVisible
        {
            get { return castBar != null && castBar.IsVisible; }
        }

        public string MessageText
        {
            get { return messageLine != null && messageLine.IsVisible ? messageLine.Text : string.Empty; }
        }

        internal Canvas HudCanvas
        {
            get { return hudCanvas; }
        }

        internal UnitFrameView PlayerFrame
        {
            get { return playerFrame; }
        }

        internal UnitFrameView TargetFrame
        {
            get { return targetFrame; }
        }

        internal HudSlotBarView Bar
        {
            get { return barView; }
        }

        internal HudSlotBarView ActionBarRow
        {
            get { return actionBarView; }
        }

        internal ActionBarHud ActionBarHud
        {
            get { return actionBar; }
        }

        internal HudMessageLine MessageLine
        {
            get { return messageLine; }
        }

        internal CastBarView CastBar
        {
            get { return castBar; }
        }

        // The top of the HUD's column above the bars, the cast bar's place, which a tooltip of a
        // slot or of the Abilities window keeps clear of.
        internal RectTransform TooltipFloor
        {
            get { return castBar != null ? castBar.Rect : null; }
        }

        internal AbilityBar Abilities
        {
            get { return bar; }
        }

        internal AbilitySlotState SlotState(int slotIndex)
        {
            return slotStates[slotIndex];
        }

        // The drag of an ability between the Abilities window and the ability bar, and of the
        // action bar's slots, which the window's rows start too, or null before the HUD is built.
        internal AbilityDragCoordinator AbilityDrag
        {
            get { return abilityDrag; }
        }

        internal SlotBarDragDrop<AbilityBar> BarDragDrop
        {
            get { return barDragDrop; }
        }

        // Whether the bar's slots can be dragged, which the Abilities window allows while it is
        // open, so a fight never rearranges the bar by accident.
        internal bool CanRearrangeBar
        {
            get { return barDragDrop != null && barDragDrop.CanRearrange; }
            set
            {
                if (barDragDrop != null)
                {
                    barDragDrop.CanRearrange = value;
                }
            }
        }

        // Derive initials from the localized name when the client lacks art.
        internal string InitialsOf(string abilityId)
        {
            return AbilityBarPresentation.Initials(abilityCatalog != null ? abilityCatalog.GetDisplayName(abilityId) : abilityId);
        }

        // The tooltip of an ability as a slot of the bar shows it, with the numbers for the
        // character's weapon and stats now.
        internal string AbilityTooltipText(AbilityDefinition ability)
        {
            return AbilityTooltip.Text(abilityCatalog, ability, TooltipInputs(), theme);
        }

        // The real seconds that the message line, the slots' flashes, and a waiting use count by;
        // a test hands in its own clock, since Edit Mode does not advance Time.
        internal void SetRealtimeClock(Func<float> clock)
        {
            realtimeClock = clock ?? DefaultClock;
        }

        private float Now
        {
            get { return realtimeClock(); }
        }

        private static float DefaultClock()
        {
            return Time.unscaledTime;
        }

        // Shows a text on the message line above the bars, such as why a drop changed nothing.
        internal void ShowMessage(string message)
        {
            if (messageLine != null)
            {
                messageLine.Show(message, Now);
            }
        }

        // Called by the composition root before the component is activated.
        public void Initialize(
            UiTheme uiTheme,
            CombatClientController combat,
            CombatTargetingController targeting,
            AbilityClientController abilities,
            ClientAbilityCatalog catalog,
            InventoryClientController inventory,
            CharacterStatsClientState stats,
            ProgressionClientState progressionState,
            IClientSession session,
            IRealtimeMovementChannel movement,
            IRealtimeDiagnostics diagnostics,
            CombatantViewLocator combatantViews,
            WorldInputFocus focus,
            InventoryWindows windows,
            TextCatalog uiTexts,
            ActionBarClientController actionBarState = null)
        {
            theme = uiTheme != null ? uiTheme : throw new ArgumentNullException(nameof(uiTheme));
            texts = uiTexts ?? throw new ArgumentNullException(nameof(uiTexts));
            combatController = combat;
            targetingController = targeting;
            abilityController = abilities;
            actionBarController = actionBarState;
            abilityCatalog = catalog;
            inventoryController = inventory;
            characterStats = stats;
            progression = progressionState;
            clientSession = session;
            realtimeMovement = movement;
            realtimeDiagnostics = diagnostics;
            views = combatantViews;
            inputFocus = focus;
            inventoryWindows = windows;
        }

        private void Start()
        {
            Begin();
        }

        // Start builds the HUD and follows the states; a test that runs it by hand calls it itself.
        internal void Begin()
        {
            Build();
            if (combatController != null)
            {
                combatController.State.Changed += OnCombatStateChanged;
                combatController.State.EventsReceived += OnEventsReceived;
                combatController.State.IntentCompleted += OnIntentCompleted;
            }

            if (abilityController != null)
            {
                abilityController.AbilityCompleted += OnAbilityCompleted;
                abilityController.BarChanged += OnBarChanged;
                abilityController.BarChangeCompleted += OnBarChangeCompleted;
                abilityController.CastCancelled += OnCastCancelled;
            }

            if (inventoryController != null)
            {
                inventoryController.UseCompleted += OnUseCompleted;
            }

            subscribed = true;
            OnCombatStateChanged();
            LateUpdate();
        }

        private void OnDestroy()
        {
            barDragDrop?.Dispose();
            actionBar?.Dispose();
            if (abilityDrag != null)
            {
                abilityDrag.DragStarted -= OnAbilityDragStarted;
            }

            if (inputFocus != null && pointerCapture != null)
            {
                inputFocus.RemoveCapture(pointerCapture);
                pointerCapture = null;
            }

            if (!subscribed)
            {
                return;
            }

            if (combatController != null)
            {
                combatController.State.Changed -= OnCombatStateChanged;
                combatController.State.EventsReceived -= OnEventsReceived;
                combatController.State.IntentCompleted -= OnIntentCompleted;
            }

            if (abilityController != null)
            {
                abilityController.AbilityCompleted -= OnAbilityCompleted;
                abilityController.BarChanged -= OnBarChanged;
                abilityController.BarChangeCompleted -= OnBarChangeCompleted;
                abilityController.CastCancelled -= OnCastCancelled;
            }

            if (inventoryController != null)
            {
                inventoryController.UseCompleted -= OnUseCompleted;
            }

            subscribed = false;
        }

        // The keys 1 to 9 and 0, and Shift with them, are keys of the World: they rest while the
        // interface holds the keyboard, such as while the player types, and while the character
        // is dead. An open window does not hold the keyboard. With Shift held a digit is only the
        // action bar's, as LocalPlayerInput reads them.
        private void Update()
        {
            var player = views != null ? views.LocalPlayer : null;
            var input = player != null ? player.PlayerInput : null;
            if (input == null || !IsJoined(out _) || (inputFocus != null && inputFocus.IsKeyboardHeldByInterface))
            {
                return;
            }

            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                if (input.AbilitySlotPressedThisFrame(index))
                {
                    PressSlot(index);
                }

                if (input.ActionSlotPressedThisFrame(index))
                {
                    actionBar?.Press(index);
                }
            }
        }

        private void LateUpdate()
        {
            if (playerFrame == null)
            {
                return;
            }

            if (!IsJoined(out var owner))
            {
                HideAll();
                return;
            }

            SetActive(barView.gameObject, true);
            SetActive(actionBarView.gameObject, true);
            var now = Now;
            var clock = ServerClock();
            UpdatePlayerFrame(owner, clock);
            UpdateTargetFrame(clock);
            deathOverlay.Update(owner, clock);
            healthBars.Update(owner, combatController.State, views, clock);
            damageNumbers.Update(views, now);
            UpdateBar(owner, clock, now);
            actionBar.Update(clock, abilityController);
            UpdateCast(clock, now);
            messageLine.Update(now);
            UpdateTooltip();
        }

        private bool IsCasting()
        {
            return abilityController != null && abilityController.IsCasting;
        }

        private CombatServerClock ServerClock()
        {
            return CombatServerClock.FromDiagnostics(
                realtimeDiagnostics,
                realtimeMovement != null ? realtimeMovement.MovementSession : null);
        }

        private bool IsJoined(out RealtimeOwnerCombatState owner)
        {
            owner = combatController != null ? combatController.State.Owner : null;
            return owner != null && views != null && views.LocalPlayer != null;
        }

        // A press uses the slot's ability on the target it lands on, as AbilityUseFlow decides: a
        // target that can be attacked and is out of the ability's range is attacked first, which
        // walks the character in, a friend out of a friendly ability's range is walked to, and the
        // ability waits until it is in range and standing still. The slot is evaluated again for
        // the target of this moment, as the bar does each frame, so a target that changed earlier
        // in the frame is the one the press decides on. While the character casts, a press sends
        // nothing and says so, as AbilityUseFlow describes.
        internal void PressSlot(int slotIndex)
        {
            if (bar == null || useFlow == null || !IsJoined(out var owner) || CombatClickRules.IsDead(owner))
            {
                return;
            }

            var ability = slotAbilities[slotIndex];
            if (ability == null)
            {
                return;
            }

            var clock = ServerClock();
            var context = SlotContext(owner, clock);
            var state = EvaluateSlot(slotIndex, context, clock);
            useFlow.Press(
                slotIndex,
                ability,
                state.Status,
                context.TargetEntityId,
                context.TargetIsHostile,
                context.TargetIsFriend,
                Now);
        }

        private bool AttackSelectedTarget()
        {
            return targetingController != null && targetingController.AttackSelectedTarget();
        }

        private bool WalkTowardFriend(ulong friend, float range)
        {
            return targetingController != null && targetingController.WalkTowardFriend(friend, range);
        }

        private void EndFriendWalk(bool stop)
        {
            if (targetingController != null)
            {
                targetingController.EndFriendWalk(stop);
            }
        }

        // Sends the ability on the entity the flow names, 0 for the character itself.
        private bool TrySend(string abilityId, ulong targetEntityId)
        {
            if (abilityController == null)
            {
                return false;
            }

            if (!abilityController.TryUseAbility(abilityId, targetEntityId, out _, out var error))
            {
                ClientLog.Warning(ClientLogCategory.Client, "The ability was not sent: " + error);
                return false;
            }

            return true;
        }

        private void UpdatePlayerFrame(RealtimeOwnerCombatState owner, CombatServerClock clock)
        {
            playerFrame.SetVisible(true);
            var character = clientSession != null ? clientSession.SelectedCharacter : null;
            playerFrame.SetName(character != null ? character.name : string.Empty);
            var level = progression != null ? progression.Level : character != null ? character.level : 0;
            if (level != shownLevel)
            {
                shownLevel = level;
                playerFrame.SetLevel(level > 0 ? level.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);
            }

            playerFrame.SetHealth(owner.Health, owner.MaximumHealth);
            playerFrame.SetMana(owner.Mana, owner.MaximumMana, texts);
            if (CombatClickRules.IsDead(owner))
            {
                playerFrame.SetStatus(
                    CombatHudPresentation.AttackStatusLabel(RealtimeCombatAttackStatus.Dead, texts),
                    RespawnText(owner, clock));
            }
            else
            {
                shownRespawnSeconds = int.MinValue;
                playerFrame.SetStatus(
                    CombatHudPresentation.AttackStatusLabel(owner.AttackStatus, texts),
                    owner.InCombat ? texts.Get("ui/combat/in-combat") : string.Empty);
            }

            var hasAmmunition = owner.AmmunitionItemInstanceId != Guid.Empty;
            if (hasAmmunition != shownHasAmmunition || owner.AmmunitionQuantity != shownAmmunition)
            {
                shownHasAmmunition = hasAmmunition;
                shownAmmunition = owner.AmmunitionQuantity;
                playerFrame.SetArrows(CombatHudPresentation.ArrowCountText(hasAmmunition, owner.AmmunitionQuantity, texts));
            }
        }

        // The countdown's text changes only with the whole second it shows.
        private string RespawnText(RealtimeOwnerCombatState owner, CombatServerClock clock)
        {
            var seconds = clock.IsKnown
                ? Mathf.CeilToInt(Mathf.Max(0f, clock.SecondsUntil(owner.RespawnTick)))
                : -1;
            if (seconds != shownRespawnSeconds)
            {
                shownRespawnSeconds = seconds;
                respawnText = CombatHudPresentation.RespawnCountdownText(clock.IsKnown, clock.SecondsUntil(owner.RespawnTick), texts);
            }

            return respawnText;
        }

        // The frame shows the selected target, whether the character attacks it or not, with the
        // target's own state. A regenerating target's health rises every frame by the clock
        // without a new state, so the frame compares what it shows each frame.
        private void UpdateTargetFrame(CombatServerClock clock)
        {
            var targetId = targetingController != null ? targetingController.TargetEntityId : 0;
            if (targetId == 0 || !combatController.State.TryGetCombatant(targetId, out var state))
            {
                targetFrame.SetVisible(false);
                return;
            }

            if (targetId != shownTargetEntityId)
            {
                shownTargetEntityId = targetId;
                shownTargetName = string.Empty;
                shownTargetLevel = int.MinValue;
            }

            if (views.TryGetView(targetId, out var view) && view.DisplayName.Length > 0)
            {
                shownTargetName = view.DisplayName;
            }

            targetFrame.SetVisible(true);
            targetFrame.SetName(shownTargetName.Length > 0 ? shownTargetName : texts.Get("ui/combat/target"));
            var level = views.TryGetMob(targetId, out var mob) ? mob.Level : 0;
            if (level != shownTargetLevel)
            {
                shownTargetLevel = level;
                targetFrame.SetLevel(level > 0 ? ExperienceBarPresentation.LevelText(texts, level) : string.Empty);
            }

            targetFrame.SetHealth(combatController.State.HealthAt(state, clock), state.MaximumHealth);
            targetFrame.SetStatus(TargetDetail(state), null);
            targetFrame.SetEdge(CombatHudPresentation.Opaque(
                targetingController.IsHostile(targetId) ? theme.TargetHostileColor : theme.TargetFriendlyColor));
        }

        private string TargetDetail(RealtimeCombatantState state)
        {
            switch (state.LifeState)
            {
                case RealtimeCombatLifeState.Evading:
                    return texts.Get("ui/combat/returning-home");
                case RealtimeCombatLifeState.Dead:
                    return CombatHudPresentation.AttackStatusLabel(RealtimeCombatAttackStatus.Dead, texts);
                default:
                    return state.InCombat ? texts.Get("ui/combat/in-combat") : string.Empty;
            }
        }

        // The slots' states for the selected target, and the waiting use, which counts a walk that
        // is still being planned as moving, so it never comes due before the walk starts.
        private void UpdateBar(RealtimeOwnerCombatState owner, CombatServerClock clock, float now)
        {
            var context = SlotContext(owner, clock);
            for (var index = 0; index < slotStates.Length; index++)
            {
                slotStates[index] = EvaluateSlot(index, context, clock);
                barView[index].ApplyState(slotStates[index]);
                barView[index].UpdateFlash(now);
            }

            var queuedSlot = useFlow.QueuedSlotIndex;
            useFlow.Update(
                targetingController != null ? targetingController.PursuedTargetEntityId : 0,
                context.TargetIsFriend,
                context.IsDead,
                targetingController != null && targetingController.IsWalking,
                queuedSlot >= 0 ? slotStates[queuedSlot].Status : AbilitySlotStatus.Empty,
                now);
        }

        // What every slot is evaluated against now: the character, its weapon, the global
        // cooldown, and the selected target. A target counts as hostile for a hostile ability
        // only while it can be attacked, by the rule of the Attack option, so a Mob that walks
        // home is the wrong target.
        private AbilitySlotContext SlotContext(RealtimeOwnerCombatState owner, CombatServerClock clock)
        {
            var hasWeapon = TryGetWeapon(out var weapon);
            var target = targetingController != null ? targetingController.TargetEntityId : 0;
            var abilityState = abilityController != null ? abilityController.State : null;
            return new AbilitySlotContext(
                CombatClickRules.IsDead(owner),
                owner.Mana,
                hasWeapon,
                weapon,
                AbilityClientController.GlobalCooldownSecondsLeft(abilityState, clock),
                abilityController != null ? abilityController.GlobalCooldownLength(clock.TickRateHz) : 0f,
                target,
                target != 0 && targetingController.CanAttack(target),
                TargetDistance(target),
                target != 0 && targetingController.IsFriend(target));
        }

        private AbilitySlotState EvaluateSlot(int slotIndex, in AbilitySlotContext context, CombatServerClock clock)
        {
            var ability = slotAbilities[slotIndex];
            var abilityState = abilityController != null ? abilityController.State : null;
            var cooldown = ability != null
                ? AbilityClientController.CooldownSecondsLeft(abilityState, clock, ability.Id)
                : 0f;
            var knownNotAvailable = ability != null
                && abilityController != null
                && abilityController.IsKnownNotAvailable(ability.Id);
            return AbilitySlotRules.Evaluate(ability, context, cooldown, knownNotAvailable);
        }

        // The character's cast, every frame of a joined World: the slots of the cast ability are
        // marked, and the cast bar follows it.
        internal void UpdateCast(CombatServerClock clock, float now)
        {
            if (barView == null)
            {
                return;
            }

            var castAbilityId = abilityController != null && abilityController.IsCasting ? abilityController.Cast.AbilityId : null;
            for (var index = 0; index < slotAbilities.Length; index++)
            {
                var ability = slotAbilities[index];
                barView[index].SetCastMarked(
                    castAbilityId != null && ability != null && string.Equals(ability.Id, castAbilityId, StringComparison.Ordinal));
            }

            UpdateCastBar(clock, now);
        }

        // The cast bar follows the character's cast by the server clock; without one it hides,
        // after the flash of a cancel.
        private void UpdateCastBar(CombatServerClock clock, float now)
        {
            if (abilityController == null || !abilityController.IsCasting)
            {
                castBar.Update(now);
                return;
            }

            var cast = abilityController.Cast;
            castBar.ShowCast(AbilityName(cast.AbilityId), cast.Progress(clock), cast.SecondsLeft(clock));
        }

        private string AbilityName(string abilityId)
        {
            return abilityCatalog != null ? abilityCatalog.GetDisplayName(abilityId) : abilityId;
        }

        // A cancelled cast flashes the cast bar and says so on the line.
        private void OnCastCancelled(AbilityCast cast)
        {
            if (castBar == null)
            {
                return;
            }

            var now = Now;
            castBar.ShowCancelled(AbilityName(cast.AbilityId), now);
            messageLine.Show(texts.Get("ui/abilities/cast-cancelled"), now);
        }

        private bool TryGetWeapon(out MainHandWeapon weapon)
        {
            weapon = default(MainHandWeapon);
            return inventoryController != null
                && CombatLoadoutRules.TryGetMainHandWeapon(
                    inventoryController.State.Catalog,
                    inventoryController.State.FullSnapshot,
                    out weapon);
        }

        // From the character's authoritative position, which the worker measures from, to the
        // target's presented bounds; negative when either is unknown.
        private float TargetDistance(ulong target)
        {
            var player = views.LocalPlayer;
            if (target == 0
                || player == null
                || !views.TryGetView(target, out var view)
                || !player.TryGetAuthoritativePosition(out var position))
            {
                return -1f;
            }

            return AbilityTargetDistance.To(position, view.Position, view.Radius, view.Height);
        }

        // The tooltip of a slot is the inventory's tooltip view, which every slot of the interface
        // shares, in the Tooltips layer over every window it could cover.
        private InventoryTooltipView Tooltip
        {
            get { return inventoryWindows != null ? inventoryWindows.Tooltip : null; }
        }

        private void UpdateTooltip()
        {
            var tooltip = Tooltip;
            if (hoveredSlot == null || tooltip == null || !tooltip.IsShownBy(hoveredSlot))
            {
                return;
            }

            var inputs = TooltipInputs();
            if (!inputs.Equals(shownTooltipInputs))
            {
                shownTooltipInputs = inputs;
                tooltip.Replace(hoveredSlot, TooltipText(hoveredSlot.SlotIndex, inputs));
            }

            // The bar can move with the canvas size while the tooltip shows.
            tooltip.PlaceAbove(hoveredSlot, hoveredSlot.Rect, TooltipFloor, TooltipGap);
        }

        private AbilityTooltip.Inputs TooltipInputs()
        {
            var hasWeapon = TryGetWeapon(out var weapon);
            return new AbilityTooltip.Inputs(hasWeapon, weapon, characterStats != null ? characterStats.CharacterStats : null);
        }

        private string TooltipText(int slotIndex, in AbilityTooltip.Inputs inputs)
        {
            return AbilityTooltip.Text(abilityCatalog, slotAbilities[slotIndex], inputs, theme);
        }

        // A click while a part of a stack rides the pointer is meant for the part, which an
        // ability slot does not take, so it uses nothing.
        private void OnSlotClicked(int slotIndex)
        {
            var itemDrag = inventoryWindows != null ? inventoryWindows.DragCoordinator : null;
            if (itemDrag != null && itemDrag.IsCarrying)
            {
                return;
            }

            PressSlot(slotIndex);
        }

        // A dragged ability shows no tooltip; the drop highlights are the feedback.
        private void OnSlotHoverStarted(HudSlotView slot)
        {
            var tooltip = Tooltip;
            if (tooltip == null || slotAbilities[slot.SlotIndex] == null || (abilityDrag != null && abilityDrag.IsDragging))
            {
                return;
            }

            hoveredSlot = slot;
            shownTooltipInputs = TooltipInputs();
            tooltip.ShowAbove(slot, TooltipText(slot.SlotIndex, shownTooltipInputs), slot.Rect, TooltipFloor, TooltipGap);
        }

        private void OnSlotHoverEnded(HudSlotView slot)
        {
            var tooltip = Tooltip;
            if (tooltip != null)
            {
                tooltip.Hide(slot);
            }

            if (hoveredSlot == slot)
            {
                hoveredSlot = null;
            }
        }

        // No tooltip stays up while an ability or a slot is dragged, whichever slot or window
        // showed it.
        private void OnAbilityDragStarted(AbilityDragPayload payload)
        {
            var tooltip = Tooltip;
            if (tooltip != null)
            {
                tooltip.Hide(null);
            }

            hoveredSlot = null;
            actionBar?.OnDragStarted();
        }

        private void OnCombatStateChanged()
        {
            healthBars?.OnCombatStateChanged(combatController != null ? combatController.State : null);
        }

        private void OnEventsReceived(RealtimeCombatEventBatch batch)
        {
            damageNumbers?.OnEventsReceived(batch, views);
        }

        // An attack or a release of the target that the worker refused says why on the line.
        private void OnIntentCompleted(RealtimeCombatIntentResult result)
        {
            if (result.Succeeded || result.Error == null || messageLine == null)
            {
                return;
            }

            messageLine.Show(HudMessageLine.TextFor(texts, result.Error.Code, result.Error.Message, null), Now);
        }

        // A used ability flashes its slots; a refused one says why on the line.
        private void OnAbilityCompleted(RealtimeAbilityIntentResult result)
        {
            if (barView == null || result == null)
            {
                return;
            }

            var now = Now;
            if (result.Succeeded)
            {
                for (var index = 0; index < slotAbilities.Length; index++)
                {
                    if (slotAbilities[index] != null
                        && string.Equals(slotAbilities[index].Id, result.AbilityId, StringComparison.Ordinal))
                    {
                        barView[index].Flash(now);
                    }
                }

                return;
            }

            // The player pressed or ordered something else, so there is nothing to say.
            if (string.Equals(result.Error?.Code, RealtimeAbilityErrorCodes.Replaced, StringComparison.Ordinal))
            {
                return;
            }

            AbilityDefinition ability = null;
            abilityCatalog?.TryGetDefinition(result.AbilityId, out ability);
            messageLine.Show(
                HudMessageLine.TextFor(texts, result.Error?.Code, result.Error?.Message, ability),
                now);
        }

        // A use of an item, such as a potion, that the worker refused says why on the line.
        private void OnUseCompleted(RealtimeItemOperationResult result)
        {
            if (result == null || result.Succeeded || messageLine == null)
            {
                return;
            }

            messageLine.Show(HudMessageLine.TextFor(texts, result.Error?.Code, result.Error?.Message, null), Now);
        }

        // A bar change that the worker refused says why on the line; the bar stays as the worker
        // stored it.
        private void OnBarChangeCompleted(RealtimeAbilityBarIntentResult result)
        {
            if (result == null || result.Succeeded || messageLine == null)
            {
                return;
            }

            messageLine.Show(HudMessageLine.TextFor(texts, result.Error?.Code, result.Error?.Message, null), Now);
        }

        private void HideAll()
        {
            playerFrame.SetVisible(false);
            targetFrame.SetVisible(false);
            SetActive(barView.gameObject, false);
            SetActive(actionBarView.gameObject, false);
            actionBar.Hide();
            deathOverlay.Hide();
            messageLine.Hide();
            castBar.Hide();
            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                barView[index].SetCastMarked(false);
            }

            healthBars.Hide();
            damageNumbers.Hide();
            useFlow.Clear();
            var tooltip = Tooltip;
            if (hoveredSlot != null && tooltip != null)
            {
                tooltip.Hide(hoveredSlot);
            }

            hoveredSlot = null;
        }

        private void Build()
        {
            if (playerFrame != null)
            {
                return;
            }

            // Only the slots of the bars take the pointer, so a click on one never reaches the World;
            // the frames, the message line, and the world pieces take none. The death overlay
            // sorts above every window and dialog on a nested canvas of its own.
            hudCanvas = UiCanvas.Create(transform, HudCanvasName, UiLayer.Hud, true);
            var worldLayer = UiFactory.Create("CombatWorldLayer", hudCanvas.transform);
            UiFactory.Fill(worldLayer);
            healthBars = new WorldHealthBars(worldLayer);
            damageNumbers = new FloatingDamageNumbers(worldLayer, texts);
            playerFrame = UnitFrameView.CreatePlayer(theme, hudCanvas.transform, PlayerFrameName);
            targetFrame = UnitFrameView.CreateTarget(theme, hudCanvas.transform, TargetFrameName);
            messageLine = HudMessageLine.Create(theme, hudCanvas.transform, MessageBottom, MessageWidth);
            castBar = CastBarView.Create(theme, hudCanvas.transform, CastBarBottom);
            deathOverlay = DeathOverlay.Create(hudCanvas.transform, DeathOverlayName, texts, theme.Panels);

            barView = HudSlotBarView.Create(theme, hudCanvas.transform, BarBottom, HudSlotBarView.AbilityBarName, "AbilitySlot", AbilityBar.KeyLabel);
            actionBarView = HudSlotBarView.Create(theme, hudCanvas.transform, ActionBarBottom, HudSlotBarView.ActionBarName, "ActionSlot", Mmorpg.Client.Combat.ActionBar.KeyLabel);
            useFlow = new AbilityUseFlow(AttackSelectedTarget, TrySend, ShowMessage, texts, IsCasting, WalkTowardFriend, EndFriendWalk);
            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                var slot = barView[index];
                slot.Clicked += OnSlotClicked;
                slot.HoverStarted += OnSlotHoverStarted;
                slot.HoverEnded += OnSlotHoverEnded;
            }

            // A dragged ability draws over every window, on the canvas of the inventory's tooltip.
            abilityDrag = gameObject.AddComponent<AbilityDragCoordinator>();
            abilityDrag.Configure(theme, DragRoot);
            abilityDrag.DragStarted += OnAbilityDragStarted;
            barDragDrop = new SlotBarDragDrop<AbilityBar>(
                barView,
                abilityDrag,
                SlotBarKind.Ability,
                () => abilityController != null ? abilityController.Bar : null,
                TryStoreBar,
                () => abilityController != null && abilityController.IsBarChangePending,
                RealtimeAbilityBarErrorCodes.Busy,
                RealtimeAbilityBarErrorCodes.Unavailable,
                texts,
                DescribeSlot,
                ShowMessage);
            actionBar = new ActionBarHud(
                actionBarView,
                actionBarController,
                inventoryController,
                new ClientConsumables(abilityCatalog, abilityController, realtimeDiagnostics, realtimeMovement),
                inventoryWindows,
                abilityDrag,
                texts,
                ShowMessage,
                () => TooltipFloor,
                CannotAct);
            if (inputFocus != null)
            {
                pointerCapture = () => abilityDrag != null && abilityDrag.CapturesPointer;
                inputFocus.AddCapture(pointerCapture);
            }

            // The inventory windows show no tooltip while an ability is dragged, and their slots
            // take no click while the drag holds the pointer.
            if (inventoryWindows != null)
            {
                inventoryWindows.WatchOtherDrag(
                    () => abilityDrag != null && abilityDrag.IsDragging,
                    () => abilityDrag != null && abilityDrag.CapturesPointer);
            }

            FillSlots(true);
            HideAll();
        }

        // Shows the bar that the worker sent last in the slots. An ability that the client's
        // catalog lacks leaves its slot empty. A use that waits for its slot is dropped when the
        // slot's ability changed, and the tooltip follows the slot it shows. Only the slots whose
        // ability changed are drawn again, unless every slot is asked for.
        private void FillSlots(bool everySlot)
        {
            bar = abilityController != null ? abilityController.Bar : new AbilityBar();
            for (var index = 0; index < AbilityBar.SlotCount; index++)
            {
                AbilityDefinition ability = null;
                if (bar[index] != null && abilityCatalog != null)
                {
                    abilityCatalog.TryGetDefinition(bar[index], out ability);
                }

                if (!everySlot && ability == slotAbilities[index])
                {
                    continue;
                }

                slotAbilities[index] = ability;
                var icon = theme.AbilityIcon(ability?.Id);
                barView[index].SetAbility(
                    ability != null && icon == null ? InitialsOf(ability.Id) : null,
                    ability != null ? AbilityBarPresentation.StyleColor(ability.CombatStyle) : default(Color),
                    icon);
                if (useFlow.QueuedSlotIndex == index)
                {
                    useFlow.Clear();
                }

                if (hoveredSlot != null && hoveredSlot.SlotIndex == index)
                {
                    RefreshHoveredTooltip();
                }
            }
        }

        private bool TryStoreBar(AbilityBar changed, out string error)
        {
            if (abilityController == null)
            {
                error = "The ability bar requires an active simulation connection.";
                return false;
            }

            return abilityController.TrySetBar(changed, out _, out error);
        }

        // The ability a slot shows, for the tile its drag carries.
        private bool DescribeSlot(int slotIndex, out string id, out string initials, out Color color, out Sprite icon)
        {
            var ability = slotAbilities[slotIndex];
            id = ability != null ? ability.Id : null;
            initials = barView[slotIndex].Initials;
            color = ability != null ? AbilityBarPresentation.StyleColor(ability.CombatStyle) : default(Color);
            icon = barView[slotIndex].IconSprite;
            return ability != null;
        }

        // Outside a joined World or while the character is dead, no slot is used.
        private bool CannotAct()
        {
            return !IsJoined(out var owner) || CombatClickRules.IsDead(owner);
        }

        private RectTransform DragRoot()
        {
            var overlay = inventoryWindows != null ? inventoryWindows.OverlayRoot : null;
            return overlay != null ? overlay : (RectTransform)hudCanvas.transform;
        }

        private void RefreshHoveredTooltip()
        {
            var slot = hoveredSlot;
            var tooltip = Tooltip;
            if (tooltip == null)
            {
                return;
            }

            if (slotAbilities[slot.SlotIndex] == null)
            {
                tooltip.Hide(slot);
                hoveredSlot = null;
                return;
            }

            shownTooltipInputs = TooltipInputs();
            tooltip.ShowAbove(slot, TooltipText(slot.SlotIndex, shownTooltipInputs), slot.Rect, TooltipFloor, TooltipGap);
        }

        private void OnBarChanged()
        {
            if (barView != null)
            {
                FillSlots(false);
            }

            if (barDragDrop != null && abilityController != null)
            {
                barDragDrop.CancelStaleDrag(abilityController.Bar);
            }
        }

        private static void SetActive(GameObject target, bool active)
        {
            if (target.activeSelf != active)
            {
                target.SetActive(active);
            }
        }
    }
}
