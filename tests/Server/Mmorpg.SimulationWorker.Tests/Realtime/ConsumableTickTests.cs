using System.Collections.Concurrent;
using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The use of a consumable tick by tick: a use is an item operation of the character's lane, which
// combat checks when it starts, GameService spends, and combat finishes when the spend committed:
// the cooldown group starts at once and the effects land in the next combat phase. The potions are
// the real catalog's: the healing potion heals 40, the mana potion restores 30 mana, and both share
// the potion group's 60 s cooldown, which is 1800 ticks at 30 ticks per second. Every character has
// 100 health and 100 mana.
public sealed class ConsumableTickTests
{
    private const string HealingPotion = "potion.minor_healing";
    private const string ManaPotion = "potion.minor_mana";
    private const string PotionGroup = "potion";
    private const string Mend = "ability.mend";
    private const uint PotionCooldown = 1800;

    // The spend commits with the worker's revision and the cooldown starts at once; the heal lands
    // in the next combat phase, restores at most the missing health, and Healed says so.
    [Fact]
    public async Task AHealingPotionHealsAtMostTheMissingHealthInTheNextCombatPhase()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 80;

        await UseAsync(fixture, player, HealingPotion);

        var request = Assert.Single(requests);
        Assert.Equal(("consume_carried_item", HealingPotion, 0L), (request.OperationKind, request.DefinitionId, request.ExpectedCharacterRevision));
        AssertSucceeded(player);
        var committed = fixture.ServerTick;
        Assert.Equal([(PotionGroup, committed + PotionCooldown)], Groups(combatant));
        Assert.Equal(80, combatant.Health);

        fixture.RunTick();

        Assert.Equal(100, combatant.Health);
        var healed = Assert.Single(AllEvents(player), value => value.Kind == RealtimeCombatEventKind.Healed);
        Assert.Equal(
            (player.EntityId, player.EntityId, 20, 100, string.Empty),
            (healed.SourceEntityId, healed.TargetEntityId, healed.Damage, healed.HealthAfter, healed.AbilityId));
        Assert.Equal(100, player.OwnerStates()[^1].Health);
    }

    // The mana potion restores mana up to the maximum and sends it in the owner's state, with no
    // combat event.
    [Theory]
    [InlineData(50, 80)]
    [InlineData(90, 100)]
    public async Task AManaPotionRestoresManaUpToTheMaximum(int manaBefore, int manaAfter)
    {
        using var fixture = Fixture();
        Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Mana = manaBefore;

        await UseAsync(fixture, player, ManaPotion);
        AssertSucceeded(player);
        fixture.RunTick();

        Assert.Equal(manaAfter, combatant.Mana);
        Assert.Equal(manaAfter, player.OwnerStates()[^1].Mana);
        Assert.Empty(AllEvents(player));
    }

    // Both potions share the potion group, whose cooldown reaches the owner's ability state and
    // refuses the other potion until it ended.
    [Fact]
    public async Task BothPotionsShareOneCooldownThatReachesTheOwnerAbilityState()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 50;
        combatant.Mana = 50;

        await UseAsync(fixture, player, HealingPotion);
        var end = fixture.ServerTick + PotionCooldown;
        fixture.RunTick();

        var state = player.AbilityStates()[^1];
        Assert.Equal([(PotionGroup, end)], state.ConsumableCooldowns.Select(value => (value.Group, value.EndTick)));
        Assert.Empty(state.Cooldowns);
        Assert.Equal(state.ServerTick, state.GlobalCooldownEndTick);

        await UseAsync(fixture, player, ManaPotion);
        AssertRefused(player, RealtimeConsumableErrorCodes.OnCooldown);
        Assert.Single(requests);
        Assert.Equal(50, combatant.Mana);
    }

    // A group cooldown is over at its end tick and is pruned.
    [Fact]
    public async Task ThePotionCooldownEndsAtItsEndTick()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 10;

        await UseAsync(fixture, player, HealingPotion);
        var end = fixture.ServerTick + PotionCooldown;
        RunTicks(fixture, (int)(end - fixture.ServerTick - 1));
        await UseAsync(fixture, player, HealingPotion);
        AssertRefused(player, RealtimeConsumableErrorCodes.OnCooldown);

        fixture.RunTick();
        Assert.Empty(combatant.AbilityCooldowns!.GroupEndTicks);
        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        Assert.Equal(2, requests.Count);
    }

    // The checks in their order: a dead character before an unknown item, an unknown item before
    // a use in flight, a use in flight before a running cooldown, and a running cooldown before a
    // use that would restore nothing. A refused use never reaches GameService and starts nothing.
    [Fact]
    public async Task TheChecksRefuseInTheirOrder()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        Assert.True(fixture.PlayerCombat.TryGet(player.Context.Session!.SimulationSessionId, out var combatSession));
        combatant.Health = 50;
        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        fixture.RunTick();
        Assert.Equal(90, combatant.Health);
        combatant.Health = 100;

        // Full health, on cooldown, in flight, unknown, and dead.
        await UseAsync(fixture, player, HealingPotion);
        AssertRefused(player, RealtimeConsumableErrorCodes.OnCooldown);
        combatSession.ConsumableUseInFlight = true;
        await UseAsync(fixture, player, HealingPotion);
        AssertRefused(player, RealtimeConsumableErrorCodes.Busy);
        await UseAsync(fixture, player, "test.bow");
        AssertRefused(player, RealtimeConsumableErrorCodes.Unknown);
        combatant.LifeState = RealtimeCombatLifeState.Dead;
        await UseAsync(fixture, player, "test.bow");
        AssertRefused(player, RealtimeCombatErrorCodes.CharacterDead);

        // A refusal leaves the mark of the use that holds it.
        Assert.True(combatSession.ConsumableUseInFlight);
        Assert.Single(requests);
    }

    // A use that would restore nothing is refused: a healing potion on full health, a mana potion
    // on full mana.
    [Theory]
    [InlineData(HealingPotion)]
    [InlineData(ManaPotion)]
    public async Task AUseThatWouldRestoreNothingIsRefused(string definitionId)
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);

        await UseAsync(fixture, player, definitionId);

        AssertRefused(player, RealtimeConsumableErrorCodes.NoEffect);
        Assert.Empty(requests);
        Assert.True(fixture.CombatantOf(player).AbilityCooldowns!.IsEmpty);
    }

    // GameService finds nothing carried: the use fails with its code, starts no cooldown, clears
    // the mark, and the next use reaches GameService again.
    [Fact]
    public async Task AFailedSpendStartsNoCooldownAndClearsTheMark()
    {
        using var fixture = Fixture();
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = (_, request, _) =>
        {
            requests.Enqueue(request);
            return Task.FromResult(ScriptedGameServiceHandler.Problem(
                HttpStatusCode.UnprocessableEntity,
                RealtimeConsumableErrorCodes.NotCarried,
                "The character carries no item of that definition."));
        };
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        Assert.True(fixture.PlayerCombat.TryGet(player.Context.Session!.SimulationSessionId, out var combatSession));
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        fixture.RunTick();

        var result = ItemResults(player)[^1];
        Assert.Equal((false, RealtimeConsumableErrorCodes.NotCarried, true), (result.Succeeded, result.Error?.Code, result.RequiresInventoryRefresh));
        Assert.False(combatSession.ConsumableUseInFlight);
        Assert.True(combatant.AbilityCooldowns!.IsEmpty);
        Assert.Equal(50, combatant.Health);
        await UseAsync(fixture, player, HealingPotion);
        Assert.Equal(2, requests.Count);
    }

    // A use is forwarded with the item-state revision that the worker holds, whatever the intent
    // named.
    [Fact]
    public async Task AUseIsForwardedWithTheWorkersRevision()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        fixture.CombatantOf(player).Health = 50;
        var session = player.Context.Session!;
        Assert.Equal(
            ItemStateApplyResult.Applied,
            fixture.ItemStates.ApplyCommitted(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterItemState.Create(new PlayerCarryState(5, 0, 200), []),
                out _));

        await UseAsync(fixture, player, HealingPotion);

        Assert.Equal(5L, Assert.Single(requests).ExpectedCharacterRevision);
        AssertSucceeded(player);
    }

    // A potion during a cast and its global cooldown leaves the cast running, the global
    // cooldown as it was, and the attack and the target alone.
    [Fact]
    public async Task APotionDuringACastLeavesTheCastAndTheGlobalCooldownAlone()
    {
        using var fixture = Fixture();
        Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 40;
        combatant.Mana = 50;
        fixture.SendAbilityIntent(player, new RealtimeAbilityIntent(Guid.NewGuid(), Mend, 0));
        fixture.RunTick();
        Assert.True(player.AbilityResults()[^1].Succeeded);
        var cast = combatant.Cast!.Value;
        var global = combatant.AbilityCooldowns!.GlobalEndTick;
        Assert.True(combatant.AbilityCooldowns.IsGlobalCooldownRunning(fixture.ServerTick));

        await UseAsync(fixture, player, ManaPotion);
        AssertSucceeded(player);
        fixture.RunTick();

        Assert.Equal(80, combatant.Mana);
        Assert.Equal(cast, combatant.Cast!.Value);
        Assert.Equal(global, combatant.AbilityCooldowns.GlobalEndTick);
        Assert.Equal(RealtimeCombatAttackStatus.Idle, combatant.AttackStatus);
        Assert.Equal(0UL, combatant.TargetEntityId);
    }

    // The equipment lockout holds abilities and attacks, not a potion.
    [Fact]
    public async Task APotionDuringTheEquipmentLockoutWorks()
    {
        using var fixture = Fixture();
        Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 40;
        combatant.LockoutEndTick = fixture.ServerTick + 300;

        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        fixture.RunTick();

        Assert.Equal(80, combatant.Health);
        Assert.Equal(fixture.ServerTick + 299, combatant.LockoutEndTick);
    }

    // The character dies between the commit and the combat phase: the potion stays spent, its
    // cooldown runs, and it heals nothing.
    [Fact]
    public async Task ADeathBeforeTheCombatPhaseGivesNoEffect()
    {
        using var fixture = Fixture();
        var requests = Answer(fixture);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 30;

        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        combatant.LifeState = RealtimeCombatLifeState.Dead;
        fixture.RunTick();

        Assert.Equal(30, combatant.Health);
        Assert.DoesNotContain(AllEvents(player), value => value.Kind == RealtimeCombatEventKind.Healed);
        Assert.Single(Groups(combatant));
        Assert.Single(requests);
    }

    // A second use that waits behind the first in the lane starts after the first committed, so
    // it sees the cooldown: no two uses ever both pass.
    [Fact]
    public async Task ASecondUseQueuedBehindTheFirstIsRefused()
    {
        using var fixture = Fixture();
        var gate = new TestGate();
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = async (_, request, _) =>
        {
            requests.Enqueue(request);
            await gate.WaitAsync();
            return ScriptedGameServiceHandler.CommittedItemOperation(request, request.ExpectedCharacterRevision + 1, 0, 200);
        };
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 20;
        combatant.Mana = 20;

        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, ManaPotion));
        await WaitUntilAsync(() => gate.HasEntered, "the first use to reach GameService");
        gate.Release();
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        fixture.RunTick();

        var results = ItemResults(player);
        Assert.Equal(
            [(true, (string?)null), (false, RealtimeConsumableErrorCodes.OnCooldown)],
            results.Select(value => (value.Succeeded, value.Error?.Code)));
        Assert.Single(requests);
        Assert.Equal((60, 20), (combatant.Health, combatant.Mana));
    }

    // A use refused at its start frees the lane, so the operation behind it starts.
    [Fact]
    public async Task TheLaneGoesOnAfterAUseRefusedAtItsStart()
    {
        using var fixture = Fixture();
        var gate = new TestGate();
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = async (_, request, _) =>
        {
            requests.Enqueue(request);
            if (requests.Count == 1)
            {
                await gate.WaitAsync();
            }

            return ScriptedGameServiceHandler.CommittedItemOperation(request, request.ExpectedCharacterRevision + 1, 0, 200);
        };
        var player = Player(fixture);
        fixture.CombatantOf(player).Health = 20;

        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, "test.bow"));
        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateDestroy(Guid.NewGuid(), 1, Guid.NewGuid(), 1));
        await WaitUntilAsync(() => gate.HasEntered, "the first use to reach GameService");
        gate.Release();
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        Assert.Equal(
            [(RealtimeItemOperationKind.Use, true, (string?)null),
                (RealtimeItemOperationKind.Use, false, RealtimeConsumableErrorCodes.Unknown),
                (RealtimeItemOperationKind.Destroy, true, null)],
            ItemResults(player).Select(value => (value.OperationKind, value.Succeeded, value.Error?.Code)));
        Assert.Equal(["consume_carried_item", "destroy"], requests.Select(value => value.OperationKind));
    }

    // An answer that may hide a commit asks again with the same operation id, whose stored result
    // GameService replays, so the committed potion gives its effect and its cooldown.
    [Fact]
    public async Task AnUncertainAnswerAsksAgainWithTheSameOperationId()
    {
        using var fixture = Fixture();
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = (_, request, _) =>
        {
            requests.Enqueue(request);
            return Task.FromResult(requests.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : ScriptedGameServiceHandler.CommittedItemOperation(request, request.ExpectedCharacterRevision + 1, 0, 200));
        };
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        fixture.RunTick();

        Assert.Equal(2, requests.Count);
        Assert.Single(requests.Select(request => request.OperationId).Distinct());
        Assert.Equal(90, combatant.Health);
        Assert.Single(Groups(combatant));
    }

    // Three uncertain answers end the use as not committed, with the refresh that shows whether the
    // potion went; no cooldown starts and the mark clears. Only a use asks again.
    [Fact]
    public async Task AUseGivesUpAfterThreeUncertainAnswers()
    {
        using var fixture = Fixture();
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = (_, request, _) =>
        {
            requests.Enqueue(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        };
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        Assert.True(fixture.PlayerCombat.TryGet(player.Context.Session!.SimulationSessionId, out var combatSession));
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        fixture.RunTick();

        Assert.Equal(SimulationItemInteractionService.MaximumUseAttempts, requests.Count);
        var result = ItemResults(player)[^1];
        Assert.Equal((false, true), (result.Succeeded, result.RequiresInventoryRefresh));
        Assert.False(combatSession.ConsumableUseInFlight);
        Assert.True(combatant.AbilityCooldowns!.IsEmpty);
        Assert.Equal(50, combatant.Health);

        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateDestroy(Guid.NewGuid(), 1, Guid.NewGuid(), 1));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        Assert.Equal(SimulationItemInteractionService.MaximumUseAttempts + 1, requests.Count);
    }

    // A server error with a Problem body may hide a commit as well as a bare one: three of them end
    // the use as uncertain, with the refresh, no cooldown, and no effect.
    [Fact]
    public async Task AUseGivesUpAfterThreeServerErrorsWithAProblemBody()
    {
        using var fixture = Fixture();
        var requests = Scripted(fixture, ServerError, ServerError, ServerError);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        Assert.True(fixture.PlayerCombat.TryGet(player.Context.Session!.SimulationSessionId, out var combatSession));
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        fixture.RunTick();

        Assert.Equal(SimulationItemInteractionService.MaximumUseAttempts, requests.Count);
        var result = ItemResults(player)[^1];
        Assert.Equal((false, "internal_server_error", true), (result.Succeeded, result.Error?.Code, result.RequiresInventoryRefresh));
        Assert.False(combatSession.ConsumableUseInFlight);
        Assert.True(combatant.AbilityCooldowns!.IsEmpty);
        Assert.Equal(50, combatant.Health);
    }

    // After an uncertain answer, a rollback for concurrent database work, such as a lock timeout
    // while the first attempt still commits, asks again too; the third call replays the commit, so
    // the potion gives its effect and its cooldown.
    [Fact]
    public async Task ARollbackAfterAnUncertainAnswerAsksAgain()
    {
        using var fixture = Fixture();
        var requests = Scripted(fixture, Unavailable, RolledBack, Committed);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        AssertSucceeded(player);
        fixture.RunTick();

        Assert.Equal(3, requests.Count);
        Assert.Single(requests.Select(request => request.OperationId).Distinct());
        Assert.Equal(90, combatant.Health);
        Assert.Single(Groups(combatant));
    }

    // An uncertain answer and two rollbacks use up the calls, and the first attempt may still
    // have committed: the use is uncertain, with the refresh, no cooldown, and no effect.
    [Fact]
    public async Task RollbacksAfterAnUncertainAnswerLeaveTheUseUncertain()
    {
        using var fixture = Fixture();
        var requests = Scripted(fixture, Unavailable, RolledBack, RolledBack);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        Assert.True(fixture.PlayerCombat.TryGet(player.Context.Session!.SimulationSessionId, out var combatSession));
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        fixture.RunTick();

        Assert.Equal(3, requests.Count);
        var result = ItemResults(player)[^1];
        Assert.Equal((false, "item_transaction_timeout", true), (result.Succeeded, result.Error?.Code, result.RequiresInventoryRefresh));
        Assert.False(combatSession.ConsumableUseInFlight);
        Assert.True(combatant.AbilityCooldowns!.IsEmpty);
        Assert.Equal(50, combatant.Health);
    }

    // A rollback as the first answer says that nothing committed: the use fails at once, without
    // the refresh.
    [Fact]
    public async Task ARollbackAsTheFirstAnswerIsFinal()
    {
        using var fixture = Fixture();
        var requests = Scripted(fixture, RolledBack, Committed);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 50;

        await UseAsync(fixture, player, HealingPotion);
        fixture.RunTick();

        Assert.Single(requests);
        var result = ItemResults(player)[^1];
        Assert.Equal((false, "item_transaction_timeout", false), (result.Succeeded, result.Error?.Code, result.RequiresInventoryRefresh));
        Assert.True(combatant.AbilityCooldowns!.IsEmpty);
        Assert.Equal(50, combatant.Health);
    }

    // A reconnect sends the owner's ability state again, with the potion group that still runs.
    [Fact]
    public async Task TheAbilityStateAfterAReconnectCarriesTheRunningGroup()
    {
        using var fixture = Fixture();
        Answer(fixture);
        var player = Player(fixture);
        fixture.CombatantOf(player).Health = 50;
        await UseAsync(fixture, player, HealingPotion);
        var end = fixture.ServerTick + PotionCooldown;
        RunTicks(fixture, 10);
        var states = player.AbilityStates().Count;

        fixture.Core.Registries.Hooks.RaisePlayerJoined(player.Context, player.Entity);
        fixture.RunTick();

        Assert.Equal(states + 1, player.AbilityStates().Count);
        var state = player.AbilityStates()[^1];
        Assert.Equal(fixture.ServerTick, state.ServerTick);
        Assert.Equal([(PotionGroup, end)], state.ConsumableCooldowns.Select(value => (value.Group, value.EndTick)));
    }

    // The character changes place inside the worker, here through a transition, while the spend is
    // on its way: the committed potion still gives its effect and its cooldown.
    [Fact]
    public async Task AChangeOfPlaceWhileTheSpendIsOnItsWayKeepsTheEffect()
    {
        using var fixture = Fixture();
        var gate = new TestGate();
        var requests = Gated(fixture, gate);
        var player = Player(fixture);
        var combatant = fixture.CombatantOf(player);
        combatant.Health = 50;

        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        await WaitUntilAsync(() => gate.HasEntered, "the use to reach GameService");
        var position = player.Entity.Movement.State;
        fixture.Core.Relocation.Move(
            player.Entity,
            PlayerMovementSimulation.CreateInitialState(
                fixture.Config.MovementSimulation,
                fixture.CollisionWorld,
                position.PositionX + 3f,
                0f,
                position.PositionZ,
                position.YawDegrees),
            "transition",
            throughTransition: true);
        fixture.RunTick();

        gate.Release();
        await WaitUntilAsync(() => fixture.Core.Completions.Count > 0, "the spend to commit");
        fixture.ProcessCompletions();
        fixture.RunTick();

        Assert.Single(requests);
        AssertSucceeded(player);
        Assert.Equal(90, combatant.Health);
        Assert.Single(Groups(combatant));
    }

    // Combat checks first that it holds the character: a session whose combatant left the
    // simulation is refused with combat_unavailable, also when the character died.
    [Fact]
    public void AUseOfACharacterThatCombatNoLongerHoldsIsRefusedBeforeTheDeadCheck()
    {
        using var fixture = Fixture();
        var player = Player(fixture);
        var session = player.Context.Session!;
        Assert.True(fixture.PlayerCombat.TryGet(session.SimulationSessionId, out var combatSession));
        combatSession.Death = new PlayerDeathAttempt(Guid.NewGuid(), null, 0f, 0f, 0f, 0f);
        Assert.Equal(RealtimeCombatErrorCodes.CharacterDead, fixture.Combat.CheckUse(combatSession, HealingPotion)?.Code);

        fixture.Combat.OnPlayerEntityRemoved(player.Context, session, player.EntityId);

        Assert.Equal(PlayerCombatAuthority.CombatUnavailableCode, fixture.Combat.CheckUse(combatSession, HealingPotion)?.Code);
    }

    // The character dies while the spend is on its way and is alive again when it commits: the
    // potion stays spent and its cooldown runs, but it restores nothing. Today the lane holds the
    // commit of the death, and so the respawn, behind the use, so the test brings the character
    // back itself; the rule holds whatever order the lane keeps.
    [Fact]
    public async Task ADeathAndRespawnWhileTheSpendIsOnItsWayVoidTheEffect()
    {
        using var fixture = KillerFixture();
        var gate = new TestGate();
        var requests = Gated(fixture, gate);
        var killer = fixture.Join(1, "Potion Killer", [.. CasterEquipment()]);
        var victim = fixture.Join(2, "Potion Drinker");
        fixture.Teleport(victim, 3f, 4f, 90f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        var combatant = fixture.CombatantOf(victim);
        combatant.Health = 50;

        fixture.SendItemIntent(victim, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        await WaitUntilAsync(() => gate.HasEntered, "the use to reach GameService");
        fixture.SendCombatIntent(killer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), victim.EntityId));
        RunUntil(fixture, () => !combatant.IsAlive, "the bolt to kill the drinker");
        combatant.LifeState = RealtimeCombatLifeState.Alive;
        combatant.Health = 50;

        gate.Release();
        await WaitUntilAsync(() => fixture.Core.Completions.Count > 0, "the spend to commit");
        fixture.ProcessCompletions();
        fixture.RunTick();

        Assert.Single(requests);
        Assert.Equal(50, combatant.Health);
        Assert.Single(Groups(combatant));
        Assert.DoesNotContain(AllEvents(victim), value => value.Kind == RealtimeCombatEventKind.Healed);
        Assert.True(fixture.PlayerCombat.TryGet(victim.Context.Session!.SimulationSessionId, out var combatSession));
        Assert.False(combatSession.ConsumableUseInFlight);
        Assert.False(combatSession.ConsumableUseVoided);
    }

    // The character dies while the spend is on its way and is still dead when it commits: the
    // cooldown runs and nothing is restored, also after the respawn.
    [Fact]
    public async Task ADeathWhileTheSpendIsOnItsWayGivesTheCooldownButNoEffect()
    {
        using var fixture = KillerFixture();
        var gate = new TestGate();
        var requests = Gated(fixture, gate);
        var killer = fixture.Join(1, "Potion Killer", [.. CasterEquipment()]);
        var victim = fixture.Join(2, "Potion Drinker");
        fixture.Teleport(victim, 3f, 4f, 90f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        var combatant = fixture.CombatantOf(victim);
        combatant.Health = 50;

        fixture.SendItemIntent(victim, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        await WaitUntilAsync(() => gate.HasEntered, "the use to reach GameService");
        fixture.SendCombatIntent(killer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), victim.EntityId));
        RunUntil(fixture, () => !combatant.IsAlive, "the bolt to kill the drinker");
        gate.Release();
        await RunUntilAsync(fixture, () => combatant.IsAlive, "the respawn");
        fixture.RunTick();

        Assert.Single(requests);
        Assert.Equal(combatant.MaximumHealth, combatant.Health);
        Assert.Single(Groups(combatant));
        Assert.DoesNotContain(AllEvents(victim), value => value.Kind == RealtimeCombatEventKind.Healed);
    }

    // A reconnect of the living character while the spend is on its way keeps the effect.
    [Fact]
    public async Task AReconnectWhileTheSpendIsOnItsWayKeepsTheEffect()
    {
        using var fixture = Fixture();
        var gate = new TestGate();
        var requests = Gated(fixture, gate);
        var player = Player(fixture);
        var session = player.Context.Session!;
        var entityId = player.EntityId;
        fixture.CombatantOf(player).Health = 50;
        fixture.GameService.OnConsume = (_, _) => Task.FromResult(
            Reconnect(fixture, session, -2f, 1f, health: 100, mana: 100, itemStateRevision: 0));

        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, HealingPotion));
        await WaitUntilAsync(() => gate.HasEntered, "the use to reach GameService");
        var (context, peer) = fixture.Connect(3);
        fixture.RequestJoin(context, peer, ReconnectTicket);
        await WaitUntilAsync(() => fixture.Core.Completions.Count == 1, "the reconnect's join");
        fixture.ProcessCompletions();
        Assert.Equal(entityId, JoinAccepted(peer).ControlledEntityId);

        gate.Release();
        await WaitUntilAsync(() => fixture.Core.Completions.Count > 0, "the spend to commit");
        fixture.ProcessCompletions();
        fixture.RunTick();

        Assert.Single(requests);
        Assert.True(fixture.Combat.TryGetPlayerCombatant(entityId, out var combatant));
        Assert.Equal(90, combatant.Health);
        Assert.Single(Groups(combatant));
    }

    // GameService holds every spend until the gate opens, then commits it at the next revision.
    private static ConcurrentQueue<SimulationItemOperationRequest> Gated(CombatTickFixture fixture, TestGate gate)
    {
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = async (_, request, _) =>
        {
            requests.Enqueue(request);
            await gate.WaitAsync();
            return ScriptedGameServiceHandler.CommittedItemOperation(request, request.ExpectedCharacterRevision + 1, 0, 200);
        };
        return requests;
    }

    // GameService answers the calls in turn with the given answers, and with the last one after
    // them, and keeps the requests.
    private static ConcurrentQueue<SimulationItemOperationRequest> Scripted(
        CombatTickFixture fixture,
        params Func<SimulationItemOperationRequest, HttpResponseMessage>[] answers)
    {
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = (_, request, _) =>
        {
            requests.Enqueue(request);
            return Task.FromResult(answers[Math.Min(requests.Count, answers.Length) - 1](request));
        };
        return requests;
    }

    // A server error whose Problem body names its code.
    private static HttpResponseMessage ServerError(SimulationItemOperationRequest _)
    {
        return ScriptedGameServiceHandler.Problem(
            HttpStatusCode.InternalServerError,
            "internal_server_error",
            "An unexpected error occurred.");
    }

    // A bare 503, as from a proxy in front of GameService.
    private static HttpResponseMessage Unavailable(SimulationItemOperationRequest _)
    {
        return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
    }

    // The item kernel rolled the transaction back for concurrent database work.
    private static HttpResponseMessage RolledBack(SimulationItemOperationRequest _)
    {
        return ScriptedGameServiceHandler.Problem(
            HttpStatusCode.Conflict,
            "item_transaction_timeout",
            "The item transaction timed out.");
    }

    private static HttpResponseMessage Committed(SimulationItemOperationRequest request)
    {
        return ScriptedGameServiceHandler.CommittedItemOperation(request, request.ExpectedCharacterRevision + 1, 0, 200);
    }

    // A killer whose every bolt kills.
    private static CombatTickFixture KillerFixture()
    {
        return new CombatTickFixture(
            TestRules(),
            TestCatalog(minimumDamage: 500, maximumDamage: 500),
            sessions: true,
            abilities: AbilityCatalogTestData.Compile());
    }

    private static CombatTickFixture Fixture()
    {
        var fixture = new CombatTickFixture(
            TestRules(),
            TestCatalog(),
            sessions: true,
            abilities: AbilityCatalogTestData.Compile());
        Assert.Equal(30, fixture.TickRateHz);
        return fixture;
    }

    // GameService commits every spend at the next revision and keeps the requests.
    private static ConcurrentQueue<SimulationItemOperationRequest> Answer(CombatTickFixture fixture)
    {
        var requests = new ConcurrentQueue<SimulationItemOperationRequest>();
        fixture.GameService.OnItemOperation = (_, request, _) =>
        {
            requests.Enqueue(request);
            return Task.FromResult(ScriptedGameServiceHandler.CommittedItemOperation(
                request,
                request.ExpectedCharacterRevision + 1,
                0,
                200));
        };
        return requests;
    }

    private static CombatTickPlayer Player(CombatTickFixture fixture)
    {
        RunTicks(fixture, fixture.TickRateHz);
        var player = fixture.Join(1, "Potion Drinker");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        return player;
    }

    // The player uses the item and the loop finalizes what GameService answered.
    private static async Task UseAsync(CombatTickFixture fixture, CombatTickPlayer player, string definitionId)
    {
        fixture.SendItemIntent(player, RealtimeItemOperationIntent.CreateUse(Guid.NewGuid(), 0, definitionId));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
    }

    private static IReadOnlyList<RealtimeItemOperationResult> ItemResults(CombatTickPlayer player)
    {
        return player.Received<RealtimeItemOperationResult>(RealtimeMessageType.ItemOperationResult, RealtimeProtocol.TryDecodeItemOperationResult);
    }

    private static void AssertSucceeded(CombatTickPlayer player)
    {
        var result = ItemResults(player)[^1];
        Assert.True(result.Succeeded, result.Error?.Code);
        Assert.Equal(RealtimeItemOperationKind.Use, result.OperationKind);
    }

    private static void AssertRefused(CombatTickPlayer player, string code)
    {
        var result = ItemResults(player)[^1];
        Assert.Equal((RealtimeItemOperationKind.Use, false, code, false), (result.OperationKind, result.Succeeded, result.Error?.Code, result.RequiresInventoryRefresh));
    }

    private static (string Group, uint EndTick)[] Groups(Combatant combatant)
    {
        return combatant.AbilityCooldowns!.GroupEndTicks.Select(value => (value.Key, value.Value)).ToArray();
    }

    private static IReadOnlyList<RealtimeCombatEvent> AllEvents(CombatTickPlayer player)
    {
        return player.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .ToArray();
    }
}
