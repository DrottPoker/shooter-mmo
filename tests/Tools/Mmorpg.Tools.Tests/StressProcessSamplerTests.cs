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

    [Theory]
    [InlineData("dotnet", "dotnet\0/repo/bin/Mmorpg.SimulationWorker.dll\0", "Mmorpg.SimulationWorker")]
    [InlineData("dotnet", "dotnet\0--info\0", "dotnet")]
    [InlineData("dotnet", "", "dotnet")]
    [InlineData("Mmorpg.GameService", "/app/Mmorpg.GameService\0/app/other.dll\0", "Mmorpg.GameService")]
    public void AServiceInALinuxContainerHasTheNameOfItsProgram(string processName, string commandLine, string expected)
    {
        Assert.Equal(expected, StressProcessSampler.NameOf(processName, commandLine));
    }

    // A process that ended adds nothing more, and one that takes its place joins the sum.
    [Fact]
    public async Task SumsSeveralProcessesWhileOneEndsAndAnotherJoins()
    {
        using var first = await StartIdle();
        using var second = await StartIdle();
        using var third = await StartIdle();
        try
        {
            using var sampler = StressProcessSampler.AttachByIds([first.Id, second.Id], second.ProcessName);
            sampler.Sample();
            sampler.Sample();
            var both = sampler.CreateSummary()!;

            await End(first);
            sampler.Sample();
            var one = sampler.CreateSummary()!;

            sampler.AddById(third.Id, second.ProcessName);
            sampler.Sample();
            sampler.Sample();
            var joined = sampler.CreateSummary()!;

            Assert.Equal((first.Id, 2), (both.ProcessId, both.Processes));
            Assert.Equal(both.Samples + 1, one.Samples);
            // The idle processes are alike, so one of them is well below the sum of two.
            Assert.InRange(one.FinalWorkingSetBytes, 1, both.FinalWorkingSetBytes * 3 / 4);
            Assert.Equal(3, joined.Processes);
            Assert.InRange(joined.FinalWorkingSetBytes, one.FinalWorkingSetBytes * 5 / 4, long.MaxValue);
            Assert.InRange(joined.AverageSingleCoreCpuPercent, 0, double.MaxValue);
        }
        finally
        {
            await End(first);
            await End(second);
            await End(third);
        }
    }

    [Fact]
    public void RefusesSeveralIdsWhenOneOfThemHasNoProcess()
    {
        using var current = Process.GetCurrentProcess();

        var exception = Assert.Throws<StressProcessAttachException>(() =>
            StressProcessSampler.AttachByIds([current.Id, int.MaxValue], current.ProcessName));

        Assert.Contains("no process", exception.Message, StringComparison.Ordinal);
    }

    // A process that has started and then waits for its input to close.
    private static async Task<Process> StartIdle()
    {
        var process = Process.Start(new ProcessStartInfo("pwsh", ["-NoProfile", "-Command", "'ready'; $null = [Console]::In.ReadToEnd()"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        })!;
        Assert.Equal("ready", await process.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken));
        return process;
    }

    private static async Task End(Process process)
    {
        if (!process.HasExited)
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync(CancellationToken.None);
        }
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
