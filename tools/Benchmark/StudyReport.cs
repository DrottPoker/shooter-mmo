using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

internal sealed record MeasurementRow(string Name, string Source, string Status, string[] Notes,
    Dictionary<string, decimal> Metrics);

internal static class StudyReport
{
    internal static void Save(string directory, Report report)
    {
        if (report.Scores == null)
        {
            return;
        }
        var rows = report.Scores.Tasks.Select(task => new MeasurementRow(task.Id, report.Commit ?? "unknown",
            task.Verdict.ToString(), [.. report.Warnings, .. task.Reasons],
            task.Metrics.ToDictionary(p => p.Key, p => p.Value.Median))).ToArray();
        Write(directory, report.Selection, rows);
    }

    internal static int Analyze(string root, IEnumerable<string> sources)
    {
        string folder = Path.Combine(root, "artifacts", "benchmarks", "analysis", Guid.NewGuid().ToString("N"));
        var rows = sources.SelectMany(Read).ToArray();
        if (rows.Length == 0)
        {
            throw new InvalidDataException("No measured scenarios.");
        }
        Directory.CreateDirectory(folder);
        Files.Write(Path.Combine(folder, "measurements.json"), rows);
        Write(folder, "Local diagnostics", rows);
        foreach (var row in rows)
        {
            Console.WriteLine($"{row.Name} {row.Status} {string.Join(" ", row.Notes)}");
        }
        return 0;
    }

    internal static IEnumerable<MeasurementRow> Read(string source)
    {
        string folder = Directory.Exists(source) ? source : Path.GetDirectoryName(Path.GetFullPath(source))!;
        var report = Import.Read(source);
        var notes = report.Warnings.ToList();
        string commit = report.Commit ?? "unknown";
        if (report.Kind == "crowd" && report.Selection == "client-route")
        {
            yield return new("World", commit, "Diagnostic", [.. notes],
                report.Values.Where(p => !p.Key.Contains('.')).ToDictionary());
            foreach (var group in report.Values.Where(p => p.Key.Contains('.')).GroupBy(p => p.Key.Split('.')[0]))
            {
                if (group.Key != "frameMs")
                {
                    yield return new(group.Key, commit, "Diagnostic", [],
                        group.ToDictionary(p => p.Key[(group.Key.Length + 1)..], p => p.Value));
                }
            }
            yield break;
        }
        if (report.Kind == "replication")
        {
            string path = Directory.Exists(source) ? Path.Combine(source, "result.json") : source;
            using var replication = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var layout in replication.RootElement.GetProperty("layouts").EnumerateArray())
            {
                string name = layout.GetProperty("name").GetString()!;
                var metrics = report.Values.Where(p => p.Key.StartsWith(name + ".", StringComparison.Ordinal))
                    .ToDictionary(p => p.Key[(name.Length + 1)..], p => p.Value);
                metrics["players"] = layout.GetProperty("players").GetInt32();
                metrics["movingPlayers"] = layout.GetProperty("movingPlayers").GetInt32();
                yield return new(name, commit, "Isolated", [.. notes], metrics);
            }
            if (replication.RootElement.TryGetProperty("tickSampling", out var sampling) && sampling.ValueKind == JsonValueKind.Object)
            {
                decimal Average(string name) => sampling.GetProperty(name).EnumerateArray().Average(e => e.GetDecimal());
                yield return new("Tick sampling", commit, "Paired", [.. notes], new()
                {
                    ["histogramOnlyNs"] = Average("histogramOnlyNs"),
                    ["histogramAndSamplesNs"] = Average("histogramAndSamplesNs"),
                    ["extraNsPerTick"] = sampling.GetProperty("extraNsPerTick").GetDecimal()
                });
            }
            yield break;
        }
        if (report.Kind != "load" || !Directory.Exists(source) && Path.GetFileName(source) != "summary.json")
        {
            yield return new(report.Selection, commit, "Partial", [.. notes], report.Values);
            yield break;
        }
        string generator = Path.Combine(folder, "generator-report.json");
        if (!File.Exists(generator) || !File.Exists(Path.Combine(folder, "worker-performance.jsonl")))
        {
            throw new InvalidDataException("Load analysis needs the run directory with raw worker intervals and generator report.");
        }
        using var document = JsonDocument.Parse(File.ReadAllText(generator));
        var data = document.RootElement;
        using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "summary.json")));
        var load = summary.RootElement;
        var evidence = LoadEvidence.Judge(new(report.Selection, 0, 0), load.GetProperty("verdict"),
            LoadEvidence.Network(load), load.GetProperty("mode").GetString() == "worker-only");
        var status = evidence.Verdict;
        notes.AddRange(evidence.Reasons);
        if (load.GetProperty("result").GetString() == "could not measure" && status < Verdict.Invalid)
        {
            status = Verdict.Invalid;
        }
        if (load.GetProperty("result").GetString() != "passed" && status == Verdict.Passed)
        {
            status = Verdict.Failed;
        }
        if ((!data.TryGetProperty("serviceLogs", out var logs) || logs.ValueKind != JsonValueKind.Object)
            && status < Verdict.Incomplete)
        {
            status = Verdict.Incomplete;
            notes.Add("Missing service judgment.");
        }
        string before = Path.Combine(folder, "machine-before.json");
        if (File.Exists(before))
        {
            using var loadBefore = JsonDocument.Parse(File.ReadAllText(before));
            if (loadBefore.RootElement.GetProperty("processors").GetDouble() > 2.5 ||
                loadBefore.RootElement.GetProperty("largest").GetDouble() > 0.75)
            {
                notes.Add("High background load.");
            }
        }
        var values = evidence.Values;
        int seconds = data.GetProperty("configuration").GetProperty("steadyDurationSeconds").GetInt32();
        bool recovery = File.Exists(Path.Combine(folder, "recovery.json"));
        var issue = ServerMeasurements.Collect(folder, data, values, recovery ? 30 : 0);
        if (issue is { } problem)
        {
            notes.Add(problem.Reason);
            if (problem.Status > status)
            {
                status = problem.Status;
            }
        }
        if (!recovery && seconds >= 1800)
        {
            notes.Add("No recovery observation.");
        }
        var activity = new Dictionary<string, int>();
        LoadEvidence.Activity(data, load, activity);
        foreach (var (key, value) in activity)
        {
            values["detail.activity." + key] = value;
        }
        yield return new($"{report.Selection} ({seconds}s)", commit, status.ToString(), [.. notes], values);
    }

    internal static void Write(string folder, string title, IReadOnlyList<MeasurementRow> rows)
    {
        static string Text(string value) => WebUtility.HtmlEncode(value);
        static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        var html = new StringBuilder("""
            <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
            <title>Benchmark results</title><style>
            body{font:15px system-ui;color:#192f45;margin:3vw;background:#f5f8fb}h1{font-size:30px}
            table{border-collapse:collapse;background:white;font-variant-numeric:tabular-nums;width:100%}
            th,td{padding:10px 14px;border:1px solid #dfe6ed;text-align:right;white-space:nowrap}
            th{text-align:left;position:sticky;left:0;background:#fff}thead th{background:#173651;color:white;top:0;z-index:2}
            td{background:linear-gradient(to right,#b5e5de var(--w),transparent var(--w))}
            .bad{color:#9e371d}small{display:block;color:#a6e2d7}details{margin:.5rem}section{overflow:auto;max-height:75vh}
            input{padding:8px;margin-bottom:12px;width:18em}p{max-width:80em;line-height:1.55}</style>
            """);
        html.Append("<h1>").Append(Text(title)).Append("</h1><p>Diagnostic measurements. Read each row across. Bars show magnitude relative to the largest absolute value on that row. A blank cell means unavailable. Tick bounds are histogram ceilings. Sample p99 is the worst interval's measured percentile. Database counts cover the entire run. Review warnings before comparing.</p>");
        foreach (var row in rows)
        {
            if (row.Notes.Length > 0)
            {
                html.Append("<details class=bad><summary>").Append(Text(row.Name)).Append(" - ")
                    .Append(Text(row.Status)).Append("</summary>").Append(Text(string.Join(" ", row.Notes))).Append("</details>");
            }
        }
        html.Append("<input type=search placeholder='Filter measurements' aria-label='Filter measurements'><section><table><thead><tr><th>Measurement</th>");
        foreach (var row in rows)
        {
            html.Append("<th>").Append(Text(row.Name)).Append("<small>").Append(Text(row.Status))
                .Append(" · ").Append(Text(row.Source[..Math.Min(row.Source.Length, 8)])).Append("</small></th>");
        }
        html.Append("</tr></thead><tbody>");
        foreach (string key in rows.SelectMany(r => r.Metrics.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            decimal max = rows.Max(r => Math.Abs(r.Metrics.GetValueOrDefault(key)));
            string label = key switch
            {
                "simulation_tick_p99_ms" or "workerTickP99Ms" => "Tick p99 upper bound (ms)",
                _ => key.Replace("detail.", "", StringComparison.Ordinal)
            };
            html.Append("<tr><th>").Append(Text(label)).Append("</th>");
            foreach (var row in rows)
            {
                if (!row.Metrics.TryGetValue(key, out decimal value))
                {
                    html.Append("<td></td>");
                    continue;
                }
                html.Append("<td style='--w:").Append(Number(max == 0 ? 0 : Math.Abs(value) / max * 100))
                    .Append("%'>").Append(Number(value)).Append("</td>");
            }
            html.Append("</tr>");
        }
        html.Append("""
            </tbody></table></section><script>
            document.querySelector('input').oninput=e=>{for(const r of document.querySelectorAll('tbody tr'))
            r.hidden=!r.cells[0].textContent.toLowerCase().includes(e.target.value.toLowerCase())}
            </script></html>
            """);
        string path = Path.Combine(folder, "report.html");
        File.WriteAllText(path, html.ToString());
        Console.WriteLine($"Report: {path}");
    }
}
