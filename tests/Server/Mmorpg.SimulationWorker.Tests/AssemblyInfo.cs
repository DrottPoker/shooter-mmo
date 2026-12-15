using Mmorpg.SimulationWorker.Tests;
using Xunit.Sdk;
using Xunit.v3;

[assembly: CollectionBehavior(typeof(WorkerTestCollections))]
[assembly: Parallelization(Mode = ParallelMode.Collections, MaxThreads = 3)]

namespace Mmorpg.SimulationWorker.Tests;

// Only explicitly grouped harness tests overlap. New tests, meter listeners, static
// stores and timing budgets run alone, even while other collections are runnable.
public sealed class WorkerTestCollections(IXunitTestAssembly assembly) : TestCollectionFactoryBase(assembly)
{
    private readonly XunitTestCollection serial = new(assembly, null, true, "Serial");

    public override string DisplayName => "Serial by default";

    protected override IXunitTestCollection GetDefaultTestCollection(Type testClass) => serial;
}
