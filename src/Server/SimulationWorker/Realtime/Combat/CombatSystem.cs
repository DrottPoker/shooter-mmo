using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.SimulationWorker.Realtime;

// Owns target-based combat on the realtime loop. A character picks a target once and
// attacks on its weapon's cooldown whenever it stands still in range with line of sight,
// a weapon, matching arrows, and for magic enough mana. An attack starts on the cooldown
// and releases its blow, arrow, or bolt when its weapon family's windup ends; whatever would
// keep a new attack from starting, such as a step, cancels it in its windup. Arrows and
// bolts fly and hit at their impact tick; damage that reaches 0 kills, a dead character
// respawns after the respawn delay at the World spawn, and a character out of combat
// regenerates health and mana. A Mob attacks the target its brain chose once the brain stands ready in range,
// takes damage, dies, leaves loot, and respawns. A character also uses abilities between its
// attacks, as CombatSystem.Abilities.cs describes, and consumables, as
// CombatSystem.Consumables.cs describes.
// Every change reaches clients at the end of the tick. Loop-confined.
internal sealed partial class CombatSystem : IOwnerAmmunitionSource
{
    // An attack in its windup keeps its target while the target stays within a quarter more than
    // the weapon's range, so a target that walks on a little, such as a patrolling wolf, does not
    // cancel it; a new attack needs the range itself.
    internal const float WindupRangeLeeway = 0.25f;

    // The reason of the despawn that the viewers of a player get when it respawns.
    public const string RespawnedReason = "respawned";

    private static readonly RealtimeRejection DeliveryRejection = new(
        "invalid_combat_delivery",
        "Combat intents require the reliable ordered control channel.");

    private readonly SimulationWorkerConfig config;
    private readonly CombatRules rules;
    private readonly RealtimeSimulationClock clock;
    private readonly RealtimePeerRegistry peers;
    private readonly RealtimePeerSender sender;
    private readonly CharacterItemStateStore itemStateStore;
    private readonly SimulationEntityRegistry entityRegistry;
    private readonly ConnectionEntityBindingRegistry connectionBindings;
    private readonly EntityPresenceReplicator presence;
    private readonly PlayerRelocation relocation;
    private readonly WorldActorStore? worldActorStore;
    private readonly CombatantRegistry combatants;
    private readonly PartyRoster parties;
    private readonly CombatReplicator replicator;
    private readonly PlayerCombatAuthority authority;
    private readonly MobDeathProcessor mobDeaths;
    private readonly MobSystem mobs;
    private readonly CombatItemCatalog itemCatalog;
    private readonly CombatLineOfSight lineOfSight;
    private readonly ICombatRandom random;
    private readonly SimulationShardRules shardRules;
    private readonly CorpseViewerRegistry corpseViewers;
    private readonly CorpseViewDistributor corpseViews;
    private readonly CombatMetrics? metrics;
    private readonly ICollisionWorld collisionWorld;
    private readonly LingeringBodies bodies;
    private readonly PriorityQueue<Projectile, (uint ImpactTick, long Sequence)> projectiles = new();
    private readonly List<Combatant> combatantBuffer = [];
    private readonly List<Combatant> retagBuffer = [];
    private readonly List<Combatant> deaths = [];
    private readonly Dictionary<string, WorldActorCombatProfileDefinition> combatProfiles;
    private readonly uint combatTimeoutTicks;
    private readonly uint respawnDelayTicks;
    private readonly uint lockoutTicks;
    private readonly uint attackGlobalCooldownTicks;
    private long projectileSequence;

    // The Shard's rules as the combat phase read them at its start. The heartbeat thread may
    // change them at any time, so the phase and the intents that arrive before the next phase
    // judge every target by this one reading.
    private ShardRuleSet phaseShardRules;

    public CombatSystem(
        SimulationWorkerConfig config,
        CombatRules rules,
        RealtimeSimulationClock clock,
        RealtimePeerRegistry peers,
        RealtimePeerSender sender,
        CharacterItemStateStore itemStateStore,
        SimulationEntityRegistry entityRegistry,
        ConnectionEntityBindingRegistry connectionBindings,
        EntityPresenceReplicator presence,
        PlayerRelocation relocation,
        WorldActorStore? worldActorStore,
        IReadOnlyList<WorldActorCombatProfileDefinition> combatProfiles,
        CombatantRegistry combatants,
        CombatReplicator replicator,
        PlayerCombatAuthority authority,
        MobDeathProcessor mobDeaths,
        MobSystem mobs,
        CombatItemCatalog itemCatalog,
        AbilityCatalogRuntimeDocument abilityCatalog,
        CharacterAbilityBarStore abilityBars,
        CombatLineOfSight lineOfSight,
        ICombatRandom random,
        SimulationShardRules shardRules,
        CorpseViewerRegistry corpseViewers,
        CorpseViewDistributor corpseViews,
        ICollisionWorld collisionWorld,
        LingeringBodies bodies,
        PartyRoster parties,
        CombatMetrics? metrics)
    {
        this.collisionWorld = collisionWorld;
        this.bodies = bodies;
        this.parties = parties;
        this.config = config;
        this.rules = rules;
        this.clock = clock;
        this.peers = peers;
        this.sender = sender;
        this.itemStateStore = itemStateStore;
        this.entityRegistry = entityRegistry;
        this.connectionBindings = connectionBindings;
        this.presence = presence;
        this.relocation = relocation;
        this.worldActorStore = worldActorStore;
        this.combatants = combatants;
        this.replicator = replicator;
        this.authority = authority;
        this.mobDeaths = mobDeaths;
        this.mobs = mobs;
        this.itemCatalog = itemCatalog;
        this.abilityBars = abilityBars;
        this.lineOfSight = lineOfSight;
        this.random = random;
        this.shardRules = shardRules;
        phaseShardRules = shardRules.Current;
        this.corpseViewers = corpseViewers;
        this.corpseViews = corpseViews;
        this.metrics = metrics;
        this.combatProfiles = combatProfiles.ToDictionary(profile => profile.Id, StringComparer.Ordinal);
        var tickRate = config.MovementSimulation.TickRateHz;
        ArgumentNullException.ThrowIfNull(abilityCatalog);
        abilities = (abilityCatalog.Abilities ?? []).ToDictionary(ability => ability.Id, StringComparer.Ordinal);
        globalCooldownTicks = AbilityTicks.GlobalCooldown(abilityCatalog, tickRate);
        consumables = (abilityCatalog.Consumables ?? []).ToDictionary(consumable => consumable.ItemId, StringComparer.Ordinal);
        consumableCooldownTicks = ConsumableCooldownTicks(consumables.Values, tickRate);
        combatTimeoutTicks = CombatTicks.FromSeconds(rules.CombatTimeoutSeconds, tickRate);
        respawnDelayTicks = CombatTicks.FromSeconds(rules.RespawnDelaySeconds, tickRate);
        lockoutTicks = CombatTicks.FromSeconds(rules.EquipmentLockoutSeconds, tickRate);
        attackGlobalCooldownTicks = CombatTicks.FromSeconds(rules.AttackGlobalCooldownSeconds, tickRate);
        authority.OwnerStateChanged = OnOwnerStateChanged;
        authority.Consumables = this;
        replicator.Ammunition = this;
        mobDeaths.Respawned = OnMobRespawned;
        mobDeaths.Despawned = mobs.Remove;
        mobDeaths.QuestDropsPlaced = OnQuestDropsPlaced;
    }

    // Closes the world interaction of a character that died; set by the composition.
    public Action<RealtimePeerContext, string, string>? CloseWorldInteraction { get; set; }

    public PartyLootRolls PartyRolls => mobDeaths.Rolls;

    public int CombatantCount => combatants.Count;

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.CombatIntent, DeliveryRejection, handler);
    }

    public void AddTickPhase(SimulationTickPhases phases)
    {
        phases.Add(SimulationTickOrder.Combat, "combat", (in SimulationTick _) => ProcessTick());
    }

    // Every damageable Mob of the activated assignment becomes a combatant.
    public void RegisterWorldActors(IReadOnlyList<WorldActorRuntimeState> actors)
    {
        foreach (var actor in actors)
        {
            TryRegisterMob(actor);
        }

        metrics?.SetActiveCombatants(combatants.Count);
    }

    // A joining character becomes a combatant with full health, which persistence then sets to
    // the saved vitals of a new entity; a reconnect keeps its state. Its stats follow the items
    // that the join registered, so saved vitals above the base maximums come back as they were.
    // The owner gets its stat sheet after every join, also a reconnect, with the owner state.
    // A reconnect, also a takeover by another client, ends a running cast as any cancel ends it:
    // the new client never got its start, so it could neither show it nor wait for its end.
    // A synthetic bot has no durable character to die, so it is never a combatant.
    public void OnPlayerJoined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        if (entity.Session.IsSyntheticBot)
        {
            return;
        }

        var combatSession = authority.Attach(context, entity.Session);
        if (!combatants.TryGet(entity.NetworkEntityId, out var combatant))
        {
            combatant = Combatant.ForPlayer(entity, ResolveStats(entity), clock.ServerTick);
            combatant.ApplyGearPower(ResolveGearPowerTenths(entity));
            combatants.Add(combatant);
            metrics?.SetActiveCombatants(combatants.Count);
        }
        else
        {
            EndCast(combatant, cancelled: true);
        }

        if (combatSession.Death is not null && combatant.IsAlive)
        {
            // The session's death survived a reconnect of the same session, and its respawn delay
            // ran before, so it respawns once the death committed.
            MarkDead(combatant, clock.ServerTick);
            combatant.FallsForward = combatSession.Death.FallsForward;
        }

        // The owner state, the stat sheet, and the ability cooldowns follow at the end of the next
        // combat phase, after the baseline.
        combatant.MarkOwnerStateChanged();
        combatant.MarkCharacterStatsChanged();
        combatant.MarkAbilityStateChanged();
        RetagMobsOf(entity);
    }

    // The connection ended and the player stays as a lingering body: it stands still and does
    // not fight back, so its target and an attack in its windup go, while it can still be hit.
    // Its durable work goes on without a peer.
    public void OnConnectionEnded(RealtimePeerContext context, ActiveSimulationSession session, PlayerSimulationEntity entity)
    {
        if (combatants.TryGet(entity.NetworkEntityId, out var combatant) && combatant.IsAlive)
        {
            SetTarget(combatant, 0);
        }

        authority.Detach(session);
    }

    // A player-changed-place hook: the relocation moved the player into another place, through a
    // transition, a respawn, or an admin teleport, and it leaves the fights of its old place. Its
    // running cast is cancelled, also of an ability usable while moving. It loses its target, as a
    // ClearTarget intent clears it, and every combatant that attacks it, player or Mob, loses its
    // target, as when the player died. The Mobs also forget the damage it dealt. Projectiles in
    // flight, from the player and toward it, fly on and still hit, also a Mob that walks home by
    // then, but a Mob takes as its target only a player in its own place.
    public void OnPlayerChangedPlace(PlayerSimulationEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (combatants.TryGet(entity.NetworkEntityId, out var combatant))
        {
            EndCast(combatant, cancelled: true);
            if (combatant.IsAlive)
            {
                SetTarget(combatant, 0);
            }
        }

        combatants.ClearTargetsOn(entity.NetworkEntityId);
        mobs.ForgetAttacker(entity.NetworkEntityId);
    }

    public void OnPlayerEntityRemoved(RealtimePeerContext context, ActiveSimulationSession session, ulong entityId)
    {
        if (combatants.Remove(entityId, out var combatant))
        {
            // No path may replicate a death or a cast for an entity that is gone.
            deaths.Remove(combatant);
            DropCast(combatant);
            combatants.ClearTargetsOn(entityId);
            metrics?.SetActiveCombatants(combatants.Count);
        }

        authority.OnSessionEnded(session);
    }

    // The combatant of a player entity, for a feature that keeps its vitals, while combat holds
    // the player: from its joined hook until its removed hook.
    public bool TryGetPlayerCombatant(ulong entityId, [NotNullWhen(true)] out Combatant? combatant)
    {
        if (combatants.TryGet(entityId, out var found) && found.Kind == CombatantKind.Player)
        {
            combatant = found;
            return true;
        }

        combatant = null;
        return false;
    }

    // Any combatant, a player or a Mob, by its network entity.
    public bool TryGetCombatant(ulong entityId, [NotNullWhen(true)] out Combatant? combatant)
    {
        if (combatants.TryGet(entityId, out var found))
        {
            combatant = found;
            return true;
        }

        combatant = null;
        return false;
    }

    // Whether the player died and GameService has not committed the death yet, so that a saved
    // state must not say that the character respawned. A player whose combat session is gone has
    // no work left, so its death committed.
    public bool IsDeathPending(ActiveSimulationSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return authority.TryGet(session.SimulationSessionId, out var combatSession)
            && combatSession.Death is { Committed: false };
    }

    // Gives a living player the health and mana that it had, as a join restores them, within 1 to
    // its maximum health and 0 to its maximum mana; false when it is dead.
    public bool TryRestoreVitals(Combatant combatant, int health, int mana)
    {
        ArgumentNullException.ThrowIfNull(combatant);
        if (combatant.Kind != CombatantKind.Player || !combatant.IsAlive)
        {
            return false;
        }

        var restoredHealth = Math.Clamp(health, 1, combatant.MaximumHealth);
        if (combatant.Health != restoredHealth)
        {
            combatant.Health = restoredHealth;
            combatant.MarkStateChanged();
        }

        var restoredMana = Math.Clamp(mana, 0, combatant.MaximumMana);
        if (combatant.Mana != restoredMana)
        {
            // Mana is owner-only state, so it never reaches other viewers.
            combatant.Mana = restoredMana;
            combatant.MarkOwnerStateChanged();
        }

        return true;
    }

    // The health and mana a respawn gives the player now: the maximums of the stats of its
    // committed items, without the gear that went to its corpse.
    public (int Health, int Mana) RespawnVitals(Combatant combatant)
    {
        ArgumentNullException.ThrowIfNull(combatant);
        if (combatant.Player is not { } player)
        {
            throw new ArgumentException("Only a player respawns.", nameof(combatant));
        }

        var stats = ResolveStats(player);
        return (stats.MaximumHealth, stats.MaximumMana);
    }

    public bool IsMovementBlocked(PlayerSimulationEntity entity)
    {
        return combatants.TryGet(entity.NetworkEntityId, out var combatant) && !combatant.IsAlive;
    }

    // A development admin fills the health and mana of a living player; false when it is dead or
    // takes no part in combat.
    public bool TryRestoreHealthAndMana(PlayerSimulationEntity entity)
    {
        if (!combatants.TryGet(entity.NetworkEntityId, out var combatant) || !combatant.IsAlive)
        {
            return false;
        }

        if (combatant.Health != combatant.MaximumHealth)
        {
            combatant.Health = combatant.MaximumHealth;
            combatant.MarkStateChanged();
        }

        if (combatant.Mana != combatant.MaximumMana)
        {
            combatant.Mana = combatant.MaximumMana;
            combatant.MarkOwnerStateChanged();
        }

        return true;
    }

    // A development admin makes hits leave a player's health as it is, or ends that; false when
    // the player takes no part in combat. It lasts while the character's entity does.
    public bool TrySetInvulnerable(PlayerSimulationEntity entity, bool invulnerable)
    {
        if (!combatants.TryGet(entity.NetworkEntityId, out var combatant))
        {
            return false;
        }

        combatant.AdminInvulnerable = invulnerable;
        return true;
    }

    public bool IsAdminInvulnerable(PlayerSimulationEntity entity)
    {
        return combatants.TryGet(entity.NetworkEntityId, out var combatant) && combatant.AdminInvulnerable;
    }

    public void HandleIntent(in RealtimeInboundMessage message)
    {
        var peer = message.Peer;
        var context = message.Context;
        if (!peers.TryGetBoundPlayer(context, out var player)
            || !combatants.TryGet(player.NetworkEntityId, out var attacker))
        {
            sender.RejectProtocol(peer, context, "combat_unavailable", "Combat is not active for this peer.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeCombatIntent(message.Packet, out var intent, out var error))
        {
            sender.RejectProtocol(peer, context, RealtimeCombatErrorCodes.IntentInvalid, error);
            return;
        }

        if (!context.CombatIntentQuota.TryConsume(1d))
        {
            SendIntentResult(peer, intent, attacker, "combat_intent_rate_limited", "Combat intents exceeded the per-peer rate limit.");
            return;
        }

        if (!attacker.IsAlive)
        {
            SendIntentResult(peer, intent, attacker, RealtimeCombatErrorCodes.CharacterDead, "The character is dead.");
            return;
        }

        if (intent.Kind == RealtimeCombatIntentKind.ClearTarget)
        {
            ReplaceQueuedAbilities(attacker, 0);
            SetTarget(attacker, 0);
            SendIntentResult(peer, intent, attacker, null, null);
            return;
        }

        var rejection = ValidateTarget(context, attacker, intent.TargetEntityId);
        if (rejection is not null)
        {
            SendIntentResult(peer, intent, attacker, rejection.Value.Code, rejection.Value.Message);
            return;
        }

        ReplaceQueuedAbilities(attacker, intent.TargetEntityId);
        SetTarget(attacker, intent.TargetEntityId);
        SendIntentResult(peer, intent, attacker, null, null);
    }

    // The combat phase of a tick, after movement and world actor activity.
    public void ProcessTick()
    {
        var phaseStarted = Stopwatch.GetTimestamp();
        var serverTick = clock.ServerTick;
        phaseShardRules = shardRules.Current;
        authority.ProcessTick();
        mobDeaths.ProcessTick();
        ResolveDueImpacts(serverTick);
        AdvanceCasts(serverTick);
        ProcessAbilityIntents();
        ApplyConsumableEffects(serverTick);
        combatants.CopyTo(combatantBuffer);
        foreach (var combatant in combatantBuffer)
        {
            if (combatant.Kind == CombatantKind.Player)
            {
                PruneAbilityCooldowns(combatant, serverTick);
                // Clears a lockout that ended, also of a player that does not attack.
                _ = EquipmentLockoutHolds(combatant, serverTick);
                UpdatePlayer(combatant, serverTick);
            }
            else
            {
                UpdateMob(combatant, serverTick);
            }
        }

        ProcessDeaths();
        foreach (var combatant in combatantBuffer)
        {
            UpdateCombatFlag(combatant, serverTick);
            if (combatant.Kind == CombatantKind.Player)
            {
                RegenerateOrRespawn(combatant, serverTick);
            }
        }

        replicator.Flush(serverTick);
        mobDeaths.DespawnAfterFlush();
        metrics?.RecordPhase(Stopwatch.GetElapsedTime(phaseStarted));
    }

    public (Guid ItemInstanceId, int Quantity) GetLiveAmmunition(Combatant player)
    {
        if (player.Player is null
            || !authority.TryGet(player.Player.Session.SimulationSessionId, out var combatSession)
            || !TryGetItemState(player.Player, out var itemState))
        {
            return (Guid.Empty, 0);
        }

        return authority.GetLiveAmmunition(combatSession, itemCatalog.Resolve(itemState).Ammunition);
    }

    public void Clear()
    {
        combatants.Clear();
        projectiles.Clear();
        abilityIntents.Clear();
        consumableEffects.Clear();
        casters.Clear();
        deaths.Clear();
        replicator.Clear();
        authority.Clear();
        mobDeaths.Clear();
        mobs.Clear();
    }

    private (string Code, string Message)? ValidateTarget(RealtimePeerContext context, Combatant attacker, ulong targetEntityId)
    {
        if (targetEntityId == attacker.EntityId)
        {
            return (RealtimeCombatErrorCodes.TargetSelf, "A character cannot attack itself.");
        }

        if (!presence.IsVisibleTo(context.PeerId, targetEntityId))
        {
            return (RealtimeCombatErrorCodes.TargetNotFound, "The target is not in view.");
        }

        if (!combatants.TryGet(targetEntityId, out var target))
        {
            return (RealtimeCombatErrorCodes.TargetNotAttackable, "The target cannot be attacked.");
        }

        if (!target.IsAlive)
        {
            return target.LifeState == RealtimeCombatLifeState.Dead
                ? (RealtimeCombatErrorCodes.TargetDead, "The target is dead.")
                : (RealtimeCombatErrorCodes.TargetNotAttackable, "The target cannot be attacked now.");
        }

        if (InSameParty(attacker, target))
        {
            return (RealtimeCombatErrorCodes.TargetNotAttackable, "You cannot attack a party member.");
        }

        if (!MayBeAttacked(target))
        {
            return (RealtimeCombatErrorCodes.PlayerVersusPlayerDisabled, "This Shard does not allow attacking other characters.");
        }

        return null;
    }

    // Who an ability of the friendly target rule lands on: the named target when it is another
    // living character in the caster's view that may not be attacked, the fact ValidateTarget
    // refuses an attack with, and the caster itself in every other case: no target, a Mob, a
    // character that may be attacked, a dead or unseen one, or the caster itself.
    private Combatant FriendlyRecipient(RealtimePeerContext context, Combatant caster, ulong targetEntityId)
    {
        return targetEntityId != 0
            && targetEntityId != caster.EntityId
            && presence.IsVisibleTo(context.PeerId, targetEntityId)
            && combatants.TryGet(targetEntityId, out var target)
            && target.Kind == CombatantKind.Player
            && target.IsAlive
            && (!MayBeAttacked(target) || InSameParty(caster, target))
                ? target
                : caster;
    }

    // Whether the rules of the Shard let a combatant be attacked: a Mob always, and a character
    // where the Shard allows player versus player, by the reading of the last combat phase.
    private bool MayBeAttacked(Combatant target)
    {
        return target.Kind != CombatantKind.Player || phaseShardRules.PlayerVersusPlayer;
    }

    private bool InSameParty(Combatant attacker, Combatant target) =>
        InSameParty(attacker.Player?.Session.CharacterId, target);

    private bool InSameParty(Guid? characterId, Combatant target)
    {
        return characterId is { } source && target.Player is { } recipient
            && parties.Together(source, recipient.Session.CharacterId);
    }

    private void SetTarget(Combatant attacker, ulong targetEntityId)
    {
        if (attacker.TargetEntityId == targetEntityId)
        {
            return;
        }

        CancelPendingAttack(attacker);
        attacker.OffHandStaggerDue = true;
        attacker.TargetEntityId = targetEntityId;
        attacker.AttackStatus = targetEntityId == 0
            ? RealtimeCombatAttackStatus.Idle
            : RealtimeCombatAttackStatus.Attacking;
        attacker.LineOfSightTargetEntityId = 0;
        attacker.MarkStateChanged();
    }

    private void UpdatePlayer(Combatant attacker, uint serverTick)
    {
        var player = attacker.Player!;
        if (!TryGetItemState(player, out var itemState))
        {
            return;
        }

        // The stats follow the committed items also for a dead player, whose gear went to the
        // corpse, so its maximums are what a respawn gives.
        TrackStats(attacker, itemState);
        if (!attacker.IsAlive
            || !authority.TryGet(player.Session.SimulationSessionId, out var combatSession))
        {
            return;
        }

        TrackEquipmentChange(attacker, itemState, serverTick);
        if (attacker.TargetEntityId == 0)
        {
            CancelPendingAttack(attacker);
            attacker.OffHandStaggerDue = true;
            return;
        }

        if (!combatants.TryGet(attacker.TargetEntityId, out var target)
            || !target.IsAlive
            || !MayBeAttacked(target)
            || InSameParty(attacker, target))
        {
            SetTarget(attacker, 0);
            return;
        }

        // A cast holds the attacks as an interruption does: no attack starts while it runs, and the
        // attacking begins again after it with the rhythm rule of dual wield.
        if (attacker.Cast is not null)
        {
            CancelPendingAttack(attacker);
            attacker.OffHandStaggerDue = true;
            return;
        }

        var loadout = itemCatalog.Resolve(itemState);
        var status = DetermineStatus(attacker, combatSession, loadout, target, serverTick, attacker.Pending is not null, out var distance);
        SetAttackStatus(attacker, status);
        if (status != RealtimeCombatAttackStatus.Attacking)
        {
            attacker.OffHandStaggerDue = true;
        }

        if (attacker.Pending is { } pending)
        {
            // An attack in its windup releases when the windup ends. Whatever would keep a new
            // attack from starting, such as a step, ends it first, except a target that walked on
            // within the windup's range leeway.
            if (status != RealtimeCombatAttackStatus.Attacking || pending.TargetEntityId != target.EntityId)
            {
                CancelPendingAttack(attacker);
            }
            else if (pending.OffHand && loadout.OffHandAttack is null)
            {
                // The off-hand weapon left without a lockout to end its attack.
                CancelPendingAttack(attacker);
            }
            else if (CombatTicks.IsReached(serverTick, pending.ReleaseTick))
            {
                attacker.Pending = null;
                ReleasePlayerAttack(attacker, combatSession, loadout, target, distance, serverTick, pending.OffHand);
            }

            return;
        }

        if (status != RealtimeCombatAttackStatus.Attacking)
        {
            return;
        }

        // Each hand of a dual wielder attacks on its own weapon's interval, and one attack is
        // made at a time. When both hands are ready the main hand goes first, unless the off
        // hand has been ready for longer in a running rhythm, so a hand that waited for the
        // other's windup is never passed over twice.
        var offHand = loadout.OffHandAttack;
        var mainDue = CombatTicks.IsReached(serverTick, attacker.NextAttackTick);
        var offHandDue = offHand is not null && CombatTicks.IsReached(serverTick, attacker.OffHandNextAttackTick);
        if (mainDue
            && offHandDue
            && !attacker.OffHandStaggerDue
            && unchecked((int)(attacker.NextAttackTick - attacker.OffHandNextAttackTick)) > 0)
        {
            StartPlayerAttack(attacker, combatSession, loadout, target, distance, serverTick, true);
        }
        else if (mainDue)
        {
            // When the attacking begins, or begins again after anything interrupted it, the off
            // hand falls in half its interval behind the main hand, never before its own timer,
            // so two weapons of one speed alternate evenly.
            if (offHand is not null && attacker.OffHandStaggerDue)
            {
                var staggered = serverTick + (offHand.IntervalTicks / 2);
                if (!CombatTicks.IsReached(attacker.OffHandNextAttackTick, staggered))
                {
                    attacker.OffHandNextAttackTick = staggered;
                }
            }

            attacker.OffHandStaggerDue = false;
            StartPlayerAttack(attacker, combatSession, loadout, target, distance, serverTick, false);
        }
        else if (offHandDue)
        {
            // The same when the off hand is the one that begins again: the main hand falls in
            // half its own interval behind it.
            if (attacker.OffHandStaggerDue)
            {
                var staggered = serverTick + (loadout.Attack!.IntervalTicks / 2);
                if (!CombatTicks.IsReached(attacker.NextAttackTick, staggered))
                {
                    attacker.NextAttackTick = staggered;
                    attacker.MarkOwnerStateChanged();
                }

                attacker.OffHandStaggerDue = false;
            }

            StartPlayerAttack(attacker, combatSession, loadout, target, distance, serverTick, true);
        }
    }

    // The attack starts now, and its interval with it, so a windup leaves the damage per second
    // as it was. The attack clip plays from here; the blow, arrow, or bolt waits.
    private void StartPlayerAttack(
        Combatant attacker,
        PlayerCombatSession combatSession,
        PlayerCombatLoadout loadout,
        Combatant target,
        float distance,
        uint serverTick,
        bool offHand)
    {
        var attack = offHand ? loadout.OffHandAttack! : loadout.Attack!;
        if (offHand)
        {
            attacker.OffHandNextAttackTick = serverTick + attack.IntervalTicks;
        }
        else
        {
            attacker.NextAttackTick = serverTick + attack.IntervalTicks;
            attacker.MarkOwnerStateChanged();
        }

        EnterCombat(attacker, serverTick);
        var releaseTick = serverTick + attack.WindupTicks;
        replicator.AttackStarted(attacker.EntityId, target.EntityId, releaseTick, attack.CombatStyle, offHand);
        if (attack.WindupTicks == 0)
        {
            ReleasePlayerAttack(attacker, combatSession, loadout, target, distance, serverTick, offHand);
            return;
        }

        attacker.Pending = new PendingAttack(target.EntityId, serverTick, releaseTick, attack.CombatStyle, offHand);
    }

    // The arrow and the mana are spent when the attack releases, not when it starts.
    private void ReleasePlayerAttack(
        Combatant attacker,
        PlayerCombatSession combatSession,
        PlayerCombatLoadout loadout,
        Combatant target,
        float distance,
        uint serverTick,
        bool offHand)
    {
        var attack = offHand ? loadout.OffHandAttack! : loadout.Attack!;
        AmmunitionDamage? ammunitionDamage = null;
        if (attack.ConsumesAmmunition)
        {
            if (!authority.TrySpendArrow(combatSession, loadout.Ammunition))
            {
                replicator.AttackCancelled(attacker.EntityId, target.EntityId, attack.CombatStyle, offHand);
                SetAttackStatus(attacker, RealtimeCombatAttackStatus.AmmunitionMissing);
                return;
            }

            var ammunition = loadout.Ammunition!;
            ammunitionDamage = new AmmunitionDamage(ammunition.MinimumDamage, ammunition.MaximumDamage);
            attacker.MarkOwnerStateChanged();
        }

        if (attack.CostsMana)
        {
            // DetermineStatus waits while the mana is short, so the cost is always there.
            attacker.Mana -= attack.ManaCost;
            attacker.MarkOwnerStateChanged();
        }

        // An ability never lands on top of an attack: the next one waits for this short cooldown.
        if (attacker.AbilityCooldowns!.StartAttackGlobal(attackGlobalCooldownTicks, serverTick))
        {
            attacker.MarkAbilityStateChanged();
        }

        Release(attacker, target, attack, ammunitionDamage, distance, serverTick, offHand);
    }

    // An ability that attacks counts as the attack of both hands: one in its windup ends at no
    // cost, and each hand waits its weapon's whole interval from now, or longer when its own timer
    // runs longer, such as that of a slower weapon it swapped out. The hands then alternate again.
    private void RestartSwingTimers(Combatant attacker, PlayerCombatLoadout loadout, uint serverTick)
    {
        CancelPendingAttack(attacker);
        attacker.OffHandStaggerDue = true;
        if (loadout.Attack is { } mainHand)
        {
            attacker.NextAttackTick = LaterTick(attacker.NextAttackTick, unchecked(serverTick + mainHand.IntervalTicks));
            attacker.MarkOwnerStateChanged();
        }

        if (loadout.OffHandAttack is { } offHand)
        {
            attacker.OffHandNextAttackTick = LaterTick(attacker.OffHandNextAttackTick, unchecked(serverTick + offHand.IntervalTicks));
        }
    }

    private static uint LaterTick(uint first, uint second)
    {
        return CombatTicks.IsReached(first, second) ? first : second;
    }

    // An attack that ends in its windup never happened: nothing is spent, and its hand may
    // start the next one as soon as the attacker stands ready again.
    private void CancelPendingAttack(Combatant attacker)
    {
        if (attacker.Pending is not { } pending)
        {
            return;
        }

        attacker.Pending = null;
        if (pending.OffHand)
        {
            attacker.OffHandNextAttackTick = pending.StartTick;
        }
        else
        {
            attacker.NextAttackTick = pending.StartTick;
            attacker.MarkOwnerStateChanged();
        }

        replicator.AttackCancelled(attacker.EntityId, pending.TargetEntityId, pending.CombatStyle, pending.OffHand);
    }

    // A Mob bites its brain's target once the brain stands ready, the target is within its
    // attack range with line of sight, and the cooldown passed. The bite lands at once.
    private void UpdateMob(Combatant attacker, uint serverTick)
    {
        var attack = attacker.MobAttack;
        if (attack is null
            || !attacker.IsAlive
            || attacker.TargetEntityId == 0
            || !CombatTicks.IsReached(serverTick, attacker.NextAttackTick)
            || !mobs.IsReadyToAttack(attacker)
            || !combatants.TryGet(attacker.TargetEntityId, out var target)
            || !target.IsAlive
            || target.Kind != CombatantKind.Player)
        {
            return;
        }

        var actor = attacker.Actor!;
        var bounds = BoundsOf(target);
        var distance = bounds.DistanceFrom(new SimulationVector3(actor.PositionX, actor.PositionY, actor.PositionZ));
        if (distance > attack.Range || !lineOfSight.HasLineOfSight(mobs.EyeOf(attacker), bounds.Center))
        {
            return;
        }

        attacker.NextAttackTick = serverTick + attack.IntervalTicks;
        EnterCombat(attacker, serverTick);
        mobs.OnEngaged(attacker.EntityId, serverTick);
        Release(attacker, target, attack, null, distance, serverTick, false);
    }

    private RealtimeCombatAttackStatus DetermineStatus(
        Combatant attacker,
        PlayerCombatSession combatSession,
        PlayerCombatLoadout loadout,
        Combatant target,
        uint serverTick,
        bool inWindup,
        out float distance)
    {
        distance = 0f;
        switch (loadout.Status)
        {
            case CombatLoadoutStatus.WeaponMissing:
                return RealtimeCombatAttackStatus.WeaponMissing;
            case CombatLoadoutStatus.AmmunitionMissing:
                return RealtimeCombatAttackStatus.AmmunitionMissing;
            case CombatLoadoutStatus.AmmunitionIncompatible:
                return RealtimeCombatAttackStatus.AmmunitionIncompatible;
        }

        // The committed stack still holds the arrows whose batch has not committed yet.
        if (loadout.Attack!.ConsumesAmmunition && authority.GetLiveAmmunition(combatSession, loadout.Ammunition).Quantity < 1)
        {
            return RealtimeCombatAttackStatus.AmmunitionMissing;
        }

        if (combatSession.EquipmentChangePending || EquipmentLockoutHolds(attacker, serverTick))
        {
            return RealtimeCombatAttackStatus.EquipmentLockout;
        }

        var movement = attacker.Player!.Movement;
        if (!movement.IsStandingStill)
        {
            return RealtimeCombatAttackStatus.Moving;
        }

        var origin = movement.State.Position;
        var bounds = BoundsOf(target);
        distance = bounds.DistanceFrom(origin);
        if (distance > loadout.Attack.Range * (inWindup ? 1f + WindupRangeLeeway : 1f))
        {
            return RealtimeCombatAttackStatus.OutOfRange;
        }

        // Line of sight costs a raycast, so it is checked when an attack is due to start or to
        // release and a few times per second otherwise; a release never looses through cover the
        // target reached since the last check.
        var attackDue = CombatTicks.IsReached(serverTick, attacker.NextAttackTick)
            || (loadout.OffHandAttack is not null && CombatTicks.IsReached(serverTick, attacker.OffHandNextAttackTick))
            || (attacker.Pending is { } pending && CombatTicks.IsReached(serverTick, pending.ReleaseTick));
        if (attackDue
            || attacker.LineOfSightTargetEntityId != target.EntityId
            || CombatTicks.IsReached(serverTick, attacker.NextLineOfSightCheckTick))
        {
            attacker.LastLineOfSight = lineOfSight.HasLineOfSight(
                CombatLineOfSight.EyeOf(origin),
                bounds.Center);
            attacker.LineOfSightTargetEntityId = target.EntityId;
            attacker.NextLineOfSightCheckTick = serverTick + (uint)Math.Max(1, config.MovementSimulation.TickRateHz / 5);
        }

        if (!attacker.LastLineOfSight)
        {
            return RealtimeCombatAttackStatus.LineOfSightBlocked;
        }

        // A caster in position waits for its mana; it regenerates only out of combat.
        return attacker.Mana < loadout.Attack.ManaCost
            ? RealtimeCombatAttackStatus.NotEnoughMana
            : RealtimeCombatAttackStatus.Attacking;
    }

    private void Release(
        Combatant attacker,
        Combatant target,
        CombatAttackProfile attack,
        AmmunitionDamage? ammunitionDamage,
        float distance,
        uint serverTick,
        bool offHand)
    {
        metrics?.RecordAttack(attacker.Kind);

        // The strike takes the attacker's stats at the release, and a projectile carries it, so
        // gear the attacker changes in flight does not change it; the target's count at the impact.
        var strike = CombatDamageCalculator.Strike(
            attack,
            ammunitionDamage,
            attacker.Stats,
            itemCatalog.StatRules,
            config.MovementSimulation.TickRateHz,
            random);
        var flightTicks = CombatTicks.FlightTicks(distance, attack.ProjectileSpeed, config.MovementSimulation.TickRateHz);
        if (flightTicks == 0)
        {
            replicator.AttackReleased(attacker.EntityId, target.EntityId, serverTick, attack.CombatStyle, offHand);
            ApplyHit(attacker.EntityId, target, strike, serverTick);
            return;
        }

        var impactTick = serverTick + flightTicks;
        replicator.AttackReleased(attacker.EntityId, target.EntityId, impactTick, attack.CombatStyle, offHand);
        projectiles.Enqueue(
            new Projectile(attacker.EntityId, attacker.Player?.Session.CharacterId, target.EntityId, strike),
            (impactTick, projectileSequence++));
    }

    private void ResolveDueImpacts(uint serverTick)
    {
        while (projectiles.TryPeek(out var projectile, out var priority)
            && CombatTicks.IsReached(serverTick, priority.ImpactTick))
        {
            projectiles.Dequeue();
            // It hits its target wherever that went meanwhile, into another place or on its way
            // home. The arrow is spent even when its target died or left the World.
            if (combatants.TryGet(projectile.TargetEntityId, out var target))
            {
                ApplyHit(projectile.AttackerEntityId, target, projectile.Strike, serverTick, projectile.AttackerCharacterId);
            }
        }
    }

    // A dead or admin-invulnerable target gets nothing and makes no roll. An evading Mob takes the
    // projectiles that left before it gave up; no new attack or ability starts or releases on it.
    // The strike meets the target's stats as they are now. A dodged attack deals, tags, and credits
    // nothing, but the Mob still reacts by fighting back or fleeing. It puts both sides in combat, refreshes
    // a Mob's engagement, and keeps a lingering body.
    private void ApplyHit(
        ulong attackerEntityId,
        Combatant target,
        CombatStrike strike,
        uint serverTick,
        Guid? projectileOwner = null)
    {
        if (target.LifeState == RealtimeCombatLifeState.Dead || target.AdminInvulnerable)
        {
            return;
        }

        // A seat can outlive the entity that launched a projectile.
        combatants.TryGet(attackerEntityId, out var attacker);
        if (InSameParty(projectileOwner ?? attacker?.Player?.Session.CharacterId, target))
        {
            return;
        }

        var hit = CombatDamageCalculator.Resolve(strike, target.Stats, itemCatalog.StatRules, random);
        var dodged = (hit.Outcome & CombatHitOutcome.Dodged) != 0;
        if (!dodged)
        {
            metrics?.RecordHit(target.Kind);
            target.Health = Math.Max(0, target.Health - hit.Damage);
            target.LastAttackerEntityId = attackerEntityId;
        }

        if (target.Kind == CombatantKind.Mob)
        {
            if (!dodged && hit.Damage > 0 && attacker is not null)
            {
                MobKillCredits.RecordDamage(target, attacker, parties);
            }

            mobs.OnAttacked(target, attackerEntityId, hit.Damage, serverTick);
        }
        else
        {
            // A hit keeps a lingering body in the world for its full time again.
            bodies.ExtendAfterHit(target.EntityId, serverTick);
        }

        EnterCombat(target, serverTick);
        if (attacker is not null)
        {
            EnterCombat(attacker, serverTick);
        }

        target.MarkStateChanged();
        replicator.Hit(attackerEntityId, target.EntityId, hit.Damage, strike.DamageType, target.Health, hit.Outcome);
        if (target.Health == 0)
        {
            // Dead at once, so a later impact or attack of this tick cannot hit or act.
            MarkDead(target, serverTick + respawnDelayTicks);
            deaths.Add(target);
        }
    }

    private void ProcessDeaths()
    {
        while (deaths.Count > 0)
        {
            // Off the list first, so a death that fails is never credited twice and never holds up
            // the deaths after it.
            var dead = deaths[0];
            deaths.RemoveAt(0);
            metrics?.RecordDeath(dead.Kind);
            replicator.Died(dead.LastAttackerEntityId, dead.EntityId);
            if (dead.Kind == CombatantKind.Player)
            {
                KillPlayer(dead);
            }
            else
            {
                var credits = MobKillCredits.Resolve(dead, entityRegistry, rules.KillCreditRangeMeters);
                MobKillCredits.SplitGold(dead, credits, mobDeaths.GoldFor(dead.Actor!));
                try
                {
                    authority.CreditMobKills(dead.Actor!, credits);
                }
                finally
                {
                    // Without it the Mob would never leave a corpse or respawn.
                    mobDeaths.Begin(dead, credits);
                }
            }
        }
    }

    private void KillPlayer(Combatant dead)
    {
        try
        {
            EndDealingsOf(dead);
        }
        finally
        {
            // Without it the character would never respawn.
            if (authority.TryGet(dead.Player!.Session.SimulationSessionId, out var combatSession))
            {
                var death = authority.BeginDeath(combatSession, KillerOf(dead), dead.Player.Movement.State);
                dead.FallsForward = death.FallsForward;
            }
        }
    }

    // A dead character stands still, fights nobody, and has no window of the World open.
    private void EndDealingsOf(Combatant dead)
    {
        var player = dead.Player!;
        player.Movement.Halt();
        // It respawns elsewhere with full health, so no Mob leaves its fight to go after it.
        mobs.ForgetAttacker(dead.EntityId);
        if (connectionBindings.TryGetConnectionId(player.NetworkEntityId, out var connectionId)
            && peers.TryGetContext(connectionId, out var context))
        {
            CloseWorldInteraction?.Invoke(context, RealtimeCombatErrorCodes.CharacterDead, "The character died.");
            if (corpseViewers.TryGetActiveCorpse(context.PeerId, out var corpseId)
                && peers.TryGetCurrentPeer(context, out var peer))
            {
                corpseViews.CloseCorpseForPeer(context, peer, corpseId, RealtimeCombatErrorCodes.CharacterDead, "The character died.");
            }
        }
    }

    private void MarkDead(Combatant dead, uint respawnTick)
    {
        CancelPendingAttack(dead);
        EndCast(dead, cancelled: true);
        dead.Health = 0;
        dead.LifeState = RealtimeCombatLifeState.Dead;
        dead.TargetEntityId = 0;
        dead.AttackStatus = RealtimeCombatAttackStatus.Dead;
        dead.LifeSequence++;
        dead.RespawnTick = respawnTick;
        dead.MarkStateChanged();
        combatants.ClearTargetsOn(dead.EntityId);
    }

    // A dead character respawns at the World spawn once its death committed and the
    // respawn delay passed; a living one out of combat regains health and mana every second. A
    // lingering body never respawns: its committed death ends it.
    //
    // Viewers follow the health regeneration by the rule of the state they hold, which names
    // the next step's tick, so a step on that tick reaches the owner only. A step after its
    // tick, such as the first one after vitals restored at a join or after a combat phase that
    // failed, starts another rhythm, which viewers receive as a new state.
    private void RegenerateOrRespawn(Combatant combatant, uint serverTick)
    {
        var player = combatant.Player!;
        if (!combatant.IsAlive)
        {
            if (CombatTicks.IsReached(serverTick, combatant.RespawnTick)
                && authority.TryGet(player.Session.SimulationSessionId, out var combatSession)
                && combatSession.Death is { Committed: true }
                && !combatSession.Detached)
            {
                Respawn(combatant, combatSession);
            }

            return;
        }

        var healthMissing = combatant.Health < combatant.MaximumHealth && rules.HealthRegenerationPerSecond > 0;
        var manaMissing = combatant.Mana < combatant.MaximumMana && rules.ManaRegenerationPerSecond > 0;
        if (combatant.InCombat
            || (!healthMissing && !manaMissing)
            || !CombatTicks.IsReached(serverTick, combatant.NextRegenerationTick))
        {
            return;
        }

        var onItsTick = serverTick == combatant.NextRegenerationTick;
        combatant.NextRegenerationTick = serverTick + (uint)config.MovementSimulation.TickRateHz;
        if (healthMissing)
        {
            combatant.Health = Math.Min(combatant.MaximumHealth, combatant.Health + rules.HealthRegenerationPerSecond);
            if (onItsTick)
            {
                combatant.MarkOwnerStateChanged();
            }
            else
            {
                combatant.MarkStateChanged();
            }
        }

        if (manaMissing)
        {
            // Mana is owner-only state, so it never reaches other viewers.
            combatant.Mana = Math.Min(combatant.MaximumMana, combatant.Mana + rules.ManaRegenerationPerSecond);
            combatant.MarkOwnerStateChanged();
        }
    }

    private void Respawn(Combatant combatant, PlayerCombatSession combatSession)
    {
        var player = combatant.Player!;
        authority.ClearDeath(combatSession);
        // A dead player's equipment is not tracked and its gear went to the corpse, so the stats
        // follow the committed items before the fill, never the gear it died in.
        var stats = ResolveStats(player);
        var sheetChanged = stats != combatant.Stats;
        sheetChanged |= combatant.ApplyGearPower(ResolveGearPowerTenths(player));
        if (sheetChanged)
        {
            combatant.MarkCharacterStatsChanged();
        }

        combatant.ApplyStats(stats);
        combatant.Health = combatant.MaximumHealth;
        combatant.Mana = combatant.MaximumMana;
        combatant.LifeState = RealtimeCombatLifeState.Alive;
        combatant.FallsForward = false;
        combatant.AttackStatus = RealtimeCombatAttackStatus.Idle;
        combatant.RespawnTick = 0;
        combatant.LifeSequence++;
        combatant.InCombat = false;
        combatant.InCombatUntilTick = clock.ServerTick;
        combatant.MarkStateChanged();
        // Alive first, so a respawn into another place leaves the old one as a living player.
        relocation.Move(
            player,
            PlayerMovementSimulation.CreateInitialState(
                config.MovementSimulation,
                collisionWorld,
                config.MovementSpawn.X,
                config.MovementSpawn.Y,
                config.MovementSpawn.Z,
                config.MovementSpawn.YawDegrees),
            RespawnedReason,
            throughTransition: false);
    }

    private void UpdateCombatFlag(Combatant combatant, uint serverTick)
    {
        var inCombat = IsInCombatAt(combatant, serverTick);
        if (inCombat == combatant.InCombat)
        {
            return;
        }

        combatant.InCombat = inCombat;
        if (!inCombat)
        {
            combatant.NextRegenerationTick = serverTick + (uint)config.MovementSimulation.TickRateHz;
            combatant.DamageLedger.Clear();
        }

        combatant.MarkStateChanged();
    }

    // Whether the equipment lockout still holds at the tick. A lockout that ended is cleared, so
    // its tick never ages past the wrap; the combat phase asks for every player every tick.
    private static bool EquipmentLockoutHolds(Combatant combatant, uint serverTick)
    {
        if (combatant.LockoutEndTick is not { } endTick)
        {
            return false;
        }

        if (!CombatTicks.IsReached(serverTick, endTick))
        {
            return true;
        }

        combatant.LockoutEndTick = null;
        return false;
    }

    private void EnterCombat(Combatant combatant, uint serverTick)
    {
        combatant.InCombatUntilTick = serverTick + Math.Max(1u, combatTimeoutTicks);
    }

    // Whether a combatant is in combat at the tick, also within the phase that put it there, before
    // its combat flag follows at the phase's end.
    private static bool IsInCombatAt(Combatant combatant, uint serverTick)
    {
        return combatant.IsAlive && !CombatTicks.IsReached(serverTick, combatant.InCombatUntilTick);
    }

    // A new committed item state can change the arrow count, so the owner state follows it.
    // A change of the item in any equipment slot also holds attacks for the lockout; arrow
    // count changes keep the same item and do not count. A committed state with the same
    // revision is the same state, so nothing is compared until the revision changes.
    private void TrackEquipmentChange(Combatant attacker, CharacterItemState itemState, uint serverTick)
    {
        if (itemState.ItemStateRevision == attacker.ObservedItemStateRevision)
        {
            return;
        }

        var firstObservation = attacker.ObservedItemStateRevision < 0;
        attacker.ObservedItemStateRevision = itemState.ItemStateRevision;
        attacker.MarkOwnerStateChanged();
        var signature = string.Join(
            "|",
            itemState.Equipment.Select(item => item.EquipmentSlotId + "=" + item.ItemInstanceId.ToString("N")));
        if (string.Equals(signature, attacker.EquipmentSignature, StringComparison.Ordinal))
        {
            return;
        }

        attacker.EquipmentSignature = signature;
        if (!firstObservation && lockoutTicks > 0)
        {
            attacker.LockoutEndTick = serverTick + lockoutTicks;
        }
    }

    // A new committed item state gives the stats and the Gear Power of its equipment, once per
    // revision. The owner's stat sheet is due when either changed, so it leaves with the owner
    // state that shows the new maximums.
    private void TrackStats(Combatant combatant, CharacterItemState itemState)
    {
        if (itemState.ItemStateRevision == combatant.StatsItemStateRevision)
        {
            return;
        }

        combatant.StatsItemStateRevision = itemState.ItemStateRevision;
        var stats = itemCatalog.ResolveStats(itemState);
        var sheetChanged = stats != combatant.Stats;
        sheetChanged |= combatant.ApplyGearPower(itemCatalog.ResolveGearPowerTenths(itemState));
        if (sheetChanged)
        {
            combatant.MarkCharacterStatsChanged();
        }

        ApplyStats(combatant, stats);
    }

    // New stats reach the viewers when the maximum health or the health changed, and the owner
    // when only its mana did.
    private static void ApplyStats(Combatant combatant, CombatStats stats)
    {
        switch (combatant.ApplyStats(stats))
        {
            case CombatantStatsChange.PublicState:
                combatant.MarkStateChanged();
                break;
            case CombatantStatsChange.OwnerState:
                combatant.MarkOwnerStateChanged();
                break;
        }
    }

    // The stats of the player's committed items, or the base stats before its items are known.
    private CombatStats ResolveStats(PlayerSimulationEntity player)
    {
        return TryGetItemState(player, out var itemState)
            ? itemCatalog.ResolveStats(itemState)
            : itemCatalog.BaseStats;
    }

    // The Gear Power of the player's committed items, or none before its items are known.
    private int ResolveGearPowerTenths(PlayerSimulationEntity player)
    {
        return TryGetItemState(player, out var itemState)
            ? itemCatalog.ResolveGearPowerTenths(itemState)
            : 0;
    }

    private void SetAttackStatus(Combatant attacker, RealtimeCombatAttackStatus status)
    {
        if (attacker.AttackStatus == status)
        {
            return;
        }

        attacker.AttackStatus = status;
        attacker.MarkOwnerStateChanged();
    }

    private void SendIntentResult(
        IRealtimePeerConnection peer,
        RealtimeCombatIntent intent,
        Combatant attacker,
        string? code,
        string? message)
    {
        sender.SendControl(peer, RealtimeProtocol.EncodeCombatIntentResult(new RealtimeCombatIntentResult(
            intent.OperationId,
            intent.Kind,
            code is null,
            attacker.IsAlive ? attacker.TargetEntityId : 0,
            code is null ? null : new RealtimeError(code, message!))));
    }

    private void OnOwnerStateChanged(PlayerCombatSession combatSession)
    {
        if (entityRegistry.TryGetPlayerByCharacterId(combatSession.Session.CharacterId, out var entity)
            && combatants.TryGet(entity!.NetworkEntityId, out var combatant))
        {
            combatant.MarkOwnerStateChanged();
        }
    }

    // Mobs that a rejoining character tagged before stay its own under its new entity.
    private void RetagMobsOf(PlayerSimulationEntity entity)
    {
        combatants.CopyTo(retagBuffer);
        foreach (var mob in retagBuffer)
        {
            if (mob.Kind == CombatantKind.Mob && mob.TagCharacterId == entity.Session.CharacterId)
            {
                mob.RetagEntity(entity.NetworkEntityId);
            }
        }
    }

    // Tells the corpse's owner, while connected, which quest items it holds for them.
    private void OnQuestDropsPlaced(MobCorpseQuestDrops placed)
    {
        if (!entityRegistry.TryGetPlayerByCharacterId(placed.OwnerCharacterId, out var entity)
            || !connectionBindings.TryGetConnectionId(entity!.NetworkEntityId, out var connectionId)
            || !peers.TryGetContext(connectionId, out var context)
            || !peers.TryGetCurrentPeer(context, out var peer))
        {
            return;
        }

        foreach (var drop in placed.Drops)
        {
            sender.SendControl(peer, RealtimeProtocol.EncodeQuestDropInCorpse(new RealtimeQuestDropInCorpse(
                placed.CorpseId,
                placed.SourceActorDefinitionId,
                drop.QuestId,
                drop.DefinitionId,
                drop.Quantity)));
        }
    }

    private void OnMobRespawned(WorldActorRuntimeState actor)
    {
        TryRegisterMob(actor);
        presence.TrackSpawnedWorldActor(actor);
        metrics?.SetActiveCombatants(combatants.Count);
    }

    private void TryRegisterMob(WorldActorRuntimeState actor)
    {
        var definition = actor.Definition;
        if (!string.Equals(definition.Kind, WorldActorKindIds.Mob, StringComparison.Ordinal)
            || !string.Equals(definition.DamagePolicy, WorldActorDamagePolicyIds.Damageable, StringComparison.Ordinal)
            || string.IsNullOrEmpty(definition.CombatProfileId)
            || !combatProfiles.TryGetValue(definition.CombatProfileId, out var profile)
            || combatants.TryGet(actor.NetworkEntityId, out _))
        {
            return;
        }

        var mob = Combatant.ForMob(
            actor,
            CombatStats.ForMob(profile),
            new CombatAttackProfile(
                profile.Id,
                profile.AttackStyle,
                profile.AttackDamageType,
                profile.MinimumDamage,
                profile.MaximumDamage,
                Math.Max(1u, CombatTicks.FromSeconds(profile.AttackIntervalSeconds, config.MovementSimulation.TickRateHz)),
                profile.AttackRange,
                0f,
                null,
                0),
            clock.ServerTick);
        combatants.Add(mob);
        mobs.Register(mob);
    }

    private SimulationDeathKillerRequest? KillerOf(Combatant dead)
    {
        if (!combatants.TryGet(dead.LastAttackerEntityId, out var killer) || killer.EntityId == dead.EntityId)
        {
            return null;
        }

        return killer.Kind == CombatantKind.Player
            ? new SimulationDeathKillerRequest("character", killer.Player!.Session.CharacterId.ToString("D"))
            : new SimulationDeathKillerRequest("mob", killer.Actor!.Definition.Id);
    }

    private CombatBounds BoundsOf(Combatant target)
    {
        if (target.Kind == CombatantKind.Player)
        {
            var collision = config.MovementSimulation.CharacterCollision;
            return CombatBounds.Capsule(target.Player!.Movement.State.Position, collision.Radius, collision.Height);
        }

        var actor = target.Actor!;
        var bounds = actor.Definition.InteractionBounds;
        return CombatBounds.Box(
            new SimulationVector3(actor.PositionX, actor.PositionY, actor.PositionZ),
            new SimulationVector3(actor.BoundsCenterX, actor.BoundsCenterY, actor.BoundsCenterZ),
            new SimulationVector3(bounds.SizeX, bounds.SizeY, bounds.SizeZ));
    }

    private bool TryGetItemState(PlayerSimulationEntity player, out CharacterItemState itemState)
    {
        if (itemStateStore.TryGetItemState(
                player.Session.CharacterId,
                player.Session.SimulationSessionId,
                out var state))
        {
            itemState = state!;
            return true;
        }

        itemState = null!;
        return false;
    }

    private readonly record struct Projectile(
        ulong AttackerEntityId,
        Guid? AttackerCharacterId,
        ulong TargetEntityId,
        CombatStrike Strike);
}
