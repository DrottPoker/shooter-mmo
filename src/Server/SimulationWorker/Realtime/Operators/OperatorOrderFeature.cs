using Microsoft.Extensions.DependencyInjection;
using Mmorpg.SimulationWorker.Operators;

namespace Mmorpg.SimulationWorker.Realtime;

// What operator orders need beyond the realtime services: the orders that the heartbeat brings and
// the executor that carries them out through GameService. Without an executor no order runs.
internal sealed record OperatorOrderDependencies(OperatorOrderInbox Inbox, OperatorOrderExecutor? Executor)
{
    public static OperatorOrderDependencies CreateDefault()
    {
        return new OperatorOrderDependencies(new OperatorOrderInbox(), null);
    }

    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<OperatorOrderInbox>();
        services.AddSingleton<OperatorOrderExecutor>();
        services.AddSingleton(provider => new OperatorOrderDependencies(
            provider.GetRequiredService<OperatorOrderInbox>(),
            provider.GetRequiredService<OperatorOrderExecutor>()));
    }
}

// The orders of operators for the characters in the World. They run on the authority lane that the
// combat authority gates.
internal static class OperatorOrderFeature
{
    public static void Add(
        RealtimeCoreServices core,
        OperatorOrderDependencies dependencies,
        PlayerCombatFeature playerCombat,
        ProgressionFeature progression)
    {
        ArgumentNullException.ThrowIfNull(progression);
        if (dependencies.Executor is not { } executor)
        {
            return;
        }

        new OperatorOrderHandler(
            dependencies.Inbox,
            executor,
            core.Peers,
            core.Sender,
            core.CarrySync,
            core.Teardown,
            core.CompletionTargets,
            core.AuthorityScheduler,
            core.OperationTracker,
            core.Completions,
            progression.Replicator,
            playerCombat.Authority,
            core.Logger).AddTickPhase(core.Registries.TickPhases);
    }
}
