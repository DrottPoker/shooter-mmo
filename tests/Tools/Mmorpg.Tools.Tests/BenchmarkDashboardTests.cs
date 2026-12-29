using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkDashboardTests : IDisposable
{
    private const string Tick = "simulation_tick_p99_ms";
    private const string Input = "input_acknowledgement_p99_ms";
    private const string Rate = "remote_update_rate_p5_hz";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();
    private int minutes;

    public void Dispose() => root.Delete(true);

    private static Dictionary<string, decimal> Values(decimal tick = 10, decimal input = 60, decimal rate = 15) =>
        new() { [Tick] = tick, [Input] = input, [Rate] = rate };

    private static Observation Sample(BenchmarkTask task, int repetition, Dictionary<string, decimal> values, Verdict verdict = Verdict.Passed,
        params string[] reasons) =>
        new(new(task.Id, task.Seeds[0], repetition), verdict, values, task.Activity.ToDictionary(a => a, _ => 1_000_000), reasons);

    private SavedRun Run(string commit, Observation[] observations, string selection = "server.smoke", ResolvedSuite? definition = null,
        EnvironmentStamp? stamp = null, params string[] warnings)
    {
        definition ??= suite;
        string id = Guid.NewGuid().ToString("N");
        stamp = (stamp ?? Stamp()) with { Commit = commit, SuiteHash = Files.Fingerprint(definition) };
        var card = Scoring.Evaluate(definition, selection, observations, warnings.Length == 0);
        var report = new Report(1, id, new DateTime(2026, 12, 21, 0, minutes++, 0, DateTimeKind.Utc), "benchmark", selection, commit, stamp.Dirty,
            Files.Fingerprint(new { stamp.Machine, stamp.Engine, stamp.SuiteHash, stamp.Workload }), warnings, [], observations, card);
        return new(report, definition, new Execution(1, id, report.Date, selection, stamp, []));
    }

    private static EnvironmentStamp Stamp() =>
        new("commit", false, "clean", "build", "content", new("cpu", 8, 17179869184, "Windows", ".NET 10"), LoadRunner.Version, "") { Load = "load" };

    private SavedRun Smoke(string commit, params decimal[] ticks) => Run(commit,
        [.. Enumerable.Range(1, 3).Select(i => Sample(suite.Definition.Tasks[0], i, Values(ticks[(i - 1) % ticks.Length])))]);

    private static Change ChangeOf(Comparison comparison, string metric) =>
        comparison.Values.Single(v => v.Name == "server.smoke." + metric).Change;

    [Fact]
    public void AKnownSlowdownIsConfirmedAndARepeatIsNot()
    {
        var before = Smoke("a", 10, 11, 12);
        var slow = Smoke("b", 45, 47, 46);
        var comparison = Comparison.Create(before, slow, [before, slow]);
        Assert.Equal(Change.Regressed, ChangeOf(comparison, Tick));
        Assert.Equal(Change.Same, ChangeOf(comparison, Input));
        var task = Assert.Single(comparison.Tasks);
        Assert.Equal("regression", task.Outcome);
        Assert.False(task.Record);
        Assert.Null(comparison.AfterScore);

        var fixedAgain = Smoke("c", 10, 11, 12);
        task = Assert.Single(Comparison.Create(slow, fixedAgain, [before, slow, fixedAgain]).Tasks);
        Assert.Equal("new pass", task.Outcome);
        // Equal to the old best is not a record.
        Assert.False(task.Record);
        var best = Smoke("d", 9);
        Assert.True(Assert.Single(Comparison.Create(slow, best, [before, slow, best]).Tasks).Record);

        // One slow repetition widens the range instead of looking like a change.
        var noisy = Smoke("e", 11, 30, 10);
        Assert.Equal(Change.WithinVariation, ChangeOf(Comparison.Create(before, noisy, [before, noisy]), Tick));
        // Apart, but by less than half of the spread.
        Assert.Equal(Change.Unconfirmed, ChangeOf(Comparison.Create(before, Smoke("f", 12.5m, 14, 16), []), Tick));
    }

    [Fact]
    public void SingleSamplesAndBackgroundLoadNeverConfirmAChange()
    {
        var task = suite.Definition.Tasks[0];
        SavedRun Once(string commit, decimal tick, params string[] warnings) =>
            Run(commit, [Sample(task, 1, Values(tick))], "quick", null, null, warnings);
        var before = Once("a", 10);
        var after = Once("b", 60);
        var single = Comparison.Create(before, after, [before, after]);
        Assert.Equal(Change.Unconfirmed, ChangeOf(single, Tick));
        Assert.Equal("regression, unconfirmed", Assert.Single(single.Tasks).Outcome);

        // Repeats of the same clean source count as samples.
        SavedRun[] repeats = [before, after, Once("a", 11), Once("a", 10.5m), Once("b", 61), Once("b", 60)];
        var pooled = Comparison.Create(before, after, repeats);
        Assert.Equal(Change.Regressed, ChangeOf(pooled, Tick));
        Assert.Equal(3, pooled.Values.Single(v => v.Name.EndsWith(Tick, StringComparison.Ordinal)).AfterSamples);
        // Two runs of one build never borrow each other's samples.
        Assert.All(Comparison.Create(before, repeats[2], repeats).Values, v => Assert.Equal(1, v.BeforeSamples));

        var busy = Once("b", 60, Report.HighLoad);
        var loaded = Comparison.Create(before, busy, [.. repeats, busy]);
        Assert.Equal(Change.Unconfirmed, ChangeOf(loaded, Tick));
        Assert.Contains(loaded.Notes, n => n.Contains(Report.HighLoad, StringComparison.Ordinal));
        Assert.Null(Comparison.Best([busy], task.Id));
    }

    [Fact]
    public void AnUnfinishedTaskIsLeftOutWhileTheFinishedTasksStillCount()
    {
        var tasks = suite.Definition.Tasks;
        var (done, cut) = (tasks[0], tasks[1]);
        SavedRun Partial(string commit, decimal tick) => Run(commit, [.. Enumerable.Range(1, 3).Select(i => Sample(done, i, Values(tick + i))),
            Sample(cut, 1, Values(tick)), Sample(cut, 2, Values(tick), Verdict.Invalid, "The generator was late.")], "full");
        var before = Partial("a", 45);
        var after = Partial("b", 10);
        var comparison = Comparison.Create(before, after, [before, after]);
        Assert.Equal(Change.Improved, ChangeOf(comparison, Tick));
        Assert.DoesNotContain(comparison.Values, v => v.Name.StartsWith(cut.Id + ".", StringComparison.Ordinal));
        var unfinished = comparison.Tasks.Single(t => t.Id == cut.Id);
        Assert.Equal("no comparable result", unfinished.Outcome);
        Assert.False(unfinished.Record);
        Assert.NotNull(Comparison.Best([after], done.Id));
        Assert.Null(Comparison.Best([after], cut.Id));
    }

    [Fact]
    public void UnlikeRunsAreRefusedAndASuiteChangeOnlyShowsUnchangedMeasurements()
    {
        var before = Smoke("a", 10);
        var samples = before.Report.Observations;
        void Refuse(SavedRun other, string reason) =>
            Assert.Contains(reason, Assert.Throws<InvalidDataException>(() => Comparison.Create(before, other, [before, other])).Message);
        Refuse(Run("b", samples, stamp: Stamp() with { Machine = Stamp().Machine with { Cpu = "other" } }), "hosts");
        Refuse(Run("b", samples, stamp: Stamp() with { Engine = "2.0" }), "engines");
        Refuse(Run("b", samples, stamp: Stamp() with { Load = "other" }), "load tools");
        // An older run kept its load tools in the content, so nothing shows that they are the same.
        Refuse(Run("b", samples, stamp: Stamp() with { Load = null }), "load tools");
        Refuse(Run("b", [samples[0]], "quick"), "selections");
        // Another player is the change to compare. Another graphics driver or measurement is not.
        SavedRun Client(string id, ClientStamp client) => Run(id, samples, stamp: Stamp() with { Client = client });
        before = Client("a", new("player", "inputs", "card 1"));
        var rebuilt = Client("b", new("other", "inputs", "card 1"));
        Assert.NotNull(Comparison.Create(before, rebuilt, [before, rebuilt]));
        Refuse(Client("b", new("player", "inputs", "card 2")), "graphics drivers");
        Refuse(Client("b", new("player", "other", "card 1")), "client measurements");

        // Weights changed for the first task, the workload of the second.
        var tasks = suite.Definition.Tasks.ToArray();
        tasks[0] = tasks[0] with { Weight = 10 };
        tasks[1] = tasks[1] with { DurationSeconds = 400, Weight = 5 };
        var next = suite with { Definition = suite.Definition with { Version = "v2", Tasks = tasks, DifficultyWeights = [10, 5, 15, 35, 20, 15] } };
        Observation[] All(ResolvedSuite s) => [.. s.Definition.Tasks.SelectMany(t => Execution.Samples(t)
            .Select(x => Sample(t, x.Repetition, Values())))];
        var old = Run("a", All(suite), "full");
        var generation = Comparison.Create(old, Run("a", All(next), "full", next), []);
        Assert.False(generation.Scored);
        Assert.Empty(generation.Tasks);
        Assert.Contains(generation.Values, v => v.Name == "server.smoke." + Tick);
        Assert.DoesNotContain(generation.Values, v => v.Name.StartsWith("server.playing-250.", StringComparison.Ordinal));
        Assert.DoesNotContain(generation.Values, v => v.Name.EndsWith(".points", StringComparison.Ordinal));
        Assert.Contains("not comparable", generation.Notes[0]);
    }

    [Fact]
    public void ChangedGameContentIsComparedWithANote()
    {
        var before = Smoke("a", 10, 11, 12);
        SavedRun Next(string commit, string content) => Run(commit, [.. Enumerable.Range(1, 3).Select(i =>
            Sample(suite.Definition.Tasks[0], i, Values(44 + i)))], stamp: Stamp() with { Content = content });
        var same = Next("b", "content");
        var grown = Next("c", "more Mobs");
        Assert.Equal(before.Report.Profile, grown.Report.Profile);
        Assert.Null(Comparison.Create(before, same, []).ContentNote);
        var comparison = Comparison.Create(before, grown, []);
        Assert.Equal(Change.Regressed, ChangeOf(comparison, Tick));
        Assert.True(comparison.Scored);
        Assert.Contains("Note: " + comparison.ContentNote, comparison.Lines());

        LiveReport Live(string content) => new(Guid.NewGuid().ToString("N"), "smoke", "normal", "", false, Verdict.Passed,
            [new("server", "worker.tick", 10, 0, 50, "worker")], null, [])
        { Commit = content, Comparable = "same", Content = content };
        Assert.NotNull(Comparison.Create(SavedRun.From(Live("a")), SavedRun.From(Live("b")), []).ContentNote);
    }

    [Fact]
    public void GainsAreUpperBoundsThatNeverCountALossTwice()
    {
        var tasks = Execution.Select(suite.Definition, "area.server");
        // The findings count points of the whole suite.
        decimal weight = suite.Definition.Areas["server"] / 100m;
        Observation[] Observe(Func<BenchmarkTask, Dictionary<string, decimal>> values) =>
            [.. tasks.SelectMany(t => Execution.Samples(t).Select(s => Sample(t, s.Repetition, values(t))))];
        // One task misses only the tick, one misses two limits, one lacks some work and the others lose curve points.
        Dictionary<string, decimal> Measured(BenchmarkTask task) => task.Id switch
        {
            "server.playing-1000" => Values(tick: 50, input: 100),
            "server.playing-500" => Values(tick: 40, input: 200),
            "server.login-burst-2000" => new() { ["burst_median_seconds"] = 10, ["burst_longest_seconds"] = 20 },
            "server.shards-5x2000" or "server.shards-10x2000" =>
                new() { ["item_move_p95_ms"] = 100, ["item_move_p99_ms"] = 200, ["registry_heartbeat_p95_ms"] = 20 },
            _ => Values(tick: 16, input: 70, rate: 12)
        };
        var observations = Observe(Measured);
        int burst = Array.FindIndex(observations, o => o.Sample.TaskId == "server.login-burst-2000");
        observations[burst].Activity["burst"] = 1;
        var run = Run("a", observations, "area.server");
        var findings = Opportunities.Rank(run);
        decimal score = run.Report.Scores!.Areas["server"];
        Assert.Equal(weight * (100 - score), findings.Sum(f => f.Gain!.Value), 10);

        Assert.Equal(FindingKind.Correctness, findings[0].Kind);
        Assert.Contains("burst", findings[0].Title);
        Assert.Equal(["server.login-burst-2000"], findings[0].Tasks);
        var tick = findings.Single(f => f.Title == "Lower " + Tick);
        Assert.Contains(tick.Next, n => n.Contains("33.34", StringComparison.Ordinal));
        var several = findings.Single(f => f.Title.Contains("server.playing-500", StringComparison.Ordinal)).Measured;
        Assert.Contains(several, m => m.StartsWith(Tick + " 40 misses 33.34", StringComparison.Ordinal));
        Assert.Contains(several, m => m.StartsWith(Input + " 200 misses 150", StringComparison.Ordinal));
        Assert.Equal(2, several.Length);

        // Perfecting one metric never gives more than its bound.
        foreach (var (metric, best) in BenchmarkSuiteTests.Best(suite, tasks[0]))
        {
            var improved = Observe(t => Measured(t).ToDictionary(v => v.Key, v => v.Key == metric ? best : v.Value));
            improved[burst].Activity["burst"] = 1;
            decimal after = Scoring.Evaluate(suite, "area.server", improved, true).Areas["server"];
            decimal bound = findings.Single(f => f.Title == "Lower " + metric || f.Title == "Raise " + metric).Gain!.Value;
            // The task with two missed limits keeps only half of the gain until both are met.
            Assert.InRange(weight * (after - score), 0.01m, bound);
        }
    }

    [Fact]
    public void CriticalErrorsAndMissingEvidenceComeBeforeOptimizations()
    {
        var tasks = Execution.Select(suite.Definition, "area.server");
        Observation[] observations = [.. tasks.Skip(1).SelectMany(t => Execution.Samples(t).Select(s => t.Id == "server.playing-500"
            ? new Observation(s, Verdict.Critical, [], [], ["Service crashed."])
            : Sample(t, s.Repetition, t.Category is "accounts" or "shards" ? BenchmarkSuiteTests.Best(suite, t) : Values(tick: 50))))];
        var findings = Opportunities.Rank(Run("a", observations, "area.server"));
        Assert.Equal([FindingKind.Correctness, FindingKind.MissingEvidence, FindingKind.Optimization], findings.Select(f => f.Kind).Distinct());
        Assert.Equal(["server.playing-500"], findings[0].Tasks);
        Assert.Null(findings[0].Gain);
        Assert.Equal(["server.smoke"], findings[1].Tasks);
        // Reserved and diagnostic tasks can miss limits but never offer points.
        var reserved = Execution.Select(suite.Definition, "study.reserved")[0];
        Assert.DoesNotContain(Opportunities.Rank(Run("a", [Sample(reserved, 1, Values(tick: 50))], reserved.Id)), f => f.Gain > 0);
    }

    [Fact]
    public void AClientThatTheGameStoppedLosesAllPointsOfItsTaskOnce()
    {
        Observation[] observations = [.. Execution.Select(suite.Definition, "area.client").SelectMany(t => Execution.Samples(t).Select(s =>
            t.Id == "client.crowd-1000"
                ? new Observation(s, Verdict.Failed, [], [], ["The client did not finish."]) { Unfinished = true }
                : new Observation(s, Verdict.Passed,
                    new() { ["frame_p95_ms"] = 12, ["frame_p99_ms"] = 20, ["frame_stalls_per_minute"] = 0, ["detail.gpuP95Ms"] = 2 },
                    new() { ["shown"] = 1500, ["mobs"] = 200, ["effects"] = 3, ["replays"] = 2 }, [])))];
        var run = Run("a", observations, "area.client");
        var findings = Opportunities.Rank(run);
        decimal weight = suite.Definition.Areas["client"];
        Assert.Equal(weight * (100 - run.Report.Scores!.Areas["client"]) / 100, findings.Sum(f => f.Gain!.Value), 10);
        Assert.Equal((FindingKind.Correctness, weight * 0.12m), (findings[0].Kind, findings[0].Gain));
        Assert.Contains("client.crowd-1000", findings[0].Title);
        Assert.DoesNotContain(findings.Skip(1), f => f.Tasks.Contains("client.crowd-1000"));
    }

    // Real files in the layout that the runner archives.
    private string Archive(string artifacts, double tick)
    {
        string id = Guid.NewGuid().ToString("N");
        string folder = Path.Combine(artifacts, "runs", id);
        var task = suite.Definition.Tasks[0];
        var stamp = Stamp() with { SuiteHash = Files.Fingerprint(suite) };
        var run = Execution.Open(folder, suite, stamp, "quick", false);
        string attempt = Guid.NewGuid().ToString("N");
        run.Attempts.Add(new(new(task.Id, task.Seeds[0], 1), attempt, "measured", 0) { Seconds = 90 });
        Files.Write(Path.Combine(folder, "execution.json"), run);
        string raw = Directory.CreateDirectory(Path.Combine(folder, attempt)).FullName;
        var summary = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "smoke.json")))!;
        summary["commit"] = stamp.Commit;
        summary["treeDirty"] = false;
        summary["verdict"]!.AsArray().Single(r => r!["rule"]!.GetValue<string>() == Tick)!["measured"] = tick;
        Files.Write(Path.Combine(raw, "summary.json"), summary);
        Files.Write(Path.Combine(raw, "background.json"), new { processors = 0.1, graphicsPercent = 0 });
        File.WriteAllText(Path.Combine(raw, "worker-performance.jsonl"), "{}\n");
        Files.Write(Path.Combine(raw, "generator-report.json"), new
        {
            serviceLogs = new { },
            configuration = new { seed = task.Seeds[0], workload = "mixed-gameplay", steadyDurationSeconds = task.DurationSeconds },
            bots = new { requestedBots = 10, joinedBots = 10, completedBots = 10 },
            gameplay = new { operations = new { equip = new { successes = 200 } } }
        });
        Report.FromRun(folder).Save(folder);
        return folder;
    }

    // Windows refuses to move what a virus scanner still reads, with either exception.
    [Fact]
    public void AMoveOfNewFilesWaitsUntilTheyAreReleased()
    {
        int tries = 0;
        Files.MoveNew(() =>
        {
            tries++;
            if (tries == 1)
            {
                throw new IOException("held");
            }
            if (tries == 2)
            {
                throw new UnauthorizedAccessException("held");
            }
        });
        Assert.Equal(3, tries);
        Assert.Throws<InvalidDataException>(() => Files.MoveNew(() => throw new InvalidDataException("not held")));
    }

    [Fact]
    public void AReimportedRunGivesTheSameDashboardAndScore()
    {
        string first = root.CreateSubdirectory("first").FullName;
        string second = root.CreateSubdirectory("second").FullName;
        string source = Archive(first, 16);
        Dashboard.Write(first, null);
        using (var index = new History(Path.Combine(second, "runs")))
        {
            index.Store(SavedRun.Import(source, Path.Combine(second, "runs")));
            index.Store(SavedRun.Import(source, Path.Combine(second, "runs")));
            Assert.Single(index.List());
        }
        string html = File.ReadAllText(Dashboard.Write(second, null));
        foreach (string name in new[] { "dashboard.json", "dashboard.md", "index.html" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(first, "dashboard", name)), File.ReadAllBytes(Path.Combine(second, "dashboard", name)));
        }
        Assert.DoesNotContain("__DATA__", html);
        // The saved page has no token, so it cannot start a run.
        Assert.Contains("const token = null;", html);
        var run = Assert.Single(Files.Read<DashboardData>(Path.Combine(second, "dashboard", "dashboard.json")).Runs);
        Assert.Equal(Verdict.Passed, run.Verdict);
        Assert.Equal(90, run.Seconds);
        Assert.Contains("Suite v1 is a draft.", run.Unofficial);
        Assert.Contains(run.Missing, m => m.Contains("server.playing-1000", StringComparison.Ordinal));
        Assert.Contains(run.Links.Keys, k => k.EndsWith("tick phases", StringComparison.Ordinal));

        // A source that lost its evidence must not replace the good copy.
        string copy = Path.Combine(second, "runs", run.Id);
        Directory.Delete(Path.GetDirectoryName(Directory.GetFiles(source, "background.json", SearchOption.AllDirectories).Single())!, true);
        Assert.Equal(Verdict.Incomplete, Report.FromRun(source).Scores!.Verdict);
        Assert.Equal(Verdict.Passed, SavedRun.Import(source, Path.Combine(second, "runs")).Scores!.Verdict);
        var changed = Files.Read<Execution>(Path.Combine(copy, "execution.json"));
        Files.Write(Path.Combine(copy, "execution.json"), changed with { StartedUtc = changed.StartedUtc.AddDays(1) });
        Assert.Throws<InvalidDataException>(() => SavedRun.Import(source, Path.Combine(second, "runs")));
    }

    [Fact]
    public void TheDashboardKeepsDamagedRunsVisibleAndEscapesSavedText()
    {
        string artifacts = root.FullName;
        string good = Path.GetFileName(Archive(artifacts, 8));
        string damaged = Archive(artifacts, 8);
        File.WriteAllText(Path.Combine(damaged, "manifest.json"), "{");
        Directory.CreateDirectory(Path.Combine(artifacts, "integrated", Guid.NewGuid().ToString("N")));
        File.WriteAllText(Path.Combine(artifacts, "baselines.json"), "{");
        const string hostile = "</script><img src=x>";
        var live = new LiveReport(Guid.NewGuid().ToString("N"), "smoke", "normal", "", false, Verdict.Critical,
            [new("client", "BenchA.p99Ms", 30, 0.01, 25, "BenchA.json"), new("server", "remaining players", 1, 0, 0, "worker")], null, [hostile])
        { Commit = "abc", Started = new(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc), Machine = hostile, Suite = "v1", Comparable = "same" };
        string folder = Directory.CreateDirectory(Path.Combine(artifacts, "integrated", live.Id)).FullName;
        Files.Write(Path.Combine(folder, "integrated.json"), live);
        string target = Directory.CreateDirectory(Path.Combine(artifacts, "integrated", "target-1")).FullName;
        Files.Write(Path.Combine(target, "target.json"), new TargetReport(true, true, null, [live with { Commit = "passed" }]));

        string html = File.ReadAllText(Dashboard.Write(artifacts, live.Id));
        Assert.DoesNotContain(hostile, html);
        Assert.DoesNotContain(hostile, File.ReadAllText(Path.Combine(artifacts, "dashboard", "dashboard.md")));
        // Meeting most requirements is no score.
        Assert.StartsWith("smoke normal, provisional Critical. Requirements met: client 0 of 1, server 0 of 1.", live.Description());
        var data = DashboardData.Load(artifacts, live.Id);
        Assert.All(data.Runs, run => Assert.Empty(run.AreaScores));
        Assert.Equal(2, data.Runs.Length);
        Assert.Equal(3, data.Problems.Length);
        var run = data.Runs.Single(r => r.Id == live.Id);
        // Another build passed the target. That says nothing about this one.
        Assert.False(run.Target.Passed);
        Assert.Contains("commit passed", run.Target.Reason);
        Assert.Equal([hostile], run.Critical);
        Assert.Equal([FindingKind.Correctness, FindingKind.Correctness, FindingKind.Optimization], run.Findings.Select(f => f.Kind));
        Assert.Contains("Critical errors | 1", Dashboard.Markdown(data));
        Assert.Equal(good, DashboardData.Load(artifacts).Selected);
        Assert.Throws<InvalidDataException>(() => DashboardData.Load(artifacts, "missing"));
    }

    [Fact]
    public void EachEnvironmentHasOneBaselineForItsNewestRun()
    {
        string artifacts = root.FullName;
        string[] ids = [.. new[] { 8.0, 16.0, 24.0 }.Select(tick => Path.GetFileName(Archive(artifacts, tick)))];
        Baselines.Set(artifacts, ids[0]);
        Baselines.Set(artifacts, ids[1]);
        Assert.Equal([ids[1]], Baselines.Read(artifacts));
        var (before, after) = Baselines.Latest(artifacts, SavedRun.ReadAll(artifacts, []));
        Assert.Equal(ids[1], before.Report.Id);
        Assert.Equal(ids[2], after.Report.Id);
        Assert.Throws<InvalidDataException>(() => Baselines.Set(artifacts, Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void LiveRunsNeedCompleteQuietEvidenceToConfirmAChange()
    {
        LiveReport Live(string commit, double p99) => new(Guid.NewGuid().ToString("N"), "smoke", "normal", "", false, Verdict.Passed,
            [new("client", "BenchA.p99Ms", p99, 0.01, 25, "BenchA.json")], null, [])
        { Commit = commit, Dirty = false, Started = new(2026, 12, 21, 1, minutes++, 0, DateTimeKind.Utc), Comparable = "same" };
        LiveReport[] before = [Live("a", 10), Live("a", 11), Live("a", 10)];
        LiveReport[] after = [Live("b", 20), Live("b", 21), Live("b", 20)];
        Change Judge(params LiveReport[] later)
        {
            SavedRun[] runs = [.. before.Concat(later).Select(SavedRun.From)];
            return Assert.Single(Comparison.Create(runs[0], runs[3], runs).Values).Change;
        }
        Assert.Equal(Change.Regressed, Judge(after));
        Assert.Equal(Change.Unconfirmed, Judge([.. after.Select(r => r with { LoadWarning = Report.HighLoad })]));
        Assert.Equal(Change.Unconfirmed, Judge([.. after.Select(r => r with { Status = Verdict.Incomplete })]));

        // Judging again with less evidence keeps the fuller report.
        SavedRun.StoreLive(root.FullName, before[0]);
        Assert.Throws<InvalidDataException>(() => SavedRun.StoreLive(root.FullName, before[0] with { Status = Verdict.Incomplete, Checks = [] }));
        Assert.Equal(Verdict.Passed, SavedRun.Find(root.FullName, before[0].Id).Live!.Status);
    }

    [Fact]
    public void LostWorkOutranksSpeedWhenATaskMissesBoth()
    {
        var task = suite.Definition.Tasks.Single(t => t.Id == "server.playing-1000");
        var run = Run("a", [.. Enumerable.Range(1, 3).Select(i =>
            Sample(task, i, Values(tick: 50), Verdict.Failed, "bot_failures 3 misses 0 count."))], task.Id);
        var findings = Opportunities.Rank(run);
        Assert.Equal(FindingKind.Correctness, findings[0].Kind);
        Assert.Contains(task.Id, findings[0].Title);
        Assert.Contains("bot_failures 3 misses 0 count.", findings[0].Measured);
    }

    [Fact]
    public void AMissedRuleThatTheTaskDoesNotScoreStillHoldsBackItsPoints()
    {
        var task = suite.Definition.Tasks.Single(t => t.Id == "server.login-burst-2000");
        var run = Run("a", [.. Enumerable.Range(1, 3).Select(i =>
            Sample(task, i, BenchmarkSuiteTests.Best(suite, task), Verdict.Failed, Tick + " 50 misses 33.34 ms."))], task.Id);
        var finding = Assert.Single(Opportunities.Rank(run));
        Assert.Equal("Fix " + Tick, finding.Title);
        Assert.Equal(Opportunities.Share(suite.Definition, task) / 2, finding.Gain!.Value, 10);
        // Another engine lost its points by other rules.
        var older = run with { Execution = run.Execution! with { Environment = run.Execution.Environment with { Engine = "1.3" } } };
        Assert.Empty(Opportunities.Rank(older));
    }

    [Fact]
    public void ATinyGainIsNotShownAsNothing()
    {
        var task = suite.Definition.Tasks.Single(t => t.Id == "server.smoke");
        var run = Run("a", [.. Enumerable.Range(1, 3).Select(i => Sample(task, i, Values(2, 40, 29.999m)))], task.Id);
        var finding = Assert.Single(Opportunities.Rank(run));
        Assert.Contains("less than 0.01 points", Assert.Single(finding.Next));
    }

    [Theory]
    [InlineData(600, "movement is the largest")]
    [InlineData(3, "Look for waits")]
    public void AHypothesisNamesAPhaseOnlyWhenThePhasesCanExplainTheTick(int cost, string expected)
    {
        var values = Values(tick: 50);
        values["detail.phaseMsPerSecond.movement"] = cost;
        values["detail.phaseMsPerSecond.chat"] = 1;
        var run = Run("a", [.. Enumerable.Range(1, 3).Select(i => Sample(suite.Definition.Tasks[0], i, values))]);
        var finding = Opportunities.Rank(run).Single(f => f.Title == "Lower " + Tick);
        Assert.Contains(expected, Assert.Single(finding.Hypotheses));
        Assert.DoesNotContain(finding.Measured, m => m.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void ScalingCurvesHoldEverythingButThePopulationConstant()
    {
        string file = Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "replication.json");
        using (var index = new History(Path.Combine(root.FullName, "runs")))
        {
            index.Store(Import.Read(file));
        }
        var curve = Assert.Single(DashboardData.Load(root.FullName).Runs).Curve;
        Assert.All(curve.GroupBy(p => p.Series), s => Assert.True(s.Select(p => p.Players).Distinct().Count() > 1));
        Assert.All(curve, p => Assert.Contains("tickP99Ms", p.Values.Keys));
    }
}
