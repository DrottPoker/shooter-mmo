using Microsoft.Extensions.DependencyInjection;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Realtime;

// What combat needs beyond the realtime services. The item catalog always carries its stat
// catalog, which gives every character its stats. The worker always loads the ability catalog;
// without one, as in tests that leave it out, no ability exists. The ability and action bars are
// the stores that the join fills; without one, combat keeps an empty store of its own, and no bar
// holds anything. Time paces the repeat of a bar change, the system clock unless a test sets one.
internal sealed record CombatDependencies(
    CombatRules Rules,
    ItemCatalogRuntimeDocument ItemCatalog,
    WorldActorRuntime? WorldActors,
    GameServiceClient? GameServiceClient,
    MobCorpseLifecycleService? MobCorpses,
    CombatMetrics? Metrics,
    ICombatRandom? Random = null,
    AbilityCatalogRuntimeDocument? Abilities = null,
    CharacterAbilityBarStore? AbilityBars = null,
    CharacterActionBarStore? ActionBars = null,
    TimeProvider? Time = null)
{
    // Combat with the default rules, the given item catalog, no Mobs, and no GameService.
    public static CombatDependencies CreateDefault(ItemCatalogRuntimeDocument itemCatalog)
    {
        return new CombatDependencies(CombatRules.Default, itemCatalog, null, null, null, null);
    }

    // Combat draws from a random source seeded per worker runtime unless the host provides one.
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton(provider => new CombatDependencies(
            provider.GetRequiredService<CombatRules>(),
            provider.GetRequiredService<ItemCatalogRuntimeDocument>(),
            provider.GetRequiredService<WorldActorRuntime>(),
            provider.GetRequiredService<GameServiceClient>(),
            provider.GetRequiredService<MobCorpseLifecycleService>(),
            provider.GetRequiredService<CombatMetrics>(),
            provider.GetService<ICombatRandom>(),
            provider.GetRequiredService<AbilityCatalogRuntimeDocument>(),
            provider.GetRequiredService<CharacterAbilityBarStore>(),
            provider.GetRequiredService<CharacterActionBarStore>(),
            provider.GetService<TimeProvider>()));
    }
}

// The player combat authority: commits arrow batches, deaths, and kill credits, whose experience it
// applies to the progression, and gates the client operations of every other feature. Its own unit
// because those features need the gate before the combat simulation, which needs their corpse
// views and world actor timers, exists.
internal sealed class PlayerCombatFeature
{
    public PlayerCombatFeature(
        RealtimeCoreServices core,
        CombatDependencies dependencies,
        QuestProgressFeature quests,
        ProgressionFeature progression)
    {
        ArgumentNullException.ThrowIfNull(progression);
        var authority = new PlayerCombatAuthority(
            core.Config,
            dependencies.Rules,
            core.Clock,
            core.Peers,
            core.Sender,
            core.ItemStateStore,
            core.SessionStore,
            core.EntityRegistry,
            core.CarrySync,
            core.CorpseStore,
            core.AuthorityScheduler,
            core.Teardown,
            core.Bodies,
            core.SessionOperations,
            core.OperationTracker,
            new PlayerCombatAuthorityOperations(
                dependencies.GameServiceClient,
                core.Completions,
                core.Logger),
            dependencies.Metrics,
            core.Logger,
            core.GameServiceAvailability,
            quests.Executor,
            quests.Progress,
            progression.Replicator);
        Authority = authority;
        var completions = core.Completions;
        core.Registries.ShutdownSteps.AddAsync(
            RealtimeShutdownOrder.CombatFlush,
            "combat flush",
            () => authority.FlushOnShutdownAsync(completions.TakeFor(authority)));
    }

    public PlayerCombatAuthority Authority { get; }
}

// The combat simulation: combatants, attacks and impacts, Mob brains and movement, and Mob
// deaths with their corpses, respawns, and quest drops.
internal sealed class CombatFeature
{
    public CombatFeature(
        RealtimeCoreServices core,
        CombatDependencies dependencies,
        PlayerCombatFeature playerCombat,
        QuestProgressFeature quests,
        CorpseFeature corpses,
        WorldActorFeature worldActors,
        PartyRoster parties)
    {
        var combatants = new CombatantRegistry();
        var random = dependencies.Random
            ?? new SeededCombatRandom(core.WorkerIdentity?.RuntimeId.GetHashCode() ?? Environment.TickCount);
        var abilityCatalog = dependencies.Abilities ?? EmptyAbilityCatalog();
        var abilityBars = dependencies.AbilityBars ?? new CharacterAbilityBarStore(abilityCatalog);
        var actionBars = dependencies.ActionBars ?? new CharacterActionBarStore(abilityCatalog);
        var replicator = new CombatReplicator(
            core.Peers,
            core.Sender,
            core.ConnectionBindings,
            core.Presence,
            combatants,
            core.Clock,
            abilityBars,
            dependencies.Rules.HealthRegenerationPerSecond);

        // Presence sends a combatant's newest state to a viewer that missed it.
        core.Presence.EncodeCombatantState = replicator.EncodeState;
        core.Presence.EncodeIncludedTag = replicator.EncodeIncludedTag;
        MobDeaths = new MobDeathProcessor(
            core.Config,
            core.Clock,
            core.WorldActorStore,
            worldActors.Timers,
            dependencies.WorldActors?.Catalog.LootProfiles ?? Array.Empty<WorldActorLootProfileDefinition>(),
            dependencies.WorldActors?.Catalog.RespawnProfiles ?? Array.Empty<WorldActorRespawnProfileDefinition>(),
            combatants,
            core.Presence,
            dependencies.MobCorpses,
            core.Completions,
            core.OperationTracker,
            random,
            core.Logger,
            core.GameServiceAvailability,
            quests.DropRoller);
        var lineOfSight = new CombatLineOfSight(core.CollisionWorld);
        Mobs = new MobSystem(
            core.Config,
            core.Clock,
            core.CollisionWorld,
            combatants,
            lineOfSight,
            core.Presence,
            dependencies.WorldActors,
            dependencies.Metrics,
            core.CollisionChunks);
        Combat = new CombatSystem(
            core.Config,
            dependencies.Rules,
            core.Clock,
            core.Peers,
            core.Sender,
            core.ItemStateStore,
            core.EntityRegistry,
            core.ConnectionBindings,
            core.Presence,
            core.Relocation,
            core.WorldActorStore,
            dependencies.WorldActors?.Catalog.CombatProfiles ?? Array.Empty<WorldActorCombatProfileDefinition>(),
            combatants,
            replicator,
            playerCombat.Authority,
            MobDeaths,
            Mobs,
            new CombatItemCatalog(dependencies.ItemCatalog, core.Config.MovementSimulation.TickRateHz),
            abilityCatalog,
            abilityBars,
            lineOfSight,
            random,
            core.ShardRules,
            core.CorpseViewers,
            corpses.Views,
            core.CollisionWorld,
            core.Bodies,
            parties,
            dependencies.Metrics)
        {
            CloseWorldInteraction = worldActors.Interactions.CloseForPeer
        };

        CombatSystem.AddRoute(core.Registries.Routes, Combat.HandleIntent);
        CombatSystem.AddAbilityRoute(core.Registries.Routes, Combat.HandleAbilityIntent);
        AbilityBars = new AbilityBarIntentHandler(
            core.Peers,
            core.Sender,
            abilityBars,
            core.OperationTracker,
            core.Completions,
            core.Teardown,
            core.CompletionTargets,
            dependencies.GameServiceClient,
            core.Logger,
            core.GameServiceAvailability,
            dependencies.Time);
        AbilityBarIntentHandler.AddRoute(core.Registries.Routes, AbilityBars.HandleIntent);
        ActionBars = new ActionBarIntentHandler(
            core.Peers,
            core.Sender,
            actionBars,
            core.OperationTracker,
            core.Completions,
            core.Teardown,
            core.CompletionTargets,
            dependencies.GameServiceClient,
            core.Logger,
            core.GameServiceAvailability,
            dependencies.Time);
        ActionBarIntentHandler.AddRoute(core.Registries.Routes, ActionBars.HandleIntent);
        Mobs.AddTickPhase(core.Registries.TickPhases);
        Combat.AddTickPhase(core.Registries.TickPhases);
        var hooks = core.Registries.Hooks;
        hooks.AddSpawnSent(replicator.OnSpawnSent);
        hooks.AddPlayerRemoved(Combat.OnPlayerEntityRemoved);
        hooks.AddPlayerJoined(Combat.OnPlayerJoined);
        hooks.AddPlayerJoined(AbilityBars.OnPlayerJoined);
        hooks.AddPlayerJoined(ActionBars.OnPlayerJoined);
        hooks.AddConnectionEnded(Combat.OnConnectionEnded);
        hooks.AddPlayerChangedPlace(Combat.OnPlayerChangedPlace);
        core.Registries.ShutdownSteps.Add(RealtimeShutdownOrder.Combat, "combat", Combat.Clear);
    }

    public CombatSystem Combat { get; }

    public MobSystem Mobs { get; }

    public MobDeathProcessor MobDeaths { get; }

    public AbilityBarIntentHandler AbilityBars { get; }

    public ActionBarIntentHandler ActionBars { get; }

    private static AbilityCatalogRuntimeDocument EmptyAbilityCatalog()
    {
        return new AbilityCatalogRuntimeDocument
        {
            FormatVersion = AbilityCatalogFormat.Version,
            CatalogId = "empty",
            Revision = string.Empty,
            GlobalCooldownSeconds = 0f,
            Abilities = [],
            Consumables = []
        };
    }
}
