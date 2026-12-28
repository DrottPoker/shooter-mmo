using System.Globalization;
using System.Text.Json;

namespace Mmorpg.Tools.ControlPanel.Operations;

internal sealed record MetricSeries(IReadOnlyDictionary<string, string> Labels, double?[] Values);
internal sealed record LogEntry(DateTime TimeUtc, string Service, string Level, string Message, string? TraceId);

// Says in one sentence why no value came, for the page.
internal sealed class MonitoringException(string message) : Exception(message);

internal interface IMonitoring
{
    // One value for each step from start to end, and null where there was none.
    Task<IReadOnlyList<MetricSeries>> Range(string query, DateTimeOffset start, DateTimeOffset end, TimeSpan step, CancellationToken token);
    Task<IReadOnlyList<MetricSeries>> Now(string query, CancellationToken token);
    Task<IReadOnlyList<string>> LabelValues(string selector, string label, DateTimeOffset start, DateTimeOffset end, CancellationToken token);
    Task<IReadOnlyList<LogEntry>> Logs(string query, DateTimeOffset start, DateTimeOffset end, int limit, CancellationToken token);
}

// Reads Prometheus and Loki through Grafana's data sources, so the panel needs one address and shows exactly
// what Grafana shows.
internal sealed class GrafanaClient : IMonitoring, IDisposable
{
    private const string Prometheus = "api/datasources/proxy/uid/prometheus/api/v1/";
    private const string Loki = "api/datasources/proxy/uid/loki/loki/api/v1/";
    private const int ParallelQueries = 8;
    private readonly HttpClient http;
    private readonly SemaphoreSlim places = new(ParallelQueries);

    internal GrafanaClient(Uri address, HttpMessageHandler? handler = null)
    {
        http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(1) }) { BaseAddress = address, Timeout = TimeSpan.FromSeconds(10) };
    }

    public void Dispose()
    {
        http.Dispose();
        places.Dispose();
    }

    public async Task<IReadOnlyList<MetricSeries>> Range(string query, DateTimeOffset start, DateTimeOffset end, TimeSpan step, CancellationToken token)
    {
        long first = start.ToUnixTimeSeconds(), seconds = (long)step.TotalSeconds;
        int count = (int)((end.ToUnixTimeSeconds() - first) / seconds) + 1;
        using var answer = await Get(Prometheus + "query_range", [("query", query), ("start", Text(first)), ("end", Text(end.ToUnixTimeSeconds())), ("step", Text(seconds))], token);
        return [.. Result(answer).Select(series =>
        {
            var values = new double?[count];
            foreach (var sample in series.GetProperty("values").EnumerateArray())
            {
                long index = ((long)sample[0].GetDouble() - first) / seconds;
                if (index >= 0 && index < count)
                {
                    values[index] = Number(sample[1]);
                }
            }
            return new MetricSeries(Labels(series.GetProperty("metric")), values);
        })];
    }

    public async Task<IReadOnlyList<MetricSeries>> Now(string query, CancellationToken token)
    {
        using var answer = await Get(Prometheus + "query", [("query", query)], token);
        return [.. Result(answer).Select(series => new MetricSeries(Labels(series.GetProperty("metric")), [Number(series.GetProperty("value")[1])]))];
    }

    public async Task<IReadOnlyList<string>> LabelValues(string selector, string label, DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        using var answer = await Get($"{Prometheus}label/{Uri.EscapeDataString(label)}/values",
            [("match[]", selector), ("start", Text(start.ToUnixTimeSeconds())), ("end", Text(end.ToUnixTimeSeconds()))], token);
        return [.. answer.RootElement.GetProperty("data").EnumerateArray().Select(value => value.GetString()!)];
    }

    public async Task<IReadOnlyList<LogEntry>> Logs(string query, DateTimeOffset start, DateTimeOffset end, int limit, CancellationToken token)
    {
        using var answer = await Get(Loki + "query_range", [("query", query), ("start", Nanoseconds(start)),
            ("end", Nanoseconds(end)), ("limit", Text(limit)), ("direction", "backward")], token);
        return [.. Result(answer).SelectMany(stream =>
        {
            var labels = Labels(stream.GetProperty("stream"));
            return stream.GetProperty("values").EnumerateArray().Select(entry => new LogEntry(
                DateTime.UnixEpoch.AddTicks(long.Parse(entry[0].GetString()!, CultureInfo.InvariantCulture) / TimeSpan.NanosecondsPerTick),
                labels.GetValueOrDefault("service_name", "unknown"),
                labels.GetValueOrDefault("severity_text") ?? labels.GetValueOrDefault("detected_level", "unknown"),
                entry[1].GetString()!, labels.GetValueOrDefault("trace_id")));
        }).OrderByDescending(entry => entry.TimeUtc).Take(limit)];
    }

    private async Task<JsonDocument> Get(string path, (string Name, string Value)[] query, CancellationToken token)
    {
        await places.WaitAsync(token);
        try
        {
            string parameters = string.Join('&', query.Select(q => $"{Uri.EscapeDataString(q.Name)}={Uri.EscapeDataString(q.Value)}"));
            using var response = await http.GetAsync($"{path}?{parameters}", token);
            if (!response.IsSuccessStatusCode)
            {
                throw new MonitoringException($"The monitoring stack answered {(int)response.StatusCode}.");
            }
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new MonitoringException("The monitoring stack does not answer.");
        }
        finally
        {
            places.Release();
        }
    }

    private static IEnumerable<JsonElement> Result(JsonDocument answer) => answer.RootElement.GetProperty("data").GetProperty("result").EnumerateArray();

    private static Dictionary<string, string> Labels(JsonElement labels) =>
        labels.EnumerateObject().ToDictionary(l => l.Name, l => l.Value.GetString() ?? "", StringComparer.Ordinal);

    // A quantile of no samples is NaN, which is no value.
    private static double? Number(JsonElement value) =>
        double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) ? number : null;

    // Loki reads a whole number as nanoseconds, where Prometheus reads seconds.
    private static string Nanoseconds(DateTimeOffset time) => Text(time.ToUnixTimeMilliseconds()) + "000000";

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
