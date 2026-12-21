using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Mmorpg.Tools.Benchmark;

internal sealed class History : IDisposable
{
    private readonly string runs;
    private readonly SqliteConnection connection;

    internal History(string runs)
    {
        this.runs = runs;
        Directory.CreateDirectory(runs);
        string database = Path.Combine(Path.GetDirectoryName(runs)!, "history.sqlite");
        connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS runs(id TEXT PRIMARY KEY, recorded TEXT NOT NULL, report TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public void Dispose() => connection.Dispose();

    internal void Rebuild()
    {
        using var transaction = connection.BeginTransaction();
        using var clear = connection.CreateCommand();
        clear.Transaction = transaction;
        clear.CommandText = "DELETE FROM runs";
        clear.ExecuteNonQuery();
        foreach (string directory in Directory.EnumerateDirectories(runs))
        {
            string path = Path.Combine(directory, "summary.json");
            if (File.Exists(path))
            {
                var report = Files.Read<Report>(path);
                if (report.Id != Path.GetFileName(directory))
                {
                    throw new InvalidDataException("Summary belongs to a different run.");
                }
                Index(report, transaction);
            }
        }
        transaction.Commit();
    }

    private void Index(Report report, SqliteTransaction? transaction = null)
    {
        if (report.Schema != 1 || !Guid.TryParseExact(report.Id, "N", out _))
        {
            throw new InvalidDataException("Unknown report schema or invalid ID.");
        }
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR REPLACE INTO runs(id, recorded, report) VALUES ($id, $date, $report)";
        command.Parameters.AddWithValue("$id", report.Id);
        command.Parameters.AddWithValue("$date", report.Date);
        command.Parameters.AddWithValue("$report", JsonSerializer.Serialize(report, Files.Json));
        command.ExecuteNonQuery();
    }

    internal int Store(Report report)
    {
        var folder = Directory.CreateDirectory(Path.Combine(runs, Guid.ParseExact(report.Id, "N").ToString("N")));
        int status = report.Save(folder.FullName);
        Index(report);
        return status;
    }

    internal IEnumerable<Report> List(string? id = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT report FROM runs WHERE $id IS NULL OR id = $id ORDER BY recorded DESC, id";
        command.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            yield return JsonSerializer.Deserialize<Report>(reader.GetString(0), Files.Json)!;
        }
    }

    internal string[] Compare(string before, string after)
    {
        Report Find(string id) => List(id).SingleOrDefault()
            ?? throw new InvalidDataException($"Run {id} not indexed. Check -History or use -RebuildIndex.");
        var left = Find(before);
        var right = Find(after);
        if (left.Kind != right.Kind || left.Selection != right.Selection || left.Profile != right.Profile)
        {
            throw new InvalidDataException("Run kinds, selections, workloads or environments differ.");
        }
        List<string> lines = [$"{left.Kind} {left.Selection}: {left.Commit ?? "unknown"} -> {right.Commit ?? "unknown"}"];
        var warnings = left.Warnings.Concat(right.Warnings).Distinct().ToArray();
        lines.AddRange(warnings.Select(w => $"Warning: {w}"));
        if (left.Scores != null && right.Scores != null)
        {
            lines.Add($"Verdict: {left.Scores.Verdict} -> {right.Scores.Verdict}");
        }
        if (left.Scores?.OfficialScore != null && right.Scores?.OfficialScore != null)
        {
            lines.Add($"Official points: {left.Scores.OfficialScore:F2} -> {right.Scores.OfficialScore:F2}");
        }
        else
        {
            lines.Add("Diagnostic values only. No official score comparison.");
        }
        foreach (string key in left.Values.Keys.Intersect(right.Values.Keys).Order(StringComparer.Ordinal))
        {
            decimal a = left.Values[key];
            decimal b = right.Values[key];
            lines.Add(FormattableString.Invariant($"{key}: {a:0.####} -> {b:0.####} ({b - a:+0.####;-0.####;0})"));
        }
        return lines.ToArray();
    }
}
