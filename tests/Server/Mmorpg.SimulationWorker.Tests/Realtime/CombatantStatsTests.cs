using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A combatant's stats follow its gear: the maximum health and mana follow the equipped items,
// the owner and the viewers see the maximum health change, equipping never heals, a respawn after
// the gear went to the corpse fills to the base maximums, and a Mob keeps its profile's health.
public sealed class CombatantStatsTests
{
    [Fact]
    public void EquippingHealthRaisesTheMaximumThatOwnerAndViewersSeeAndLeavesTheHealth()
    {
        using var fixture = new CombatTickFixture(TestRules(), TestCatalog());
        var wearer = fixture.Join(1, "Jerkin Wearer");
        var viewer = fixture.Join(2, "Jerkin Viewer");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.Equal((100, 100), (viewer.StatesOf(wearer.EntityId)[^1].Health, viewer.StatesOf(wearer.EntityId)[^1].MaximumHealth));

        Commit(fixture, wearer, 2, JerkinEquipped());
        fixture.RunTick();

        var combatant = fixture.CombatantOf(wearer);
        Assert.Equal((100, 110, 4), (combatant.Health, combatant.MaximumHealth, combatant.Stats.Armor));
        var owner = wearer.OwnerStates()[^1];
        Assert.Equal((100, 110), (owner.Health, owner.MaximumHealth));
        var seen = viewer.StatesOf(wearer.EntityId)[^1];
        Assert.Equal((100, 110), (seen.Health, seen.MaximumHealth));
        Assert.Equal(0, fixture.LoopGuard.TotalFailures);
    }

    // Taking the jerkin off lowers the health to the new maximum, and putting it on again gives
    // the maximum back but not the health, so a swap of gear never heals.
    [Fact]
    public void UnequippingLowersTheHealthToTheNewMaximumAndEquippingAgainNeverHeals()
    {
        using var fixture = new CombatTickFixture(TestRules(), TestCatalog());
        var wearer = fixture.Join(1, "Swapping Wearer", JerkinEquipped());
        var viewer = fixture.Join(2, "Swapping Viewer");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.Equal((110, 110), Vitals(fixture.CombatantOf(wearer)));

        Commit(fixture, wearer, 2);
        fixture.RunTick();

        Assert.Equal((100, 100), Vitals(fixture.CombatantOf(wearer)));
        Assert.Equal((100, 100), (wearer.OwnerStates()[^1].Health, wearer.OwnerStates()[^1].MaximumHealth));
        Assert.Equal((100, 100), (viewer.StatesOf(wearer.EntityId)[^1].Health, viewer.StatesOf(wearer.EntityId)[^1].MaximumHealth));

        Commit(fixture, wearer, 3, JerkinEquipped());
        fixture.RunTick();

        Assert.Equal((100, 110), Vitals(fixture.CombatantOf(wearer)));
        Assert.Equal((100, 110), (viewer.StatesOf(wearer.EntityId)[^1].Health, viewer.StatesOf(wearer.EntityId)[^1].MaximumHealth));
    }

    // Mana is owner-only state, so a change of only the mana and its maximum sends the viewers
    // nothing.
    [Fact]
    public void AChangeOfOnlyTheManaReachesTheOwnerAlone()
    {
        using var fixture = new CombatTickFixture(TestRules(), TestCatalog());
        var wearer = fixture.Join(1, "Hood Wearer", HoodEquipped());
        var viewer = fixture.Join(2, "Hood Viewer");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.Equal((105, 105), (wearer.OwnerStates()[^1].Mana, wearer.OwnerStates()[^1].MaximumMana));
        var viewerStates = viewer.StatesOf(wearer.EntityId).Count;
        var ownerStates = wearer.OwnerStates().Count;

        Commit(fixture, wearer, 2);
        fixture.RunTick();

        Assert.Equal((100, 100), (wearer.OwnerStates()[^1].Mana, wearer.OwnerStates()[^1].MaximumMana));
        Assert.True(wearer.OwnerStates().Count > ownerStates);
        Assert.Equal(viewerStates, viewer.StatesOf(wearer.EntityId).Count);
    }

    // The jerkin went to the corpse with the death, so the respawn fills to the base maximum and
    // never shows 110 on the way.
    [Fact]
    public async Task ACharacterThatDiedInItsGearRespawnsAtTheBaseMaximum()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            ItemCatalog = TestCatalog(minimumDamage: 500, maximumDamage: 500),
            CombatRules = TestRules(respawnSeconds: 0.5f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll()
        });
        var archer = harness.AddCharacter("Gear Breaker") with { Equipment = ArcherEquipment(50) };
        harness.GameService.AddCharacter(archer);
        var victim = harness.AddCharacter("Geared Victim") with { Equipment = [JerkinEquipped()] };
        harness.GameService.AddCharacter(victim);
        await harness.StartAsync();
        var archerClient = await harness.JoinAsync(archer);
        var victimClient = await harness.JoinAsync(victim);
        var victimEntityId = victimClient.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => States(archerClient).Any(value => value.EntityId == victimEntityId && value.MaximumHealth == 110),
            "the victim to appear in its jerkin");

        archerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), victimEntityId));

        await harness.PollUntilAsync(
            () => OwnerStates(victimClient).Any(value => value.LifeState == RealtimeCombatLifeState.Alive && value.LifeSequence == 2),
            "the victim to respawn");
        var respawned = OwnerStates(victimClient)
            .Where(value => value.LifeState == RealtimeCombatLifeState.Alive && value.LifeSequence == 2)
            .ToArray();
        Assert.All(respawned, value => Assert.Equal((100, 100), (value.Health, value.MaximumHealth)));
        await harness.PollUntilAsync(
            () => States(archerClient).Any(value => value.EntityId == victimEntityId && value.LifeState == RealtimeCombatLifeState.Alive && value.Health == 100),
            "the respawned victim for the archer");
        Assert.DoesNotContain(
            States(archerClient).SkipWhile(value => value.EntityId != victimEntityId || value.LifeState != RealtimeCombatLifeState.Dead),
            value => value.EntityId == victimEntityId && value.LifeState == RealtimeCombatLifeState.Alive && value.MaximumHealth != 100);
    }

    // A Mob has its profile's health and nothing else, whatever gear the players around it wear.
    [Fact]
    public async Task AMobKeepsTheHealthOfItsProfile()
    {
        var document = WolfNextToTheSpawn(respawnSeconds: 30f);
        var definition = document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        var profile = document.Catalog.CombatProfiles.Single(value => value.Id == definition.CombatProfileId);
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            WorldActorDocument = document,
            ItemCatalog = TestCatalog(),
            CombatRules = TestRules()
        });
        var wearer = harness.AddCharacter("Wolf Watcher") with { Equipment = [JerkinEquipped()] };
        harness.GameService.AddCharacter(wearer);
        await harness.StartAsync();
        var client = await harness.JoinAsync(wearer);

        var wolf = await WaitForWolfAsync(harness, client);

        var state = States(client).Last(value => value.EntityId == wolf.EntityId);
        Assert.Equal((profile.MaximumHealth, profile.MaximumHealth), (state.Health, state.MaximumHealth));
        await harness.PollUntilAsync(() => OwnerStates(client).Any(), "the owner combat state");
        Assert.Equal(110, OwnerStates(client)[^1].MaximumHealth);
    }

    // The stats of a Mob are its profile's health and nothing else.
    [Fact]
    public void AMobsStatsAreItsHealthAlone()
    {
        Assert.Equal(new CombatStats(240, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), CombatStats.ForMob(240));
    }

    // A compiled profile without stats gives the health alone, so the Mobs of today fight as
    // before; one with stats gives each of them and still 0 for mana and the Power stats.
    [Fact]
    public void AMobsStatsComeFromItsCompiledProfile()
    {
        foreach (var profile in WorldActorTestData.CompileCatalog().CombatProfiles)
        {
            Assert.Empty(profile.Stats);
            Assert.Equal(CombatStats.ForMob(profile.MaximumHealth), CombatStats.ForMob(profile));
        }

        var elite = new WorldActorCombatProfileDefinition
        {
            Id = "mob.test",
            MaximumHealth = 125,
            Stats =
            [
                new ItemStatValueEntry { StatId = GearStatIds.CriticalChance, Value = 1 },
                new ItemStatValueEntry { StatId = GearStatIds.Armor, Value = 2 },
                new ItemStatValueEntry { StatId = GearStatIds.MagicDefense, Value = 3 },
                new ItemStatValueEntry { StatId = GearStatIds.Penetration, Value = 4 },
                new ItemStatValueEntry { StatId = GearStatIds.BlockChance, Value = 5 },
                new ItemStatValueEntry { StatId = GearStatIds.DodgeChance, Value = 6 }
            ]
        };

        Assert.Equal(new CombatStats(125, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6), CombatStats.ForMob(elite));
    }

    // GameService commits a new item state for the player, as an equip or unequip answer does.
    private static void Commit(CombatTickFixture fixture, CombatTickPlayer player, long revision, params SimulationEquippedItem[] equipment)
    {
        var session = player.Context.Session!;
        Assert.Equal(
            ItemStateApplyResult.Applied,
            fixture.ItemStates.ApplyCommitted(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterItemState.Create(new PlayerCarryState(revision, 0, 200), equipment),
                out _));
    }

    private static (int Health, int MaximumHealth) Vitals(Combatant combatant)
    {
        return (combatant.Health, combatant.MaximumHealth);
    }
}
