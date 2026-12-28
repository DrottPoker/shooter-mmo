namespace Mmorpg.Tools.Benchmark;

internal static class Program
{
    internal static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        try
        {
            if (args is [.. var own, EngineProcess.StopWith, var pipe])
            {
                args = own;
                await EngineProcess.Listen(pipe, cancellation);
            }
            return await Run(args, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine(cancellation.IsCancellationRequested ? "Cancelled." : "Timed out.");
            return 2;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Benchmark stopped: {e.Message}");
            return 2;
        }
    }

    private static async Task<int> Run(string[] args, CancellationToken token)
    {
        string root = Directory.GetCurrentDirectory();
        if (args is ["live-plan", _] or ["live", _, _, _, _] or ["participate", _, _] or ["target", _, _, ..])
        {
            return await Integrated.Run(root, args, token);
        }
        if (args is ["capacity", .. var capacity])
        {
            return await CapacityProgram.Run(root, capacity, token);
        }
        string artifacts = Path.Combine(root, "artifacts", "benchmarks");
        string runs = Path.Combine(artifacts, "runs");
        if (args is ["dashboard"] or ["dashboard", _])
        {
            Console.WriteLine($"Dashboard: {Dashboard.Write(artifacts, args.ElementAtOrDefault(1))}");
            return 0;
        }
        if (args is ["panel", _] or ["panel", _, "no-browser"])
        {
            return await PanelHost.Run(root, args[1], args.Length == 2, token);
        }
        if (args is ["freeze", var frozen])
        {
            return SuiteLock.Freeze(root, frozen);
        }
        if (args is ["set-baseline", var chosen])
        {
            Baselines.Set(artifacts, chosen);
            Console.WriteLine($"{chosen} is the baseline for its selection and environment.");
            return 0;
        }
        if (args is ["compare", ..])
        {
            return Compare(artifacts, args[1..]);
        }
        if (args is ["analyze", _, ..])
        {
            if (args is ["analyze", var path] && File.Exists(Path.Combine(path, "receipt.json")))
            {
                var report = Reopen(path);
                string destination = Directory.CreateDirectory(Path.Combine(root, "artifacts/benchmarks/integrated",
                    "analysis-" + Guid.NewGuid().ToString("N"))).FullName;
                Files.Write(Path.Combine(destination, "integrated.json"), report);
                StudyReport.Write(destination, "Live stack - provisional", [report.Row()]);
                Console.WriteLine(report.Description());
                return report.ExitCode;
            }
            return StudyReport.Analyze(root, args.Skip(1));
        }
        if (args is ["schema"])
        {
            Console.WriteLine(Files.Schema<Suite>());
            return 0;
        }
        if (args is ["result-schema"])
        {
            Console.WriteLine(Files.Schema<Report>());
            return 0;
        }
        if (args.Length != 0 && args[0] is "history" or "rebuild" or "import")
        {
            using var index = new History(runs);
            if (args is ["import", _, ..])
            {
                foreach (string path in args.Skip(1))
                {
                    if (File.Exists(Path.Combine(path, "receipt.json")))
                    {
                        var live = Reopen(path);
                        SavedRun.StoreLive(artifacts, live);
                        Console.WriteLine(live.Description());
                        continue;
                    }
                    var report = File.Exists(Path.Combine(path, "execution.json")) ? SavedRun.Import(path, runs) : Import.Read(path);
                    index.Store(report);
                    Console.WriteLine($"{report.Id} {report.Kind} {report.Selection} {report.Commit ?? "unknown"}");
                }
                return 0;
            }
            if (args is ["rebuild"])
            {
                index.Rebuild();
            }
            else if (args is not ["history"])
            {
                throw new ArgumentException("Supply report paths.");
            }
            foreach (var report in index.List())
            {
                Console.WriteLine($"{report.Id} {report.Date:u} {report.Kind} {report.Selection} {report.Commit ?? "unknown"} {report.Scores?.Verdict.ToString() ?? "Partial"}");
            }
            return 0;
        }
        if (args is ["rescore", var saved])
        {
            string archive = Path.Combine(runs, Guid.ParseExact(saved, "N").ToString("N"));
            return Save(archive);
        }
        bool wait = args.ElementAtOrDefault(3) != "no-wait";
        if (args.Length != (wait ? 3 : 4) || args[0] is not ("run" or "plan" or "resume"))
        {
            throw new ArgumentException("Use tools/Benchmark.ps1 -Plan, -Quick, -Standard, -Full or -Resume <id>.");
        }

        bool resume = args[0] == "resume";
        string id = resume ? Guid.ParseExact(args[2], "N").ToString("N") : Guid.NewGuid().ToString("N");
        string folder = Path.Combine(runs, id);
        if (resume && !Directory.Exists(folder))
        {
            throw new InvalidDataException("Unknown run ID.");
        }
        var suite = ResolvedSuite.Load(root, args[1]);
        var definition = suite.Definition;
        string selection = resume ? Files.Read<Execution>(Path.Combine(folder, "execution.json")).Selection : args[2];
        Console.WriteLine($"Suite {definition.Version} ({(definition.Released ? "released" : "draft")}), {selection}");
        var tasks = Execution.Select(definition, selection);
        Console.WriteLine($"{Execution.MeasuredTime(tasks).TotalMinutes:F0} minutes of load, plus setup and cleanup for each sample.");
        foreach (var task in tasks)
        {
            Console.WriteLine($"{task.Id}: {suite.Workloads[task.Id].Bots} bots, {task.DurationSeconds}s x {Execution.Samples(task).Count()}, {task.Network}");
        }
        if (args[0] == "plan")
        {
            return 0;
        }

        Console.WriteLine($"Run {id}");
        Directory.CreateDirectory(runs);
        using var lease = new FileStream(Path.Combine(runs, ".live"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        var runner = new LoadRunner(root, folder);
        var cases = tasks.Any(t => definition.AreaOf(t) == LiveEvidence.Area) ? LiveSuite.Load(root, definition.Version) : null;
        var stamp = await runner.Prepare(suite, token, integrated: cases != null,
            client: cases != null || tasks.Any(t => definition.AreaOf(t) == "client"));
        var execution = Execution.Open(folder, suite, stamp, selection, resume);
        try
        {
            await execution.Run(folder, definition, (task, attempt, limit) => definition.AreaOf(task) == LiveEvidence.Area
                ? Integrated.Measure(root, runner, folder, cases!, stamp, task, attempt, limit)
                : runner.Execute(task, attempt, limit), token, wait ? runner.Quiet : null);
        }
        catch
        {
            Save(folder);
            throw;
        }
        Console.WriteLine($"Evidence in {folder}");
        return Save(folder);

        LiveReport Reopen(string path)
        {
            var session = Files.Read<LiveSession>(Path.Combine(path, "session.json"));
            return LiveReport.Reopen(root, LiveSuite.Load(root, session.Suite), Path.GetFullPath(path));
        }

        int Save(string directory)
        {
            using var index = new History(runs);
            return index.Store(Report.FromRun(directory));
        }
    }

    private static int Compare(string artifacts, string[] ids)
    {
        List<string> problems = [];
        var runs = SavedRun.ReadAll(artifacts, problems);
        var (before, after) = ids switch
        {
            [var only] when only.Equals("baseline", StringComparison.OrdinalIgnoreCase) => Baselines.Latest(artifacts, runs),
            [var first, var second] => (SavedRun.Find(artifacts, first), SavedRun.Find(artifacts, second)),
            _ => throw new ArgumentException("Supply two run IDs or Baseline.")
        };
        foreach (string line in Comparison.Create(before, after, runs).Lines())
        {
            Console.WriteLine(line);
        }
        return 0;
    }
}
