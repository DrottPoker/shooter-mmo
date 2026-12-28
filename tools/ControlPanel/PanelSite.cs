using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.ControlPanel.Admin;
using Mmorpg.Tools.ControlPanel.Operations;

namespace Mmorpg.Tools.ControlPanel;

// The pages, their shared navigation, and who may use them: only programs on this computer reach the panel, and
// only its own pages can change anything.
internal static class PanelSite
{
    internal const int Port = 5590;
    internal const string GrafanaAddress = "http://127.0.0.1:3000/";
    internal const string TokenHeader = "X-Panel-Token";
    internal const string InstanceHeader = "X-Panel-Instance";
    internal const string BenchmarkRuns = "A benchmark run measures this computer, so nothing else is read or started until it ends.";
    internal static readonly string[] Pages = ["admin", "operations", "benchmark"];
    // The folders of the evidence that the benchmark page links to.
    private static readonly string[] Evidence = ["runs", "integrated"];
    private static readonly string[] WithScriptInside = ["/benchmark", .. Evidence.Select(folder => "/" + folder)];
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static WebApplication Create(string root, int port, Panel benchmark, GameAdmin admin, DashboardReader dashboards, SystemMap map, StackControl stack)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        // An open page sees by it that the panel was started again, and loads itself anew.
        string instance = Guid.NewGuid().ToString("N");
        app.Use(async (context, next) =>
        {
            // Another site can point its own name at this computer, and other pages can send requests here.
            if (context.Request.Host.Host is not ("127.0.0.1" or "localhost") ||
                !HttpMethods.IsGet(context.Request.Method) && context.Request.Headers[TokenHeader] != benchmark.Token)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.Headers[InstanceHeader] = instance;
                return;
            }
            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            // No other site may show the panel in a frame and have its buttons pressed there. The benchmark page and
            // its reports keep their scripts inside, because they are also saved as single files.
            headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'" +
                (WithScriptInside.Any(path => context.Request.Path.StartsWithSegments(path)) ? "; script-src 'self' 'unsafe-inline'" : "");
            headers.XContentTypeOptions = "nosniff";
            headers[InstanceHeader] = instance;
            await next();
        });

        app.MapGet("/", () => Results.Redirect($"/{Pages[0]}/"));
        app.MapGet("/api/panel", () => Results.Json(new { root }, Json));
        app.MapGet("/web/{name}", (string name) => name.EndsWith(".js", StringComparison.Ordinal) && Resource(name) is { } script
            ? Results.Text(script, "text/javascript; charset=utf-8")
            : name.EndsWith(".css", StringComparison.Ordinal) && Resource(name) is { } style ? Results.Text(style, "text/css; charset=utf-8") : Results.NotFound());

        // A run and a stack command never start at the same moment.
        var starts = new Lock();
        MapAdmin(app, instance, benchmark, admin);
        MapBenchmark(app, root, benchmark, stack, starts);
        MapOperations(app, instance, benchmark, dashboards, map, stack, starts);
        return app;
    }

    private static void MapAdmin(WebApplication app, string instance, Panel benchmark, GameAdmin admin)
    {
        // The services on these addresses belong to the run while one measures. The answer is no refusal of
        // the request itself, so the page keeps the id of one that it still has to repeat.
        async Task<IResult> Ask(Func<Task<AdminAnswer>> call)
        {
            var answer = benchmark.Measures ? new(HttpStatusCode.ServiceUnavailable, null, BenchmarkRuns) : await call();
            return answer.Refusal != null ? Results.Text(answer.Refusal, statusCode: (int)answer.Status)
                : answer.Json is { } json ? Results.Json(json, Json) : Results.NoContent();
        }
        app.MapGet("/admin/", () => Page("admin", "Admin", benchmark.Token, instance));
        app.MapGet("/api/admin/catalog", (CancellationToken token) => Ask(() => admin.Catalogs(token)));
        app.MapGet("/api/admin/totals", (CancellationToken token) => Ask(() => admin.Directory(HttpMethod.Get, "players/totals", null, token)));
        app.MapGet("/api/admin/players", (string? text, bool? online, bool? banned, Guid? after, CancellationToken token) => Ask(() =>
            admin.Directory(HttpMethod.Get, "players" + QueryString.Create([new("text", text), new("online", $"{online == true}"),
                new("banned", $"{banned == true}"), .. after is { } last ? [new("after", $"{last}")] : Array.Empty<KeyValuePair<string, string?>>()]), null, token)));
        app.MapGet("/api/admin/players/{account:guid}", (Guid account, CancellationToken token) =>
            Ask(() => admin.Directory(HttpMethod.Get, $"players/{account}", null, token)));
        app.MapPost("/api/admin/players/{account:guid}/{action}", (Guid account, string action, JsonElement body, CancellationToken token) =>
            GameAdmin.AccountActions.Contains(action) ? Ask(() => admin.Directory(HttpMethod.Post, $"players/{account}/{action}", body, token)) : Task.FromResult(Results.NotFound()));
        app.MapGet("/api/admin/groups/{group}/characters/{character:guid}", (string group, Guid character, CancellationToken token) =>
            Ask(() => admin.Group(group, HttpMethod.Get, $"characters/{character}", null, token)));
        app.MapPost("/api/admin/groups/{group}/characters/{character:guid}/orders", (string group, Guid character, JsonElement body, CancellationToken token) =>
            Ask(() => admin.Group(group, HttpMethod.Post, $"characters/{character}/orders", body, token)));
        app.MapPost("/api/admin/groups/{group}/orders/{order:guid}/cancel", (string group, Guid order, CancellationToken token) =>
            Ask(() => admin.Group(group, HttpMethod.Post, $"orders/{order}/cancel", null, token)));
    }

    private static void MapBenchmark(WebApplication app, string root, Panel benchmark, StackControl stack, Lock starts)
    {
        // Beside the page, as in the folder of a saved dashboard, so that the same links work in both.
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".jsonl"] = "text/plain";
        foreach (string folder in Evidence)
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(Directory.CreateDirectory(Path.Combine(root, "artifacts", "benchmarks", folder)).FullName),
                RequestPath = "/" + folder,
                ContentTypeProvider = types
            });
        }
        app.MapGet("/benchmark/", async (CancellationToken token) =>
            Results.Content(await benchmark.Page(Navigation("benchmark"), token), "text/html; charset=utf-8"));
        app.MapGet("/api/benchmark/state", () => Results.Json(benchmark.State(), Files.Json));
        app.MapPost("/api/benchmark/run/{selection}", (string selection) => Start(starts, () =>
            stack.IsRunning ? "The local stack is starting or stopping. Wait until it is done." : benchmark.Start(selection)));
        app.MapPost("/api/benchmark/stop", () =>
        {
            benchmark.Stop();
            return Results.Accepted();
        });
    }

    private static void MapOperations(WebApplication app, string instance, Panel benchmark, DashboardReader dashboards, SystemMap map, StackControl stack, Lock starts)
    {
        bool Measures() => benchmark.Measures;
        app.MapGet("/operations/", () => Page("operations", "Operations", benchmark.Token, instance));
        app.MapGet("/api/operations/dashboards", () => Results.Json(dashboards.List(), Json));
        app.MapGet("/api/operations/dashboards/{uid}", async (string uid, int? minutes, HttpRequest request, CancellationToken token) =>
        {
            if (Measures())
            {
                return Results.Text(BenchmarkRuns, statusCode: StatusCodes.Status409Conflict);
            }
            var chosen = request.Query.Where(q => q.Key.StartsWith("var-", StringComparison.Ordinal))
                .ToDictionary(q => q.Key[4..], q => q.Value.ToString(), StringComparer.Ordinal);
            var answer = await dashboards.Read(uid, TimeSpan.FromMinutes(Math.Clamp(minutes ?? 30, 5, 7 * 24 * 60)), chosen, token);
            return answer == null ? Results.NotFound() : Results.Json(answer, Json);
        });
        app.MapGet("/api/operations/system", async (CancellationToken token) =>
            Results.Json(new { measuring = Measures(), stack = stack.State(), system = Measures() ? null : await map.Read(token), grafana = GrafanaAddress }, Json));
        app.MapPost("/api/operations/stack/{action}", (string action) => Start(starts, () => Measures() ? BenchmarkRuns : stack.Start(action)));
    }

    private static IResult Start(Lock starts, Func<string?> start)
    {
        lock (starts)
        {
            return start() is { } refusal ? Results.Text(refusal, statusCode: StatusCodes.Status409Conflict) : Results.Accepted();
        }
    }

    // A page's own file holds only what is inside its main element.
    private static IResult Page(string name, string title, string token, string instance) => Results.Content($"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width">
        <meta name="panel-token" content="{HtmlEncoder.Default.Encode(token)}">
        <meta name="panel-instance" content="{instance}">
        <title>{title} - MMORPG control panel</title>
        </head>
        <body class="panel">
        {Navigation(name)}
        {Resource(name + ".html")}
        <script type="module" src="/web/{name}.js"></script>
        </body>
        </html>
        """, "text/html; charset=utf-8");

    private static string Navigation(string current) => $"""
        <link rel="stylesheet" href="/web/panel.css">
        <nav class="panel-navigation" aria-label="Control panel"><strong>MMORPG</strong>{string.Concat(Pages.Select(page =>
            $"<a href=\"/{page}/\"{(page == current ? " aria-current=\"page\"" : "")}>{char.ToUpperInvariant(page[0])}{page[1..]}</a>"))}</nav>
        """;

    private static string? Resource(string name)
    {
        using var stream = typeof(PanelSite).Assembly.GetManifestResourceStream("web/" + name);
        if (stream == null)
        {
            return null;
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
