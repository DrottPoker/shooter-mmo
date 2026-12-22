using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkScoringTests
{
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();
    private BenchmarkTask Smoke => suite.Definition.Tasks[0];

    private Observation Good(BenchmarkTask task, Workload workload, int repeat = 1, ResolvedSuite? definition = null) =>
        new(new(task.Id, 1337, repeat), Verdict.Passed, BenchmarkSuiteTests.Best(definition ?? suite, task), task.Activity.ToDictionary(a => a, _ => Math.Max(workload.Bots, 500)), []);

    [Fact]
    public void CurvesClampAtBothEndsAndInterpolateInBothDirections()
    {
        foreach (var metric in suite.Definition.Metrics)
        {
            Assert.Equal(metric.Curve[0].Points, Scoring.Points(metric, -1));
            Assert.Equal(metric.Curve[^1].Points, Scoring.Points(metric, 5000));
            foreach (var point in metric.Curve)
            {
                Assert.Equal(point.Points, Scoring.Points(metric, point.Value));
            }
            foreach (var (left, right) in metric.Curve.Zip(metric.Curve.Skip(1)))
            {
                decimal middle = (left.Value + right.Value) / 2;
                Assert.Equal((left.Points + right.Points) / 2, Scoring.Points(metric, middle));
            }
        }
    }

    [Theory]
    [InlineData(50, 18)]
    [InlineData(40, 24)]
    public void ImprovementsCountEvenWhenTheTaskStillFails(int tick, int points)
    {
        var metric = suite.Definition.Metrics[0] with { Weight = 100 };
        var spec = suite with { Definition = suite.Definition with { Metrics = [metric] } };
        var observation = Good(Smoke, suite.Workloads[Smoke.Id]);
        observation.Values[metric.Name] = tick;
        var card = Scoring.Evaluate(spec, "quick", [observation], true);
        Assert.Equal(Verdict.Failed, card.Verdict);
        Assert.Equal(points, Assert.Single(card.Tasks).Score);
        Assert.Empty(card.Areas);
        Assert.Null(card.OfficialScore);
    }

    [Fact]
    public void MedianNeverHidesAFailureAndCriticalOutranksMissing()
    {
        var samples = Enumerable.Range(1, 3).Select(i => Good(Smoke, suite.Workloads[Smoke.Id], i)).ToArray();
        samples[0].Values["simulation_tick_p99_ms"] = 50;
        var card = Scoring.Evaluate(suite, Smoke.Id, samples, true);
        Assert.Equal(Verdict.Failed, card.Verdict);
        Assert.Equal(40m, card.Tasks[0].Score);
        Assert.Equal(new Distribution(10, 10, 50), card.Tasks[0].Metrics["simulation_tick_p99_ms"]);
        Assert.Equal(Verdict.Incomplete, Scoring.Evaluate(suite, Smoke.Id, samples[..2], true).Verdict);
        samples[0].Values.Clear();
        samples[0] = samples[0] with { Verdict = Verdict.Critical };
        var critical = Scoring.Evaluate(suite, Smoke.Id, samples[..2], true);
        Assert.Equal(Verdict.Critical, critical.Verdict);
        Assert.Null(critical.Tasks[0].Score);
    }

    [Fact]
    public void OnlyTheCompleteReleasedReferenceMixEarnsTheWeightedTotal()
    {
        string[] names = ["server", "client", "end-to-end"];
        var tasks = suite.Definition.Tasks.Take(3).Select((t, i) =>
            t with { Category = names[i], Weight = 100, Repetitions = 1 }).ToArray();
        var released = suite with
        {
            Definition = suite.Definition with
            {
                Released = true,
                Areas = new() { ["server"] = 35, ["client"] = 25, ["end-to-end"] = 40 },
                Categories = names.Select(n => new Category(n, n, 100)).ToArray(),
                Metrics = [.. suite.Definition.Metrics,
                    .. suite.Definition.MetricsFor("server").Select(m => m with { Area = "end-to-end" })],
                Tasks = tasks
            }
        };
        // The client area is measured by its own metrics.
        var samples = tasks.Select(t => Good(t, released.Workloads[t.Id], definition: released)).ToArray();
        samples[2].Activity["completed"] = 0;
        Assert.Equal(76m, Scoring.Evaluate(released, "full", samples, true).OfficialScore);
        Assert.Null(Scoring.Evaluate(released, "full", samples, false).OfficialScore);
        Assert.Null(Scoring.Evaluate(released, "full", samples[..2], true).OfficialScore);
        samples[1] = samples[1] with { Verdict = Verdict.Critical };
        Assert.Null(Scoring.Evaluate(released, "full", samples, true).OfficialScore);
    }

    [Fact]
    public void AllObservationsMustBeValidAndActive()
    {
        var tasks = suite.Definition.Tasks;
        for (int i = 0; i < tasks.Length; i++)
        {
            tasks[i] = tasks[i] with { Repetitions = 1 };
        }
        var samples = tasks.Select(t => Good(t, suite.Workloads[t.Id])).ToArray();
        ScoreCard Calculate() => Scoring.Evaluate(suite, "full", samples, true);
        Assert.Null(Calculate().OfficialScore);
        Assert.Equal(100m, Calculate().Areas["server"]);
        Assert.Equal(100m, Calculate().Areas["client"]);
        samples[3].Activity["steps"] = 0;
        var failed = Calculate();
        Assert.Equal(Verdict.Failed, failed.Verdict);
        Assert.Equal(79m, failed.Areas["server"]);
        Assert.Equal(100m, failed.Areas["client"]);
        Assert.Equal(Files.Fingerprint(failed), Files.Fingerprint(Calculate()));
        samples[0].Values.Clear();
        Assert.Equal(["client"], Calculate().Areas.Keys);
        Assert.Equal(Verdict.Incomplete, Calculate().Verdict);
        samples[1] = samples[1] with { Verdict = Verdict.Invalid };
        Assert.Equal(Verdict.Invalid, Calculate().Verdict);
    }

    [Theory]
    [InlineData("generator_poll_lateness_p99_ms", "Invalid")]
    [InlineData("network_proxy_lateness_p99_ms", "Invalid")]
    [InlineData("item_invariant_violations", "Critical")]
    [InlineData("snapshot_drops", "Failed")]
    public void LoadVerdictsRetainTheReason(string rule, string expected)
    {
        var path = Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "smoke.json");
        var rules = JsonNode.Parse(File.ReadAllText(path))!["verdict"]!.AsArray();
        var entry = rules.Single(n => n!["rule"]!.GetValue<string>() == rule)!;
        entry["passed"] = false;
        entry["measured"] = 100;
        var result = LoadEvidence.Judge(new(Smoke.Id, 1337, 1), JsonSerializer.SerializeToElement(rules), "none");
        Assert.Equal(expected, result.Verdict.ToString());
        Assert.Contains(result.Reasons, message => message.Contains(rule));
    }

    [Fact]
    public void MissingLaterEvidenceDoesNotEraseACriticalFinding()
    {
        using var rules = JsonDocument.Parse("""
            [{"rule":"item_invariant_violations","unit":"count","passed":false,"measured":1,"limit":0},{}]
            """);
        var result = LoadEvidence.Judge(new(Smoke.Id, 1337, 1), rules.RootElement, "none");
        Assert.Equal(Verdict.Critical, result.Verdict);
        Assert.Contains("Malformed quality measurement.", result.Reasons);
    }
}
