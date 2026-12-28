using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed record PanelRun(string Selection, string? Id, DateTime StartedUtc, int Finished, int Attempts, string? Task,
    double RemainingSeconds, bool Stopping, string Message);
internal sealed record PanelResult(string Selection, string? Id, int ExitCode, bool Stopped, string[] Output);
internal sealed record PanelState(string Root, SelectionEstimate[] Estimates, string? Problem, PanelRun? Running, PanelResult? Last);

// The dashboard with buttons that start a run. One run at a time, in an engine of its own.
internal sealed partial class Panel(string root, string suiteName, Func<string, Action<string>, CancellationToken, Task<int>> engine,
    Func<CancellationToken, Task<bool>> clientBuilt)
{
    private const int KeptLines = 40;
    private readonly string artifacts = Path.Combine(root, "artifacts", "benchmarks");
    private readonly Lock gate = new();
    private readonly SemaphoreSlim refreshing = new(1);
    private readonly Queue<string> output = [];
    private RunEstimate? estimate;
    private SelectionEstimate[] estimates = [];
    private string? problem;
    private string? page;
    private string? selection;
    private string? id;
    private DateTime started;
    private CancellationTokenSource? stop;
    private PanelResult? last;

    // Only a page that this server sent knows it, so no other website can start a run.
    internal string Token { get; } = RandomNumberGenerator.GetHexString(32);

    // Ends with the run, also when nothing runs.
    internal Task Running { get; private set; } = Task.CompletedTask;

    // Reads all saved runs, so never while a run measures this computer.
    internal async Task<string> Page(CancellationToken token)
    {
        await refreshing.WaitAsync(token);
        try
        {
            if (page == null || Running.IsCompleted)
            {
                await Estimate(token);
                page = await Task.Run(() => Dashboard.Html(DashboardData.Load(artifacts), Token), token);
            }
            return page;
        }
        finally
        {
            refreshing.Release();
        }
    }

    private async Task Estimate(CancellationToken token)
    {
        try
        {
            var suite = ResolvedSuite.Load(root, suiteName).Definition;
            var fresh = new RunEstimate(suite, RunEstimate.ReadSaved(Path.Combine(artifacts, "runs")), StressMachine.Current(), await clientBuilt(token));
            lock (gate)
            {
                estimate = fresh;
                estimates = [.. RunEstimate.Selections.Select(fresh.Of)];
                problem = null;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            lock (gate)
            {
                problem = $"No time can be calculated. Start the panel again if the suite changed. {ex.Message}";
            }
        }
    }

    // Null when the run started, else why not.
    internal string? Start(string wanted)
    {
        if (!RunEstimate.Selections.Contains(wanted))
        {
            return "Unknown selection.";
        }
        lock (gate)
        {
            if (!Running.IsCompleted)
            {
                return "A run is already going.";
            }
            if (IsLive())
            {
                return "A run from the command line is already going in this checkout.";
            }
            selection = wanted;
            id = null;
            started = DateTime.UtcNow;
            output.Clear();
            stop = new();
            Running = Task.Run(() => Run(wanted, stop));
            return null;
        }
    }

    // The engine holds this file open as long as it measures. A power cut can leave it behind.
    private bool IsLive()
    {
        try
        {
            using var lease = new FileStream(Path.Combine(artifacts, "runs", ".live"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    internal void Stop()
    {
        CancellationTokenSource? running;
        lock (gate)
        {
            running = Running.IsCompleted ? null : stop;
        }
        running?.Cancel();
    }

    private async Task Run(string wanted, CancellationTokenSource cancellation)
    {
        int code = 2;
        try
        {
            code = await engine(wanted, Line, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            Line("Cancelled.");
        }
        catch (Exception ex)
        {
            Line($"The benchmark did not start. {ex.Message}");
        }
        lock (gate)
        {
            last = new(wanted, id, code, cancellation.IsCancellationRequested, [.. output]);
        }
    }

    private void Line(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        Console.WriteLine(text);
        lock (gate)
        {
            if (RunLine().Match(text) is { Success: true } match)
            {
                id = match.Groups[1].Value;
            }
            output.Enqueue(text);
            if (output.Count > KeptLines)
            {
                output.Dequeue();
            }
        }
    }

    internal PanelState State()
    {
        lock (gate)
        {
            return new(root, estimates, problem, Running.IsCompleted ? null : Progress(), last);
        }
    }

    private PanelRun Progress()
    {
        Execution? run = null;
        var since = started;
        string path = Path.Combine(artifacts, "runs", id ?? "none", "execution.json");
        try
        {
            if (File.Exists(path))
            {
                run = Files.Read<Execution>(path);
                // Written when an attempt starts and when it ends.
                since = File.GetLastWriteTimeUtc(path);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            // The engine replaces the file at this moment. The next question answers.
        }
        var (finished, seconds) = estimate?.Remaining(selection!, run, DateTime.UtcNow - since) ?? (0, 0);
        return new(selection!, id, started, finished, estimates.FirstOrDefault(e => e.Selection == selection)?.Attempts ?? 0,
            run?.Attempts.LastOrDefault(a => a.Status == "running")?.Sample.TaskId, seconds, stop!.IsCancellationRequested,
            output.LastOrDefault() ?? "Starting.");
    }

    [GeneratedRegex("^Run ([0-9a-f]{32})$")]
    private static partial Regex RunLine();
}

internal static class PanelHost
{
    internal const int Port = 5590;
    internal const string TokenHeader = "X-Panel-Token";

    internal static async Task<int> Run(string root, string suite, bool browser, CancellationToken token)
    {
        var runner = new LoadRunner(root, "");
        var panel = new Panel(root, suite, (selection, line, stop) => EngineProcess.Run(root, suite, selection, line, stop), runner.ClientBuilt);
        await using var app = Create(panel, root, Port);
        await app.StartAsync(token);
        string address = $"http://127.0.0.1:{Port}/";
        Console.WriteLine($"Benchmark panel: {address}");
        Console.WriteLine("Keep this window open. Ctrl+C closes the panel and stops its run.");
        if (browser)
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        try
        {
            await Task.Delay(Timeout.Infinite, token);
        }
        catch (OperationCanceledException)
        {
        }
        if (!panel.Running.IsCompleted)
        {
            Console.WriteLine("Stopping the run and removing its services. This can take a few minutes.");
            panel.Stop();
            await panel.Running;
        }
        await app.StopAsync(CancellationToken.None);
        return 0;
    }

    internal static WebApplication Create(Panel panel, string root, int port)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            // Another site can point its own name at this computer, and other pages can send requests here.
            if (context.Request.Host.Host is not ("127.0.0.1" or "localhost") ||
                !HttpMethods.IsGet(context.Request.Method) && context.Request.Headers[TokenHeader] != panel.Token)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            await next();
        });
        // The evidence that the page links to.
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".jsonl"] = "text/plain";
        foreach (string folder in new[] { "runs", "integrated" })
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(Directory.CreateDirectory(Path.Combine(root, "artifacts", "benchmarks", folder)).FullName),
                RequestPath = "/" + folder,
                ContentTypeProvider = types
            });
        }
        app.MapGet("/", async (CancellationToken token) => Results.Content(await panel.Page(token), "text/html; charset=utf-8"));
        app.MapGet("/api/state", () => Results.Json(panel.State(), Files.Json));
        app.MapPost("/api/run/{selection}", (string selection) => panel.Start(selection) is { } refusal
            ? Results.Text(refusal, statusCode: StatusCodes.Status409Conflict) : Results.Accepted());
        app.MapPost("/api/stop", () =>
        {
            panel.Stop();
            return Results.Accepted();
        });
        return app;
    }
}
