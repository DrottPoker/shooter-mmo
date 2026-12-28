using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mmorpg.Tools.ControlPanel.Operations;

internal sealed record DashboardName(string Uid, string Title);
internal sealed record DashboardVariable(string Name, IReadOnlyList<string> Values, string Selected);
internal sealed record DashboardStep(string Color, double? From);
internal sealed record DashboardSeries(string Name, double?[] Values, bool IsLimit);
internal sealed record DashboardTable(string[] Columns, string[][] Rows);
internal sealed record DashboardPanel(string Type, string Title, string Description, int Width, int Height, string? Unit, int? Decimals,
    DashboardStep[] Steps, DashboardSeries[] Series, DashboardTable? Table, IReadOnlyList<LogEntry>? Logs, string? Problem);
internal sealed record DashboardRow(string Title, DashboardPanel[] Panels);
internal sealed record DashboardAnswer(string Uid, string Title, long Start, int StepSeconds, DashboardVariable[] Variables, DashboardRow[] Rows, string? Problem);

// Draws nothing itself: it answers the queries of the Grafana dashboards in the repository, so the panel and
// Grafana always show the same charts and a new chart is added in one place.
internal sealed partial class DashboardReader(string root, IMonitoring monitoring)
{
    private const string All = "";
    private const int Points = 180;
    private const int LogLines = 50;
    // The export interval of the services. A shorter step only repeats values.
    private const int MinimumStepSeconds = 10;
    private readonly string folder = Path.Combine(root, "observability", "grafana", "dashboards");

    // The overview comes first.
    internal DashboardName[] List() => [.. Models().Select(m => new DashboardName(Text(m, "uid"), Text(m, "title")))
        .OrderBy(d => d.Uid != "mmorpg-playtest").ThenBy(d => d.Title, StringComparer.Ordinal)];

    // Null when no dashboard has the id.
    internal async Task<DashboardAnswer?> Read(string uid, TimeSpan window, IReadOnlyDictionary<string, string> chosen, CancellationToken token)
    {
        if (Models().Where(m => Text(m, "uid") == uid).Select(m => (JsonElement?)m).FirstOrDefault() is not { } model)
        {
            return null;
        }
        int step = Math.Max(MinimumStepSeconds, (int)Math.Ceiling(window.TotalSeconds / Points));
        // Ends now also when the steps are long, so the latest errors and values are always in the period.
        var end = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / MinimumStepSeconds * MinimumStepSeconds);
        var start = end.AddSeconds(-(double)step * (int)(window.TotalSeconds / step));

        List<DashboardVariable> variables = [];
        string? problem = null;
        try
        {
            foreach (var variable in model.GetProperty("templating").GetProperty("list").EnumerateArray())
            {
                variables.Add(await Variable(variable, variables, chosen, start, end, token));
            }
        }
        catch (MonitoringException ex)
        {
            problem = ex.Message;
        }

        List<(string Title, List<Task<DashboardPanel>> Panels)> rows = [];
        foreach (var panel in model.GetProperty("panels").EnumerateArray())
        {
            if (Text(panel, "type") == "row")
            {
                rows.Add((Text(panel, "title"), []));
                continue;
            }
            if (rows.Count == 0)
            {
                rows.Add(("", []));
            }
            rows[^1].Panels.Add(problem == null ? Panel(panel, variables, start, end, TimeSpan.FromSeconds(step), token)
                : Task.FromResult(Describe(panel) with { Problem = problem }));
        }
        List<DashboardRow> answers = [];
        foreach (var (title, panels) in rows)
        {
            answers.Add(new(title, await Task.WhenAll(panels)));
        }
        return new(uid, Text(model, "title"), start.ToUnixTimeSeconds(), step, [.. variables], [.. answers], problem);
    }

    private IEnumerable<JsonElement> Models()
    {
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            yield return document.RootElement.Clone();
        }
    }

    private async Task<DashboardVariable> Variable(JsonElement variable, List<DashboardVariable> earlier,
        IReadOnlyDictionary<string, string> chosen, DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        string name = Text(variable, "name");
        var query = LabelValuesQuery().Match(Text(variable.GetProperty("query"), "query"));
        if (!query.Success)
        {
            throw new InvalidDataException($"The control panel cannot read the dashboard variable {name}.");
        }
        var values = await monitoring.LabelValues(Fill(query.Groups["selector"].Value, earlier), query.Groups["label"].Value, start, end, token);
        // Only a value that exists goes into a query.
        return new(name, values, chosen.TryGetValue(name, out string? wanted) && values.Contains(wanted) ? wanted : All);
    }

    private async Task<DashboardPanel> Panel(JsonElement panel, List<DashboardVariable> variables, DateTimeOffset start, DateTimeOffset end,
        TimeSpan step, CancellationToken token)
    {
        var description = Describe(panel);
        try
        {
            var targets = panel.GetProperty("targets").EnumerateArray()
                .Select(t => (Query: Fill(Text(t, "expr"), variables), Legend: Text(t, "legendFormat"))).ToArray();
            switch (description.Type)
            {
                case "logs":
                    return description with { Logs = await monitoring.Logs(targets[0].Query, start, end, LogLines, token) };
                case "table":
                    return description with { Table = Table(panel, await monitoring.Now(targets[0].Query, token)) };
                case "stat" or "timeseries":
                    var limits = Limits(panel);
                    var series = await Task.WhenAll(targets.Select(async t => (await monitoring.Range(t.Query, start, end, step, token))
                        .Select(s => Named(s, t.Legend, description.Title, limits))));
                    return description with { Series = [.. series.SelectMany(s => s)] };
                default:
                    return description with { Problem = "Open this chart in Grafana." };
            }
        }
        catch (MonitoringException ex)
        {
            return description with { Problem = ex.Message };
        }
    }

    private static DashboardPanel Describe(JsonElement panel)
    {
        var position = panel.GetProperty("gridPos");
        JsonElement defaults = default;
        bool hasDefaults = panel.TryGetProperty("fieldConfig", out var config) && config.TryGetProperty("defaults", out defaults);
        var steps = hasDefaults && defaults.TryGetProperty("thresholds", out var thresholds)
            ? thresholds.GetProperty("steps").EnumerateArray().Select(s => new DashboardStep(Text(s, "color"),
                s.GetProperty("value") is { ValueKind: JsonValueKind.Number } from ? from.GetDouble() : null)) : [];
        return new(Text(panel, "type"), Text(panel, "title"), Text(panel, "description"), position.GetProperty("w").GetInt32(), position.GetProperty("h").GetInt32(),
            hasDefaults && defaults.TryGetProperty("unit", out var unit) ? unit.GetString() : null,
            hasDefaults && defaults.TryGetProperty("decimals", out var decimals) ? decimals.GetInt32() : null, [.. steps], [], null, null, null);
    }

    // Grafana draws a limit, such as the tick budget, as a dashed line.
    private static HashSet<string> Limits(JsonElement panel) => panel.TryGetProperty("fieldConfig", out var config) && config.TryGetProperty("overrides", out var overrides)
        ? [.. overrides.EnumerateArray().Where(o => o.GetProperty("properties").EnumerateArray().Any(p => Text(p, "id") == "custom.lineStyle"))
            .Select(o => Text(o.GetProperty("matcher"), "options"))] : [];

    private static DashboardSeries Named(MetricSeries series, string legend, string title, HashSet<string> limits)
    {
        string name = legend.Length != 0 ? LegendLabel().Replace(legend, m => series.Labels.GetValueOrDefault(m.Groups[1].Value, ""))
            : series.Labels.Count == 0 ? title : string.Join(", ", series.Labels.Select(l => $"{l.Key} {l.Value}"));
        return new(name.Trim(), series.Values, limits.Contains(name));
    }

    // The columns are the labels of the series, hidden and ordered as the dashboard's organize step says.
    private static DashboardTable Table(JsonElement panel, IReadOnlyList<MetricSeries> series)
    {
        HashSet<string> hidden = [];
        Dictionary<string, int> order = [];
        if (panel.TryGetProperty("transformations", out var transformations))
        {
            foreach (var options in transformations.EnumerateArray().Where(t => Text(t, "id") == "organize").Select(t => t.GetProperty("options")))
            {
                hidden.UnionWith(options.GetProperty("excludeByName").EnumerateObject().Where(o => o.Value.GetBoolean()).Select(o => o.Name));
                foreach (var column in options.GetProperty("indexByName").EnumerateObject())
                {
                    order[column.Name] = column.Value.GetInt32();
                }
            }
        }
        string[] columns = [.. series.SelectMany(s => s.Labels.Keys).Distinct().Where(c => !hidden.Contains(c))
            .OrderBy(c => order.GetValueOrDefault(c, int.MaxValue)).ThenBy(c => c, StringComparer.Ordinal)];
        return new(columns, [.. series.Select(s => columns.Select(c => s.Labels.GetValueOrDefault(c, "")).ToArray())]);
    }

    private static string Fill(string query, IEnumerable<DashboardVariable> variables) =>
        variables.OrderByDescending(v => v.Name.Length).Aggregate(query, (text, v) => text.Replace("$" + v.Name,
            v.Selected == All ? ".*" : SpecialCharacter().Replace(v.Selected, @"\\$0"), StringComparison.Ordinal));

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    [GeneratedRegex(@"\Alabel_values\((?<selector>.+), *(?<label>\w+)\)\z")]
    private static partial Regex LabelValuesQuery();

    [GeneratedRegex(@"\{\{ *(\w+) *\}\}")]
    private static partial Regex LegendLabel();

    [GeneratedRegex(@"[\\.+*?()|\[\]{}^$""]")]
    private static partial Regex SpecialCharacter();
}
