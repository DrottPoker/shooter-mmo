using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

// The phases that Measure-Directory.ps1 and Measure-SocialInstances.ps1 write.
internal static partial class CapacityCollector
{
    private static IEnumerable<CapacityRun> Service(string place, CapacitySource source)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(source.Result));
        var result = document.RootElement;
        var usage = CapacityUsage.Read(place);
        var players = result.GetProperty("players").GetInt32();
        var proxy = result.GetProperty("throughProxy").GetBoolean();
        List<CapacityRun> runs = [];
        foreach (var phase in result.GetProperty("phases").EnumerateArray())
        {
            var name = phase.GetProperty("name").GetString()!;
            if (PartOf(source.Kind, name, proxy) is not { } part)
            {
                continue;
            }

            if (part == CapacityPart.DirectoryVisits && result.GetProperty("historyRows").GetInt32() > 0)
            {
                part = CapacityPart.DirectoryWithHistory;
            }

            var (from, to) = (phase.GetProperty("startedAt").GetDateTime(), phase.GetProperty("endedAt").GetDateTime());
            var multiple = phase.GetProperty("multiple").GetDouble();
            try
            {
                var seconds = (to - from).TotalSeconds;
                var process = source.Kind == "directory" ? CapacityMetric.DirectoryService : CapacityMetric.SocialService;
                var values = new SortedDictionary<string, double>(StringComparer.Ordinal)
                {
                    [CapacityMetric.ServiceProcessors] = usage.Process(process, from, to),
                    [CapacityMetric.ServiceMegabytes] = usage.ProcessMegabytes(process, from, to),
                    [CapacityMetric.DatabaseProcessors] = usage.Container(CapacityMetric.Postgres, from, to),
                    [CapacityMetric.DatabaseMegabytes] = usage.ContainerMegabytes(CapacityMetric.Postgres, from, to),
                    [CapacityMetric.WalBytes] = usage.WalBytesPerSecond(from, to),
                    [CapacityMetric.Transactions] = usage.TransactionsPerSecond(from, to, database => !database.StartsWith("template", StringComparison.Ordinal)),
                    [CapacityMetric.Requests] = phase.GetProperty("clientRequests").GetDouble() / seconds,
                    [CapacityMetric.Messages] = phase.GetProperty("messages").GetDouble() / seconds
                };
                if (source.Kind == "directory")
                {
                    values[CapacityMetric.RedisProcessors] = usage.Container(CapacityMetric.Redis, from, to);
                    values[CapacityMetric.RedisMegabytes] = usage.ContainerMegabytes(CapacityMetric.Redis, from, to);
                }

                foreach (var perSecond in new[] { "loginsPerSecond", "joinsPerSecond" })
                {
                    if (phase.TryGetProperty(perSecond, out var rate) && rate.ValueKind == JsonValueKind.Number)
                    {
                        values[CapacityMetric.PerSecond] = rate.GetDouble();
                    }
                }

                var latencies = phase.GetProperty("latencies").EnumerateObject().Select(kind => kind.Value).ToArray();
                if (latencies.Length > 0)
                {
                    values[CapacityMetric.P95Ms] = latencies.Max(kind => kind.GetProperty("p95Ms").GetDouble());
                    values[CapacityMetric.P99Ms] = latencies.Max(kind => kind.GetProperty("p99Ms").GetDouble());
                }

                if (proxy)
                {
                    values[CapacityMetric.ServiceProcessors] = usage.ProxyProcessors(from, to);
                    values[CapacityMetric.ServiceMegabytes] = usage.ProxyMegabytes(from, to);
                    values[CapacityMetric.BytesSent] = usage.ProxyBytesSent(from, to);
                }

                if (source.Kind == "directory" && result.TryGetProperty("tables", out var tables))
                {
                    RowBytes(tables, "account_sessions", CapacityMetric.SessionRowBytes, values);
                    RowBytes(tables, "account_plays", CapacityMetric.PlayRowBytes, values);
                }

                var (planned, sent, failed) = (phase.GetProperty("planned").GetInt64(), phase.GetProperty("sent").GetInt64(), phase.GetProperty("failed").GetInt64());
                var held = phase.GetProperty("held").GetBoolean() && failed == 0 && sent >= planned * CapacityRules.MinimumAnswered;
                var why = phase.GetProperty("why").GetString() ?? $"{sent} of {planned} were sent and {failed} failed.";
                var instances = result.GetProperty("instances").GetInt32();
                var machine = result.GetProperty("machine");
                runs.Add(Create(
                    $"{Path.GetFileName(place)}/{name}", part, (int)Math.Round(players * multiple), usage, source, from, to, held, why, from,
                    result.GetProperty("commit").GetString() ?? "unknown",
                    machine.GetProperty("cpu").GetString()!.Trim(),
                    values,
                    phase.GetProperty("sendLatenessP99Ms").GetDouble()) with
                {
                    Instances = instances,
                    GivenProcessors = proxy ? 0 : instances * result.GetProperty("processorsPerInstance").GetInt32(),
                    Online = players,
                    Groups = result.GetProperty("groups").GetInt32()
                });
            }
            catch (InvalidDataException broken)
            {
                runs.Add(Broken($"{Path.GetFileName(place)}/{name}", part, (int)Math.Round(players * multiple), source, from,
                    result.GetProperty("commit").GetString()!, result.GetProperty("machine").GetProperty("cpu").GetString()!.Trim(), broken));
            }
        }

        return runs;
    }

    private static string? PartOf(string kind, string phase, bool proxy) => (kind, phase.Split(' ')[0], proxy) switch
    {
        ("directory", "logins", false) => CapacityPart.DirectoryLogins,
        ("directory", "visits", false) => CapacityPart.DirectoryVisits,
        ("directory", "whole", false) => CapacityPart.DirectoryWhole,
        ("directory", "return", false) => CapacityPart.DirectoryReturn,
        ("directory", "requests", true) => CapacityPart.ProxyRequests,
        ("social", "normal", _) when phase != "normal" => null,
        ("social", "normal", false) => CapacityPart.Social,
        ("social", "normal", true) => CapacityPart.ProxySocial,
        _ => null
    };

    private static void RowBytes(JsonElement tables, string table, string metric, SortedDictionary<string, double> values)
    {
        if (tables.TryGetProperty(table, out var size) && size.GetProperty("rows").GetDouble() is > 0 and var rows)
        {
            values[metric] = size.GetProperty("bytes").GetDouble() / rows;
        }
    }
}
