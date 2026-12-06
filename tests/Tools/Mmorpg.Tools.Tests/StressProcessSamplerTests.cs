using System.Diagnostics;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class StressProcessSamplerTests
{
    [Fact]
    public void AttachesByIdToAProcessWithTheExpectedName()
    {
        using var current = Process.GetCurrentProcess();

        using var sampler = StressProcessSampler.AttachById(current.Id, current.ProcessName);
        sampler.Sample();
        sampler.Sample();

        var summary = sampler.CreateSummary();
        Assert.NotNull(summary);
        Assert.Equal(current.Id, summary.ProcessId);
    }

    [Fact]
    public void RefusesAProcessWithAnotherName()
    {
        using var current = Process.GetCurrentProcess();

        var exception = Assert.Throws<StressProcessAttachException>(() =>
            StressProcessSampler.AttachById(current.Id, StressProcessSampler.GameServiceProcessName));

        Assert.Contains($"process {current.Id}", exception.Message, StringComparison.Ordinal);
        Assert.Contains(current.ProcessName, exception.Message, StringComparison.Ordinal);
    }

    // No process id is ever odd on Windows or this large on Linux.
    [Fact]
    public void RefusesAnIdWithoutAProcess()
    {
        var exception = Assert.Throws<StressProcessAttachException>(() =>
            StressProcessSampler.AttachById(int.MaxValue, StressProcessSampler.WorkerProcessName));

        Assert.Contains(int.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture), exception.Message, StringComparison.Ordinal);
        Assert.Contains("no process", exception.Message, StringComparison.Ordinal);
    }
}
