using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Actors;

namespace Mmorpg.SimulationWorker.Realtime;

internal enum CombatantKind
{
    Player,
    Mob
}

// Which state of a combatant new stats changed, so its replication follows.
internal enum CombatantStatsChange
{
    None,

    // Only the mana or the maximum mana, which the owner alone sees.
    OwnerState,

    // The maximum health or the health, which every viewer sees.
    PublicState
}

// The combat state of one player entity or Mob actor. Loop-confined; only the combat
// system and the Mob brains change it, and every change that clients see advances a
// revision.
//
// A tick field is compared with the server tick across the wrap, so a tick more than 2^31 ticks
// away reads as the wrong side. No field holds 0 as a sentinel for that reason: the timers start
// at the tick the combatant was created, which every comparison reads as reached, and a lockout
// that does not hold is null. The timers that are not set again on every use, the regeneration
// and the line of sight check, live as long as their entity, far shorter than the 2^31 ticks,
// over two years at 30 Hz, they would need to age past the wrap.
internal sealed class Combatant
{
    private Combatant(ulong entityId, CombatantKind kind, CombatStats stats, uint createdTick)
    {
        ArgumentNullException.ThrowIfNull(stats);
        EntityId = entityId;
        Kind = kind;
        Stats = stats;
        Health = stats.MaximumHealth;
        Mana = stats.MaximumMana;
        NextAttackTick = createdTick;
        OffHandNextAttackTick = createdTick;
        InCombatUntilTick = createdTick;
        NextRegenerationTick = createdTick;
        NextLineOfSightCheckTick = createdTick;
    }

    public ulong EntityId { get; }

    public CombatantKind Kind { get; }

    // The stats the maximum health and mana follow; a player's change with its equipped items.
    public CombatStats Stats { get; private set; }

    public int Health { get; set; }

    public int MaximumHealth => Stats.MaximumHealth;

    // The mana a player's magic attacks spend. Only the owner sees it; a Mob has none.
    public int Mana { get; set; }

    public int MaximumMana => Stats.MaximumMana;

    public RealtimeCombatLifeState LifeState { get; set; } = RealtimeCombatLifeState.Alive;

    public bool IsAlive => LifeState == RealtimeCombatLifeState.Alive;

    public ulong TargetEntityId { get; set; }

    // The first tick at which the next attack may start.
    public uint NextAttackTick { get; set; }

    // The same for the off-hand weapon of a player who wields two.
    public uint OffHandNextAttackTick { get; set; }

    // The player's attacking began or was interrupted since its main hand last started an
    // attack, so that start sets the off hand half an interval behind it again.
    public bool OffHandStaggerDue { get; set; } = true;

    // The player's attack that started and has not released yet, while its windup lasts.
    public PendingAttack? Pending { get; set; }

    // The player's ability cast that started and has neither released nor been cancelled.
    public ActiveCast? Cast { get; set; }

    // How many ability intents of the player arrived, so a use that waits for the global cooldown
    // knows whether a newer one replaced it.
    public long AbilityIntentCount { get; set; }

    // The combatant counts as in combat until this tick.
    public uint InCombatUntilTick { get; set; }

    public bool InCombat { get; set; }

    // The revision of the public combatant state; clients drop older ones.
    public long StateRevision { get; private set; } = 1;

    public bool StateChanged { get; private set; } = true;

    // The life state and the target of the last state the viewers got, so a change of the life
    // state reaches every viewer at once and a new target brings its viewer what it missed.
    public RealtimeCombatLifeState ReplicatedLifeState { get; set; } = RealtimeCombatLifeState.Alive;

    public ulong ReplicatedTargetEntityId { get; set; }

    // The attacker whose hit reduced the health to 0, for the death event and the corpse.
    public ulong LastAttackerEntityId { get; set; }

    // A player entity and the peer that controls it.
    public PlayerSimulationEntity? Player { get; private init; }

    // A Mob actor and its attack.
    public WorldActorRuntimeState? Actor { get; private init; }

    public CombatAttackProfile? MobAttack { get; private init; }

    // Damage dealt to a Mob by attacker, which a threat table replaces later. An attacker whose
    // attacks the Mob only dodged stands in it with 0.
    public Dictionary<ulong, long> DamageLedger { get; } = [];

    // The tagger's entity can change without changing the original seats.
    public ulong TagEntityId { get; private set; }

    public Guid TagCharacterId { get; private set; }

    public PartyTag? PartyTag { get; private set; }

    public bool IncludesViewer(Guid characterId) =>
        TagEntityId != 0 && (TagCharacterId == characterId || PartyTag?.Contains(characterId) == true);

    public HashSet<Guid> Healers { get; } = [];

    // Every character whose hit damaged a Mob with contributor credit in this fight.
    public HashSet<Guid> Contributors { get; } = [];

    // Owner-only state of a player.
    public long OwnerStateRevision { get; private set; } = 1;

    public bool OwnerStateChanged { get; private set; } = true;

    // The Gear Power of a player's equipped items in tenths, which its owner's stat sheet shows.
    public int GearPowerTenths { get; private set; }

    // The owner's stat sheet, its stats and Gear Power, is due at the next flush.
    public bool CharacterStatsChanged { get; private set; }

    // A player's ability cooldowns; a Mob has none.
    public AbilityCooldowns? AbilityCooldowns { get; private init; }

    // The owner's ability state, its global cooldown and running ability cooldowns, is due at the
    // next flush.
    public bool AbilityStateChanged { get; private set; }

    public RealtimeCombatAttackStatus AttackStatus { get; set; } = RealtimeCombatAttackStatus.Idle;

    // Attacks and abilities wait until this tick after the item in an equipment slot changed;
    // null when no lockout holds. The combat phase clears it once reached, so it never ages.
    public uint? LockoutEndTick { get; set; }

    // The occupant of every equipment slot at the last observed item state, to detect a change.
    public string EquipmentSignature { get; set; } = string.Empty;

    // The item-state revision the owner state and the equipment signature last reflected.
    public long ObservedItemStateRevision { get; set; } = -1;

    // The item-state revision the stats were last resolved from, also while the player is dead.
    public long StatsItemStateRevision { get; set; } = -1;

    public uint LifeSequence { get; set; }

    public bool FallsForward { get; set; }

    // The tick a dead player may respawn from; only read while it is dead, and set by its death.
    public uint RespawnTick { get; set; }

    // The tick of the next health and mana regeneration step while either is missing out of
    // combat; viewers learn it from the state.
    public uint NextRegenerationTick { get; set; }

    // The tick at which line of sight to the current target is checked again.
    public uint NextLineOfSightCheckTick { get; set; }

    public bool LastLineOfSight { get; set; } = true;

    public ulong LineOfSightTargetEntityId { get; set; }

    // A development admin made the player's hits leave its health as it is.
    public bool AdminInvulnerable { get; set; }

    public static Combatant ForPlayer(PlayerSimulationEntity player, CombatStats stats, uint createdTick)
    {
        ArgumentNullException.ThrowIfNull(player);
        return new Combatant(player.NetworkEntityId, CombatantKind.Player, stats, createdTick)
        {
            Player = player,
            AbilityCooldowns = new AbilityCooldowns()
        };
    }

    public static Combatant ForMob(WorldActorRuntimeState actor, CombatStats stats, CombatAttackProfile attack, uint createdTick)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(attack);
        return new Combatant(actor.NetworkEntityId, CombatantKind.Mob, stats, createdTick)
        {
            Actor = actor,
            MobAttack = attack
        };
    }

    // Takes new stats and lowers the health and mana to the new maximums, never raises them, so
    // equipping never heals and a swap of gear gives nothing; a dead combatant keeps health 0.
    // Says which state changed: the public one for the maximum health or the health, which
    // viewers see, otherwise the owner's for the mana or its maximum.
    public CombatantStatsChange ApplyStats(CombatStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        if (stats == Stats)
        {
            return CombatantStatsChange.None;
        }

        var previous = Stats;
        var previousHealth = Health;
        var previousMana = Mana;
        Stats = stats;
        Health = Math.Min(Health, stats.MaximumHealth);
        Mana = Math.Min(Mana, stats.MaximumMana);
        if (previous.MaximumHealth != stats.MaximumHealth || previousHealth != Health)
        {
            return CombatantStatsChange.PublicState;
        }

        return previous.MaximumMana != stats.MaximumMana || previousMana != Mana
            ? CombatantStatsChange.OwnerState
            : CombatantStatsChange.None;
    }

    // Takes a new Gear Power and says whether it changed.
    public bool ApplyGearPower(int gearPowerTenths)
    {
        if (gearPowerTenths == GearPowerTenths)
        {
            return false;
        }

        GearPowerTenths = gearPowerTenths;
        return true;
    }

    // Only a player has an owner who sees its stat sheet.
    public void MarkCharacterStatsChanged()
    {
        if (Kind == CombatantKind.Player)
        {
            CharacterStatsChanged = true;
        }
    }

    // Only a player has an owner who sees its ability cooldowns.
    public void MarkAbilityStateChanged()
    {
        if (Kind == CombatantKind.Player)
        {
            AbilityStateChanged = true;
        }
    }

    public void MarkStateChanged()
    {
        StateRevision++;
        StateChanged = true;
        MarkOwnerStateChanged();
    }

    public void MarkOwnerStateChanged()
    {
        if (Kind != CombatantKind.Player)
        {
            return;
        }

        OwnerStateRevision++;
        OwnerStateChanged = true;
    }

    public void ClearChanges()
    {
        StateChanged = false;
        OwnerStateChanged = false;
        CharacterStatsChanged = false;
        AbilityStateChanged = false;
    }

    // The first player to damage an untagged Mob tags it.
    public void Tag(ulong entityId, Guid characterId, Party? party)
    {
        if (TagEntityId != 0)
        {
            return;
        }

        TagEntityId = entityId;
        TagCharacterId = characterId;
        PartyTag = party is null ? null : new PartyTag(party);
        MarkStateChanged();
    }

    // The tagger rejoined with a new entity, so viewers keep seeing the Mob as its.
    public void RetagEntity(ulong entityId)
    {
        if (TagEntityId == 0 || TagEntityId == entityId)
        {
            return;
        }

        TagEntityId = entityId;
        MarkStateChanged();
    }

    // The fight ended, so no one owns the Mob any more.
    public void ClearCredit()
    {
        Contributors.Clear();
        Healers.Clear();
        PartyTag = null;
        if (TagEntityId == 0)
        {
            return;
        }

        TagEntityId = 0;
        TagCharacterId = Guid.Empty;
        MarkStateChanged();
    }

    // The state viewers receive at the server tick. A living player out of combat below its
    // maximum health names its regeneration, so viewers follow every step by
    // RealtimeCombatHealth without a new state: the next step's tick, or the current tick when
    // that step is already due.
    public RealtimeCombatantState ToState(uint serverTick, int healthRegenerationPerSecond, bool tagIncludesViewer = false)
    {
        var regenerates = Kind == CombatantKind.Player
            && IsAlive
            && !InCombat
            && Health < MaximumHealth
            && healthRegenerationPerSecond > 0;
        var regenerationTick = !regenerates
            ? 0u
            : CombatTicks.IsReached(serverTick, NextRegenerationTick) ? serverTick : NextRegenerationTick;
        return new RealtimeCombatantState(
            EntityId,
            StateRevision,
            Health,
            MaximumHealth,
            LifeState,
            InCombat,
            IsAlive ? TargetEntityId : 0,
            TagEntityId,
            regenerates ? healthRegenerationPerSecond : 0,
            regenerationTick,
            tagIncludesViewer,
            FallsForward);
    }
}

// An attack in its windup: whom it is for, when it started, when it releases, its style, and
// whether the off hand makes it. Both ticks come from the tick it started and live only through
// the windup, so they never age.
internal readonly record struct PendingAttack(
    ulong TargetEntityId,
    uint StartTick,
    uint ReleaseTick,
    string CombatStyle,
    bool OffHand);

// An ability's cast: the ability, the entity it is cast on, which may differ from the attack
// target, the tick it started, the tick it releases, and where the caster stood at the start, so
// a move between two combat phases cancels it too, and the equipment it started with, so a
// change cancels it without a lockout as well. Both ticks live only through the cast, so they
// never age.
internal readonly record struct ActiveCast(
    AbilityDefinition Ability,
    ulong TargetEntityId,
    uint StartTick,
    uint ReleaseTick,
    SimulationVector3 Position,
    string EquipmentSignature);

// Every combatant by network entity id. Loop-confined.
internal sealed class CombatantRegistry
{
    private readonly Dictionary<ulong, Combatant> combatants = [];

    private readonly HashSet<Combatant> bosses = [];

    public int Count => combatants.Count;

    public int PlayerCount { get; private set; }

    public void Add(Combatant combatant)
    {
        ArgumentNullException.ThrowIfNull(combatant);
        combatants.Add(combatant.EntityId, combatant);
        if (combatant.Actor?.Definition.KillCredit == WorldActorKillCreditIds.Contributors)
        {
            bosses.Add(combatant);
        }

        if (combatant.Kind == CombatantKind.Player)
        {
            PlayerCount++;
        }
    }

    public bool TryGet(ulong entityId, out Combatant combatant)
    {
        return combatants.TryGetValue(entityId, out combatant!);
    }

    public bool Remove(ulong entityId, out Combatant combatant)
    {
        if (!combatants.Remove(entityId, out combatant!))
        {
            return false;
        }

        bosses.Remove(combatant);
        if (combatant.Kind == CombatantKind.Player)
        {
            PlayerCount--;
        }

        return true;
    }

    // Only direct damage qualifies the recipient. Healing another healer cannot chain credit.
    public void RecordHealing(Combatant healer, Combatant recipient)
    {
        if (healer.Player is null || recipient.Player is null || healer.EntityId == recipient.EntityId)
        {
            return;
        }

        foreach (var boss in bosses)
        {
            if (boss.IsAlive && boss.Contributors.Contains(recipient.Player.Session.CharacterId))
            {
                boss.Healers.Add(healer.Player.Session.CharacterId);
            }
        }
    }

    // Combatants in entity id order, so every tick is reproducible.
    public void CopyTo(List<Combatant> destination)
    {
        destination.Clear();
        destination.AddRange(combatants.Values);
        destination.Sort(static (left, right) => left.EntityId.CompareTo(right.EntityId));
    }

    // Every combatant that attacks the entity loses its target.
    public void ClearTargetsOn(ulong entityId)
    {
        foreach (var combatant in combatants.Values)
        {
            if (combatant.TargetEntityId == entityId)
            {
                combatant.TargetEntityId = 0;
                combatant.AttackStatus = RealtimeCombatAttackStatus.Idle;
                combatant.MarkStateChanged();
            }
        }
    }

    public void Clear()
    {
        combatants.Clear();
        bosses.Clear();
        PlayerCount = 0;
    }
}
