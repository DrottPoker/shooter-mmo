using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkExecutionTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();

    public void Dispose() => folder.Delete(true);

    private EnvironmentStamp Stamp() => new("abc", false, "tree", "build", "content",
        StressMachine.Current(), LoadRunner.Version, Files.Fingerprint(suite));

    [Theory]
    [InlineData("setup-failed")]
    [InlineData("cancelled")]
    [InlineData("timeout")]
    public async Task InterruptionReleasesResourcesAndResumeKeepsMeasuredFailures(string failure)
    {
        suite.Definition.Tasks[0] = suite.Definition.Tasks[0] with { TimeoutSeconds = 1, Repetitions = 2 };
        var stamp = Stamp();
        var run = Execution.Open(folder.FullName, suite, stamp, "quick", false);
        using var cancel = new CancellationTokenSource();
        int active = 0;
        async Task<int> Attempt(BenchmarkTask task, Attempt attempt, CancellationToken token)
        {
            active++;
            try
            {
                if (attempt.Sample.Repetition == 1)
                {
                    return 1;
                }
                if (failure == "setup-failed")
                {
                    throw new IOException("Setup failed.");
                }
                if (failure == "cancelled")
                {
                    await cancel.CancelAsync();
                }
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }
            finally
            {
                active--;
            }
        }

        Task Run() => run.Run(folder.FullName, suite.Definition, Attempt, cancel.Token);
        if (failure == "setup-failed")
        {
            await Assert.ThrowsAsync<IOException>(Run);
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(Run);
        }
        Assert.Equal(0, active);
        foreach (var changed in new[] { stamp with { Build = "changed" }, stamp with { Source = "changed" },
            stamp with { Machine = stamp.Machine with { Cpu = "changed" } }, stamp with { SuiteHash = "changed" } })
        {
            Assert.Throws<InvalidDataException>(() => Execution.Open(folder.FullName, suite, changed, "quick", true));
        }
        var resumed = Execution.Open(folder.FullName, suite, stamp, "quick", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);
        Assert.Equal(["measured", failure, "measured"], resumed.Attempts.Select(a => a.Status));
        Assert.Equal(1, resumed.Attempts[0].ExitCode);
        Assert.Equal(2, resumed.Attempts[2].Sample.Repetition);
    }

    [Fact]
    public async Task ResumingCannotSkipAStopFromTheMeasuringTools()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "full", false);
        await run.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(4), TestContext.Current.CancellationToken);
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "full", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);
        Assert.Equal("invalid", Assert.Single(resumed.Attempts).Status);
    }

    [Fact]
    public void SelectsDependenciesOnceBeforeEachSeedAndRepeat()
    {
        var definition = suite.Definition;
        definition.Tasks[1] = definition.Tasks[1] with { DependsOn = [definition.Tasks[0].Id] };
        definition.Tasks[2] = definition.Tasks[2] with
        {
            DependsOn = [definition.Tasks[1].Id],
            Seeds = [10, 20],
            Repetitions = 2
        };
        var tasks = Execution.Select(definition, definition.Tasks[2].Id);
        Assert.Equal(definition.Tasks.Take(3), tasks);
        Assert.Equal([10, 10, 20, 20], Execution.Samples(tasks[2]).Select(s => s.Seed));
        Assert.Throws<InvalidDataException>(() => Execution.Select(definition, "missing"));
    }
}
