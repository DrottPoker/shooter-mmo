using System.Globalization;
using System.Net;
using System.Text;

namespace Mmorpg.Tools.Benchmark;

// The answer as a page and as a few lines of text.
internal static class CapacityPage
{
    private const string Style = """
        body{font:15px/1.5 system-ui;color:#192f45;margin:0 auto;padding:2rem 1rem;max-width:70rem;background:#f5f8fb}
        h1{font-size:1.9rem;margin:0}h2{margin:2.5rem 0 .5rem}h3{margin:1.5rem 0 .3rem}
        table{border-collapse:collapse;width:100%;background:#fff;font-variant-numeric:tabular-nums}
        th,td{padding:.45rem .7rem;border-bottom:1px solid #dfe6ed;text-align:right;vertical-align:top}
        th:first-child,td:first-child,.text{text-align:left}th{color:#54687c;font-weight:600}
        section{overflow-x:auto}.basis{color:#54687c;font-size:.85em}.bad{color:#9e371d}
        """;

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        [CapacityMetric.ServiceProcessors] = "Processors of the service",
        [CapacityMetric.DatabaseProcessors] = "Processors of the database",
        [CapacityMetric.WorkerProcessors] = "Processors of the worker",
        [CapacityMetric.LoopBusyPercent] = "Busy part of the World's loop, percent",
        [CapacityMetric.WalBytes] = "Database log, bytes a second",
        [CapacityMetric.Transactions] = "Database transactions a second",
        [CapacityMetric.ServiceMegabytes] = "Memory of the service, MB",
        [CapacityMetric.BitsOut] = "Traffic to players, bits a second"
    };

    internal static string Create(
        IReadOnlyList<CapacityAnswer> answers, CapacityAssumptions assumptions, IReadOnlyList<CapacityRun> runs, IReadOnlyList<CapacityComparison> compared,
        IReadOnlyList<string> older)
    {
        var html = new StringBuilder($"<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Server capacity</title><style>{Style}</style><h1>What the servers need</h1>");
        html.Append("<p>Calculated from parts that were measured one at a time on one computer. It is not proof that this many real players work: "
            + "the network between real servers, a bought database and its disk, and problems that only show when everything runs at once were not measured.</p>");
        if (older.Count > 0)
        {
            html.Append("<p class=bad>").Append(Text(Older(older))).Append("</p>");
        }

        Row(html, "", ["Players", "Shards", "Shard Groups", "Processors to plan", "Computers", "Runs out first"], answers.Select(answer => new[]
        {
            Count(answer.Size.Players), Count(answer.Size.Shards), Count(answer.Size.Groups),
            (answer.Missing.Count > 0 ? "at least " : string.Empty) + Amount(answer.Needs.Sum(need => need.PlanProcessors)), Computers(answer), First(answer)
        }));
        foreach (var answer in answers)
        {
            html.Append(CultureInfo.InvariantCulture, $"<h2>{Count(answer.Size.Players)} players</h2>");
            Row(html, "What to run", ["Part", "Number", "Processors used", "Processors to plan", "Memory", "Computers", "How sure", "Note"], answer.Needs.Select(need => new[]
            {
                need.Name, Count(need.Units), Range(need.Processors), Amount(need.PlanProcessors), $"{Amount(need.Megabytes / 1024)} GB",
                need.Computers is { } computers ? Count(computers) : "does not fit", Name(need.Processors.Basis), need.Note
            }));
            Row(html, "How far each part is from its limit", ["Part", "Needed", "Reaches", "Times", "Why"], answer.Rooms.Select(room => new[]
            {
                room.Name, $"{Amount(room.Needed)} {room.Unit}", $"{(room.LimitFound ? string.Empty : "at least ")}{Amount(room.Reaches)}",
                room.LimitFound ? Amount(room.Times) : "no limit found", room.Why
            }));
            Row(html, "Traffic and storage", ["What", "Amount", "How sure"], answer.Amounts.Select(amount => new[]
            {
                amount.Name, $"{Range(amount.Value)} {amount.Unit}", Name(amount.Value.Basis)
            }));
            foreach (var missing in answer.Missing)
            {
                html.Append("<p class=bad>").Append(Text(missing)).Append("</p>");
            }
        }

        html.Append("<h2>Predictions against real runs</h2>");
        Row(html, "", ["Part", "Players", "Value", "Predicted", "Measured", "Miss"], compared.Select(row => new[]
        {
            row.Part, Count(row.Players), Units.GetValueOrDefault(row.Metric, row.Metric), Range(row.Predicted), Amount(row.Measured),
            string.Create(CultureInfo.InvariantCulture, $"{row.Miss:+0%;-0%;0%}{(row.Counts ? string.Empty : " (not judged)")}")
        }));
        html.Append("<h2>How it was calculated</h2><ul>");
        foreach (var line in Assumptions(assumptions, answers[0].Corrections))
        {
            html.Append("<li>").Append(Text(line)).Append("</li>");
        }

        html.Append("</ul>");
        Row(html, "Every run", ["Run", "Players", "Used for", "Computer busy", "Other programs", "Docker and Windows, uncounted", "Why not"], runs.Select(run => new[]
        {
            run.Id, Count(run.Players),
            run.Verdict switch
            {
                CapacityVerdict.Cost => "cost and limit",
                CapacityVerdict.Holds => "limit: it held",
                CapacityVerdict.Failed => "limit: it failed",
                _ => "nothing"
            },
            $"{Amount(run.BusyPercent)} %", Amount(run.OtherProcessors), Amount(run.HiddenProcessors), string.Join(" ", run.Reasons)
        }));
        return html.Append("</html>").ToString();
    }

    private static string Older(IReadOnlyList<string> parts) =>
        $"The servers have changed since these parts were measured: {string.Join(", ", parts)}. The answer is for the code that was measured.";

    internal static void Print(IReadOnlyList<CapacityAnswer> answers, IReadOnlyList<string> older, TextWriter output)
    {
        if (older.Count > 0)
        {
            output.WriteLine(Older(older));
        }

        foreach (var answer in answers)
        {
            output.WriteLine($"{Count(answer.Size.Players)} players: {Count(answer.Size.Shards)} Shards in {Count(answer.Size.Groups)} Shard Groups, {Computers(answer)}, runs out first: {First(answer)}");
            foreach (var need in answer.Needs)
            {
                output.WriteLine($"  {need.Name}: {Count(need.Units)}, uses {Range(need.Processors)} processors, plan {Amount(need.PlanProcessors)} ({Name(need.Processors.Basis)})");
            }

            foreach (var missing in answer.Missing)
            {
                output.WriteLine($"  {missing}");
            }
        }
    }

    private static IEnumerable<string> Assumptions(CapacityAssumptions given, IReadOnlyList<CapacityCorrection> corrections)
    {
        yield return $"A visit lasts {Amount(given.VisitMinutes)} minutes, begins with a login and has {Amount(given.JoinsPerVisit)} World entries. The average number online is {Amount(given.AverageShareOfPeak * 100)} percent of the highest.";
        yield return $"A rush takes the number online from {Amount(given.RushStartShare * 100)} percent to all in {Amount(given.RushMinutes)} minutes. Visits then come {Amount(given.RushFactor)} times as often as on a level evening.";
        yield return $"Processors to plan: the highest measured use, times {Amount(given.SlowerServerFactor)} for a slower rented processor, at most {Amount(given.HighestUtilization * 100)} percent busy. A use that is calculated and not measured is raised by at least {Amount(given.WorstKnownMiss * 100)} percent, the worst miss of a prediction so far.";
        yield return $"Every player has {given.FriendsPerPlayer} friends. A computer has {Amount(given.ComputerProcessors)} processors, {Amount(given.ComputerMemoryGigabytes)} GB and {Amount(given.ComputerGigabits)} Gbit/s.";
        foreach (var correction in corrections)
        {
            yield return $"{correction.Name}: {Amount(correction.RealGame)} more for each Shard for what only the real game does, and times {Amount(correction.Deletes)} for deleting old history.";
        }
    }

    private static void Row(StringBuilder html, string title, string[] columns, IEnumerable<string[]> rows)
    {
        if (title.Length > 0)
        {
            html.Append("<h3>").Append(Text(title)).Append("</h3>");
        }

        html.Append("<section><table><tr>");
        foreach (var column in columns)
        {
            html.Append("<th>").Append(Text(column)).Append("</th>");
        }

        html.Append("</tr>");
        foreach (var row in rows)
        {
            html.Append("<tr>");
            for (var index = 0; index < row.Length; index++)
            {
                html.Append(index > 0 && columns[index] is "Why" or "Note" or "Why not" or "Runs out first" ? "<td class=text>" : "<td>").Append(Text(row[index])).Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</table></section>");
    }

    private static string First(CapacityAnswer answer) =>
        answer.Rooms.FirstOrDefault(room => room.LimitFound) is { } room ? $"{room.Name} ({Amount(room.Times)} times what is needed)" : "unknown";

    private static string Computers(CapacityAnswer answer) =>
        Count(answer.Needs.Sum(need => need.Computers ?? 0)) + " computers" + (answer.Needs.Any(need => need.Computers is null) ? " and more for what does not fit on one" : string.Empty);

    private static string Name(CapacityBasis basis) => basis switch
    {
        CapacityBasis.Measured => "measured",
        CapacityBasis.Multiplied => "measured, multiplied",
        CapacityBasis.Between => "calculated between runs",
        _ => "extrapolated"
    };

    private static string Range(CapacityEstimate value) =>
        Amount(value.Low) == Amount(value.High) ? Amount(value.High) : $"{Amount(value.Low)} to {Amount(value.High)}";

    private static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Amount(double value) => value.ToString(
        Math.Abs(value) >= 100 ? "N0" : Math.Abs(value) >= 10 ? "0.#" : "0.##", CultureInfo.InvariantCulture);

    private static string Text(string value) => WebUtility.HtmlEncode(value);
}
