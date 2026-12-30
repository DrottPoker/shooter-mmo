using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// An archer's shots tick by tick while GameService has not committed them yet.
public sealed class ArrowBatchTickTests
{
    // The committed stack still holds the last arrow until its batch commits, but the archer knows
    // that it is gone: no attack starts, so nobody sees a bow that is drawn and never looses.
    [Fact]
    public void AnArcherDrawsNoBowAfterItsLastArrow()
    {
        using var fixture = Fixture(batchIntervalSeconds: 60f);
        var (archer, session) = Shoot(fixture, arrows: 1);

        RunTicks(fixture, 5 * fixture.TickRateHz);

        Assert.Equal(1, session.PendingShots);
        Assert.Equal(1, Count(archer, RealtimeCombatEventKind.AttackStarted));
        Assert.Equal(1, Count(archer, RealtimeCombatEventKind.AttackReleased));
        Assert.Equal(0, Count(archer, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal(RealtimeCombatAttackStatus.AmmunitionMissing, archer.OwnerStates()[^1].AttackStatus);
    }

    // A shot that left while a batch is on its way commits before the player's next operation too.
    [Fact]
    public async Task ShotsBehindABatchOnItsWayCommitBeforeTheNextOperation()
    {
        using var fixture = Fixture(batchIntervalSeconds: 60f);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GameService.OnAmmunitionConsumption = async (_, request, _) =>
        {
            await answer.Task;
            return fixture.GameService.DefaultAmmunitionConsumption(request);
        };
        var (archer, session) = Shoot(fixture, arrows: 20);
        fixture.PlayerCombat.BeforeClientOperation(archer.Context);
        Assert.Equal((0, 1), (session.PendingShots, session.InFlightBatch?.Quantity));
        RunUntil(fixture, () => session.PendingShots == 1, "a shot behind the batch");

        fixture.PlayerCombat.BeforeClientOperation(archer.Context);
        Assert.True(session.BatchQueued);
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
        answer.SetResult();
        await RunUntilAsync(fixture, () => !session.HasDurableWork, "both batches to commit");

        Assert.Equal([1, 1], fixture.GameService.AmmunitionConsumptions.Select(request => request.Quantity));
        Assert.Equal(0, fixture.LoopGuard.TotalFailures);
    }

    // Shots of a stack that is no longer equipped are never charged to the stack that took its
    // place: they are forgotten, and the new stack shows and spends its own.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShotsAreNeverChargedToAnotherStack(bool shootsAgain)
    {
        using var fixture = Fixture(batchIntervalSeconds: 60f);
        var (archer, session) = Shoot(fixture, arrows: 20);
        var other = Guid.NewGuid();
        Assert.True(fixture.ItemStates.TryGetItemState(session.Session.CharacterId, session.Session.SimulationSessionId, out var state));
        Assert.Equal(
            ItemStateApplyResult.Applied,
            fixture.ItemStates.ApplyCommitted(
                session.Session.CharacterId,
                session.Session.SimulationSessionId,
                CharacterItemState.Create(
                    new PlayerCarryState(state!.ItemStateRevision + 1, 0, 200),
                    [.. ArcherEquipment(20).Select(item => item.EquipmentSlotId == ItemEquipmentSlotIds.Ammunition ? item with { ItemInstanceId = other } : item)]),
                out _));

        Assert.Equal((other, 20), fixture.Combat.GetLiveAmmunition(fixture.CombatantOf(archer)));
        if (shootsAgain)
        {
            RunUntil(fixture, () => session.PendingShotsItemId == other, "a shot from the new stack");
            Assert.Equal((other, 19), fixture.Combat.GetLiveAmmunition(fixture.CombatantOf(archer)));
        }

        fixture.PlayerCombat.BeforeClientOperation(archer.Context);

        Assert.Equal(0, session.PendingShots);
        Assert.Equal(shootsAgain ? other : null, session.InFlightBatch?.ItemInstanceId);
    }

    // An archer whose first arrow just left.
    private static (CombatTickPlayer Archer, PlayerCombatSession Session) Shoot(CombatTickFixture fixture, int arrows)
    {
        RunTicks(fixture, fixture.TickRateHz);
        var equipment = ArcherEquipment(arrows);
        var archer = fixture.Join(1, "Archer", [.. equipment]);
        var joined = archer.Context.Session!;
        // GameService knows what the archer wears, so it commits batches against it.
        fixture.GameService.AddCharacter(new RealtimeTestCharacter("ticket-Archer", "Archer")
        {
            CharacterId = joined.CharacterId,
            SimulationSessionId = joined.SimulationSessionId,
            Equipment = equipment
        });
        var target = fixture.Join(2, "Target");
        fixture.CombatantOf(target).AdminInvulnerable = true;
        fixture.ShowEveryoneToEveryone();
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        Assert.True(fixture.PlayerCombat.TryGet(archer.Context.Session!.SimulationSessionId, out var session));
        RunUntil(fixture, () => session.PendingShots == 1, "the first shot");
        return (archer, session);
    }

    private static int Count(CombatTickPlayer archer, RealtimeCombatEventKind kind)
    {
        return archer.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .Count(value => value.SourceEntityId == archer.EntityId && value.Kind == kind);
    }

    private static CombatTickFixture Fixture(float batchIntervalSeconds)
    {
        return new CombatTickFixture(
            TestRules(batchIntervalSeconds: batchIntervalSeconds),
            TestCatalog(minimumDamage: 1, maximumDamage: 1),
            random: new LowestRoll());
    }
}
