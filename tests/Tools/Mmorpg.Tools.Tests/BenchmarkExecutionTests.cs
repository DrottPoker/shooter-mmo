using System.Text.Json.Nodes;
using Mmorpg.Testing;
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

    [Fact]
    public void TheLoadProcessDoesNotInheritServiceOrRuntimeOverrides()
    {
        var environment = new Dictionary<string, string?>
        {
            ["Path"] = "tools",
            ["DOCKER_CONTEXT"] = "desktop-linux",
            ["COMPOSE_PROJECT_NAME"] = "unrelated",
            ["SimulationWorker__MaxConnections"] = "10",
            ["SIMULATION_WORKER_MAX_CONNECTIONS"] = "20",
            ["connectionstrings:postgres"] = "other",
            ["DOTNET_PROCESSOR_COUNT"] = "1",
            ["ASPNETCORE_ENVIRONMENT"] = "Production"
        };
        LoadRunner.Isolate(environment, "benchmark-owned");
        Assert.Equal(3, environment.Count);
        Assert.Equal("tools", environment["Path"]);
        Assert.Equal("desktop-linux", environment["DOCKER_CONTEXT"]);
        Assert.Equal("benchmark-owned", environment["COMPOSE_PROJECT_NAME"]);
    }

    [Fact]
    public void OnlyServerTasksWithoutABurstGiveTheServicesTheFastProcessors()
    {
        foreach (var task in suite.Definition.Tasks.Concat(suite.Definition.Studies?.Diagnostics ?? []))
        {
            string area = suite.Definition.AreaOf(task);
            var arguments = LoadRunner.Arguments(task, new Attempt(new(task.Id, 1337, 1), "id", "running", null),
                area == "client" ? suite.Workloads[task.Id] : null, area == "end-to-end" ? 250 : null);
            Assert.Equal(area == "server" && !task.Id.Contains("burst"), arguments.Contains("-SplitProcessors"));
            Assert.Equal(area == "end-to-end", arguments.Contains("-Integrated"));
            Assert.Contains(area == "client" ? "tools/Test-ClientLoad.ps1" : "tools/Test-Load.ps1", arguments);
        }
    }

    [Fact]
    public void ServiceInputsSeparateResumeAndHistoryWithoutArchivingTheirValues()
    {
        var run = folder.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var other = folder.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        string Settings() => LoadRunner.ServiceSettings(folder.FullName);
        string initial = Settings();
        string config = folder.CreateSubdirectory("src/Server/SimulationWorker/bin/Release/net10.0/Config").FullName;
        File.WriteAllText(Path.Combine(config, "appsettings.Development.json"), "{}");
        Assert.NotEqual(initial, Settings());
        var stamp = Stamp() with { Load = Settings() };
        Execution.Open(run.FullName, suite, stamp, "quick", false);
        File.WriteAllText(Path.Combine(folder.FullName, ".env"), "SimulationWorker__MaxConnections=10");
        var changed = stamp with { Load = Settings() };
        Assert.NotEqual(stamp.Load, changed.Load);
        Assert.Throws<InvalidDataException>(() => Execution.Open(run.FullName, suite, changed, "quick", true));
        Execution.Open(other.FullName, suite, changed, "quick", false);
        Assert.DoesNotContain("MaxConnections", File.ReadAllText(Path.Combine(other.FullName, "execution.json")));
        Assert.NotEqual(Report.FromRun(run.FullName).Profile, Report.FromRun(other.FullName).Profile);
    }

    [Theory]
    [InlineData("setup-failed")]
    [InlineData("cancelled")]
    [InlineData("timeout")]
    public async Task InterruptedAttemptsEndTheirCallbackAndResumeKeepsMeasuredFailures(string failure)
    {
        suite.Definition.Tasks[0] = suite.Definition.Tasks[0] with { TimeoutSeconds = 1, Repetitions = 2 };
        var stamp = Stamp();
        var run = Execution.Open(folder.FullName, suite, stamp, "server.smoke", false);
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
            Assert.Throws<InvalidDataException>(() => Execution.Open(folder.FullName, suite, changed, "server.smoke", true));
        }
        var resumed = Execution.Open(folder.FullName, suite, stamp, "server.smoke", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);
        Assert.Equal(["measured", failure, "measured"], resumed.Attempts.Select(a => a.Status));
        Assert.Equal(1, resumed.Attempts[0].ExitCode);
        Assert.Equal(2, resumed.Attempts[2].Sample.Repetition);
    }

    [Fact]
    public async Task FailedFallbackCleanupReportsTheErrorAndPreservesCrashEvidence()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        var raw = folder.CreateSubdirectory("load");
        File.WriteAllText(Path.Combine(raw.FullName, "crash"), "SimulationWorker");
        File.WriteAllText(Path.Combine(raw.FullName, "worker-performance.jsonl"), "{}\n");
        async Task<int> Crash(BenchmarkTask task, Attempt attempt, CancellationToken token)
        {
            var archive = folder.CreateSubdirectory(attempt.Id);
            await LoadRunner.ArchiveAndCleanup(raw.FullName, archive.FullName,
                () => throw new IOException("Docker unavailable"));
            return 0;
        }
        var error = await Assert.ThrowsAsync<IOException>(() =>
            run.Run(folder.FullName, suite.Definition, Crash, TestContext.Current.CancellationToken));
        Assert.Equal("Docker unavailable", error.Message);
        var saved = Assert.Single(run.Attempts);
        Assert.Equal("critical", saved.Status);
        Assert.True(File.Exists(Path.Combine(folder.FullName, saved.Id, "worker-performance.jsonl")));
        Assert.Equal(Verdict.Critical, Report.FromRun(folder.FullName).Scores!.Verdict);
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "quick", true);
        await resumed.Run(folder.FullName, suite.Definition, Crash, TestContext.Current.CancellationToken);
        Assert.Equal(saved, Assert.Single(resumed.Attempts));
    }

    [Fact]
    public async Task FailedArchiveStillRunsFallbackCleanup()
    {
        var raw = folder.CreateSubdirectory("load");
        File.WriteAllText(Path.Combine(raw.FullName, "background.json"), "{}");
        int cleanups = 0;
        await Assert.ThrowsAnyAsync<IOException>(() =>
            LoadRunner.ArchiveAndCleanup(raw.FullName, Path.Combine(folder.FullName, "missing"), () => Task.FromResult(++cleanups)));
        Assert.Equal(1, cleanups);
    }

    [Fact]
    public async Task CancellationDuringCleanupPreservesCriticalEvidenceEvenWithoutTheFinalReport()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        using var cancel = new CancellationTokenSource();
        Task<int> Cancel(BenchmarkTask task, Attempt attempt, CancellationToken token)
        {
            var raw = folder.CreateSubdirectory(attempt.Id);
            File.WriteAllText(Path.Combine(raw.FullName, "summary.json"), """
                {"verdict":[{"rule":"item_invariant_violations","unit":"count","passed":false,"measured":1,"limit":0}]}
                """);
            cancel.Cancel();
            return Task.FromCanceled<int>(token);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            run.Run(folder.FullName, suite.Definition, Cancel, cancel.Token));
        Assert.Equal("measured", Assert.Single(run.Attempts).Status);
        Assert.Equal(Verdict.Critical, Report.FromRun(folder.FullName).Scores!.Verdict);
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "quick", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => throw new InvalidOperationException("Retried"),
            TestContext.Current.CancellationToken);
        Assert.Equal(1, Assert.Single(resumed.Attempts).ExitCode);
    }

    [Theory]
    [InlineData("timeout", "failed", "measured", 1)]
    [InlineData("running", "passed", "measured", 0)]
    [InlineData("cancelled", "could not measure", "invalid", 4)]
    public async Task ArchivedFinalJudgmentPreventsRetry(string status, string result, string recovered, int code)
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        var sample = Assert.Single(Execution.Samples(Execution.Select(suite.Definition, "quick")[0]));
        var raw = folder.CreateSubdirectory(Guid.NewGuid().ToString("N"));
        var attempt = new Attempt(sample, raw.Name, status, null);
        run.Attempts.Add(attempt);
        var baseline = Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "smoke.json");
        var summary = JsonNode.Parse(File.ReadAllText(baseline))!;
        summary["result"] = result;
        Files.Write(Path.Combine(raw.FullName, "summary.json"), summary);
        Assert.Equal(attempt, LoadEvidence.Recover(folder.FullName, attempt));
        Files.Write(Path.Combine(raw.FullName, "generator-report.json"), new { serviceLogs = new { } });
        await run.Run(folder.FullName, suite.Definition, (_, _, _) => throw new InvalidOperationException("Retried"),
            TestContext.Current.CancellationToken);
        var saved = Assert.Single(run.Attempts);
        Assert.Equal(recovered, saved.Status);
        Assert.Equal(code, saved.ExitCode);
        Assert.Equal(saved, Assert.Single(Execution.Open(folder.FullName, suite, run.Environment, "quick", true).Attempts));
    }

    [Fact]
    public async Task AStackThatCouldNotBeRemovedEndsTheRunAndKeepsItsJudgment()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "full", false);
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            Background(attempt, 0.9);
            var summary = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "smoke.json")))!;
            summary["result"] = "passed";
            Files.Write(Path.Combine(folder.FullName, attempt.Id, "summary.json"), summary);
            Files.Write(Path.Combine(folder.FullName, attempt.Id, "generator-report.json"), new { serviceLogs = new { } });
            return Task.FromResult(2);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal("measured", Assert.Single(run.Attempts).Status);
    }

    [Fact]
    public async Task AnInvalidSampleEndsItsTaskButNotTheOthersAndIsNeverRetried()
    {
        const string overloaded = "server.playing-1000";
        var run = Execution.Open(folder.FullName, suite, Stamp(), "full", false);
        await run.Run(folder.FullName, suite.Definition,
            (task, _, _) => Task.FromResult(task.Id == overloaded ? 4 : 0), TestContext.Current.CancellationToken);
        Assert.Equal("invalid", Assert.Single(run.Attempts, a => a.Sample.TaskId == overloaded).Status);
        foreach (var task in Execution.Select(suite.Definition, "full").Where(t => t.Id != overloaded))
        {
            Assert.Equal(Execution.Samples(task).Count(), run.Attempts.Count(a => a.Sample.TaskId == task.Id && a.Status == "measured"));
        }
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "full", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => throw new InvalidOperationException("Retried"),
            TestContext.Current.CancellationToken);
        Assert.Equal(run.Attempts, resumed.Attempts);
    }

    [Fact]
    public async Task AFileThatAnotherProgramHoldsForAMomentIsStillWritten()
    {
        var path = Path.Combine(folder.FullName, "held.json");
        Files.Write(path, new { value = 1 });
        var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var writing = Task.Run(() => Files.Write(path, new { value = 2 }), TestContext.Current.CancellationToken);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        await holder.DisposeAsync();
        await writing;
        Assert.Contains("2", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(path + ".tmp"));
    }

    // Writes what other programs used during an attempt, as the load tool does.
    private void Background(Attempt attempt, double processors) =>
        Files.Write(Path.Combine(folder.CreateSubdirectory(attempt.Id).FullName, "background.json"), new { processors, graphicsPercent = 0 });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADisturbedAttemptIsMeasuredAgainWhateverItShowed(int code)
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        int waits = 0;
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            bool first = run.Attempts.Count == 1;
            Background(attempt, first ? 1.1 : 0.9);
            return Task.FromResult(first ? code : 1);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(++waits > 0));
        Assert.Equal(["disturbed", "measured"], run.Attempts.Select(a => a.Status));
        Assert.Equal(2, waits);
        var report = Report.FromRun(folder.FullName);
        Assert.Single(report.Observations);
        Assert.DoesNotContain(Report.HighLoad, report.Warnings);
        Assert.Contains("disturbed by other programs", Assert.Single(report.Warnings, w => w.Contains(run.Attempts[0].Id, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnAttemptWithUnknownBackgroundLoadIsMeasuredAgain()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            if (run.Attempts.Count == 2)
            {
                Background(attempt, 0.9);
            }
            return Task.FromResult(0);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal(["disturbed", "measured"], run.Attempts.Select(a => a.Status));
        var report = Report.FromRun(folder.FullName);
        Assert.DoesNotContain(Report.MissingLoad, report.Warnings);
        Assert.Contains("unknown", Assert.Single(report.Warnings, w => w.Contains(run.Attempts[0].Id, StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.9)]
    public async Task AFailedSetupOnAQuietComputerEndsTheRun(double? processors)
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            if (processors is { } used)
            {
                Background(attempt, used);
            }
            return Task.FromResult(2);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal("setup-failed", Assert.Single(run.Attempts).Status);
    }

    [Fact]
    public async Task ADisturbedAttemptCountsWithAWarningWhenNothingWaits()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            Background(attempt, 1.1);
            return Task.FromResult(0);
        }, TestContext.Current.CancellationToken);
        Assert.Equal("measured", Assert.Single(run.Attempts).Status);
        Assert.Contains(Report.HighLoad, Report.FromRun(folder.FullName).Warnings);
        // A later wait changes nothing about what counted.
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "quick", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => throw new InvalidOperationException("Retried"),
            TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal(run.Attempts, resumed.Attempts);
    }

    [Fact]
    public async Task ABusyComputerEndsTheRunAndResumeMeasuresTheRest()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        var busy = await Assert.ThrowsAsync<InvalidOperationException>(() => run.Run(folder.FullName, suite.Definition,
            (_, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken, _ => Task.FromResult(false)));
        Assert.Contains("-Resume " + run.Id, busy.Message);
        Assert.Empty(run.Attempts);

        Task<int> Measure(BenchmarkTask task, Attempt attempt, CancellationToken token)
        {
            Background(attempt, 1.1);
            return Task.FromResult(0);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Run(folder.FullName, suite.Definition, Measure,
            TestContext.Current.CancellationToken, _ => Task.FromResult(true)));
        Assert.Equal(["disturbed", "disturbed", "disturbed"], run.Attempts.Select(a => a.Status));

        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "quick", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            Background(attempt, 0.9);
            return Task.FromResult(0);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal(["disturbed", "disturbed", "disturbed", "measured"], resumed.Attempts.Select(a => a.Status));
    }

    [Theory]
    [InlineData("summary.json")]
    [InlineData(LiveEvidence.Result)]
    public async Task ACriticalErrorCountsAlsoOnABusyComputer(string evidence)
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "quick", false);
        await run.Run(folder.FullName, suite.Definition, (_, attempt, _) =>
        {
            Background(attempt, 9);
            string path = Path.Combine(folder.FullName, attempt.Id, evidence);
            if (evidence == LiveEvidence.Result)
            {
                Files.Write(path, new LiveReport(attempt.Id, "five", "normal", "identity", false, Verdict.Critical, [], null, []));
            }
            else
            {
                File.WriteAllText(path, """
                    {"verdict":[{"rule":"item_invariant_violations","unit":"count","passed":false,"measured":1,"limit":0}]}
                    """);
            }
            return Task.FromResult(1);
        }, TestContext.Current.CancellationToken, _ => Task.FromResult(true));
        Assert.Equal("measured", Assert.Single(run.Attempts).Status);
    }

    [Fact]
    public async Task ACriticalSampleStopsTheWholeRun()
    {
        var run = Execution.Open(folder.FullName, suite, Stamp(), "full", false);
        await run.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(3), TestContext.Current.CancellationToken);
        var resumed = Execution.Open(folder.FullName, suite, run.Environment, "full", true);
        await resumed.Run(folder.FullName, suite.Definition, (_, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);
        Assert.Equal("critical", Assert.Single(resumed.Attempts).Status);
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
