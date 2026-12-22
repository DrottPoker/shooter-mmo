using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkEvidenceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();
    private readonly EnvironmentStamp stamp;

    public BenchmarkEvidenceTests()
    {
        stamp = new("abc", false, "tree", "build", "content", StressMachine.Current(), LoadRunner.Version, Files.Fingerprint(suite));
    }

    public void Dispose() => folder.Delete(true);

    [Fact]
    public void TheActivityFloorGrowsWithTheRolePlayersAndTheTime()
    {
        var activity = new Dictionary<string, int> { ["roles.fighter"] = 400, ["roles.trader"] = 1 };
        Assert.Equal(375, ActivityFloor.For("kills", 1000, activity, 300));
        Assert.Equal(750, ActivityFloor.For("kills", 1000, activity, 600));
        // The Mobs, not the fighters, limit the fights of a large population.
        activity["roles.fighter"] = 800;
        Assert.Equal(375, ActivityFloor.For("kills", 2000, activity, 300));
        activity["roles.fighter"] = 100;
        Assert.Equal(150, ActivityFloor.For("kills", 250, activity, 300));
        Assert.Equal(1, ActivityFloor.For("sales", 1000, activity, 60));
        Assert.Equal(1, ActivityFloor.For("yields", 1000, activity, 300));
        Assert.Equal(50_000, ActivityFloor.For("deliveries", 500, activity, 60));
        Assert.Equal(1, ActivityFloor.For("equip", 8, activity, 120));
    }

    [Theory]
    [InlineData("GameService ended during the run", "Service crashed. GameService ended during the run.")]
    [InlineData("", "Service crashed.")]
    public void ACrashNamesItsCause(string marker, string reason)
    {
        File.WriteAllText(Path.Combine(folder.FullName, "crash"), marker);
        var task = suite.Definition.Tasks[0];
        var attempt = new Attempt(new(task.Id, 1337, 1), "id", "setup-failed", null);
        var observation = LoadEvidence.Read(folder.FullName, attempt, task, suite.Workloads[task.Id], stamp);
        Assert.Equal(Verdict.Critical, observation.Verdict);
        Assert.Equal([reason], observation.Reasons);
    }

    [Fact]
    public async Task UnmeasuredAttemptsStayInTheSavedReport()
    {
        var run = Execution.Open(folder.FullName, suite, stamp, "quick", false);
        await Assert.ThrowsAsync<IOException>(() => run.Run(folder.FullName, suite.Definition,
            (_, _, _) => throw new IOException("Setup failed."), TestContext.Current.CancellationToken));
        var warning = Assert.Single(Report.FromRun(folder.FullName).Warnings, w => w.Contains("not measured", StringComparison.Ordinal));
        Assert.Contains("setup-failed", warning);
        Assert.Contains(run.Attempts[0].Id, warning);
    }

    [Fact]
    public void ExitCodesSeparateMeasuredFailuresFromMissingEvidence()
    {
        int[] codes = [.. new[] { Verdict.Passed, Verdict.Failed, Verdict.Critical, Verdict.Incomplete, Verdict.Invalid }.Select(Scoring.ExitCode)];
        Assert.Equal([0, 1, 1, 2, 2], codes);
        LiveReport Live(Verdict verdict, params Requirement[] checks) =>
            new("id", "five", "normal", "same", true, verdict, [.. checks], null, []);
        Assert.Equal(0, Live(Verdict.Passed, new Requirement("server", "tick", 1, 0, 2, "summary.json")).ExitCode);
        Assert.Equal(2, Live(Verdict.Passed).ExitCode);
        Assert.Equal(1, Live(Verdict.Failed).ExitCode);
        Assert.Equal(2, Live(Verdict.Incomplete).ExitCode);
    }

    [Fact]
    public void SocialServiceSettingsOnlySeparateRunsThatStartIt()
    {
        string load = LoadRunner.ServiceSettings(folder.FullName);
        string live = LoadRunner.ServiceSettings(folder.FullName, social: true);
        var config = folder.CreateSubdirectory("src/Server/SocialService/bin/Release/net10.0");
        File.WriteAllText(Path.Combine(config.FullName, "appsettings.json"), "{}");
        Assert.Equal(load, LoadRunner.ServiceSettings(folder.FullName));
        Assert.NotEqual(live, LoadRunner.ServiceSettings(folder.FullName, social: true));
    }

    [Fact]
    public void ErrorsInTheSocialServiceLogAreJudged()
    {
        foreach (string log in new[] { "social-service.log", "social-service.err.log" })
        {
            Assert.Contains(StressRunJudge.ServiceLogFiles, file => file.Service == "social-service" && file.File == log);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProcessTreeEndsWhatAnEndedParentLeftBehind(bool endWithOwner)
    {
        // The engine and its players only run on Windows.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var info = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"$null = [Console]::ReadLine(); " +
            "(Start-Process ping -ArgumentList '-n','60','127.0.0.1' -WindowStyle Hidden -PassThru).Id\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var tree = new ProcessTree(endWithOwner);
        using var parent = Process.Start(info)!;
        tree.Add(parent);
        await parent.StandardInput.WriteLineAsync();
        string? id = await parent.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken);
        using var child = Process.GetProcessById(int.Parse(id!, CultureInfo.InvariantCulture));
        await parent.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.False(child.HasExited);
        if (endWithOwner)
        {
            // Windows closes the handle in the same way when the engine is killed.
            tree.Dispose();
        }
        else
        {
            tree.Kill();
        }
        Assert.True(child.WaitForExit(10_000));
    }

    [Fact]
    public void ABurstIsScoredByHowLongItsAccountsWaited()
    {
        var burst = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "login-burst.json")))!["burst"]!;
        Dictionary<string, decimal> values = [];
        bool Finished()
        {
            values.Clear();
            return LoadEvidence.Burst(JsonSerializer.SerializeToElement(new { burst }), values);
        }
        Assert.True(Finished());
        Assert.Equal(LoadEvidence.BurstMetrics.Keys, values.Keys);
        Assert.Equal(burst["longestSeconds"]!.GetValue<decimal>(), values["burst_longest_seconds"]);
        // Accounts that came through after the deadline still waited a known time.
        burst["incomplete"] = 1;
        burst["longestSeconds"] = 90;
        Assert.True(Finished());
        Assert.Equal(90, values["burst_longest_seconds"]);
        // Accounts that never came through must not make the burst look fast.
        burst["completed"] = burst["accounts"]!.GetValue<int>() - 1;
        Assert.False(Finished());
        Assert.Empty(values);

        Assert.True(LoadEvidence.Burst(JsonSerializer.SerializeToElement(new { }), values));
        Assert.Empty(values);
    }
}
