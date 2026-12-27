using System.Globalization;

namespace Mmorpg.Tools.Benchmark;

// The verbs behind tools/Get-Capacity.ps1 and tools/Measure-Capacity.ps1.
internal static class CapacityProgram
{
    internal static async Task<int> Run(string root, string[] args, CancellationToken token)
    {
        var data = Path.Combine(root, "tools", "capacity");
        var measurements = Path.Combine(data, "measurements.json");
        var predictions = Path.Combine(data, "predictions.json");
        switch (args)
        {
            case ["watch", var folder, var owner]:
                return await CapacityWatch.Run(folder, Number(owner), token);
            case ["collect", var folder]:
                var runs = CapacityCollector.Collect(root, folder);
                Files.Write(measurements, CapacityCollector.Merge(ReadList<CapacityRun>(measurements), runs, CapacityCollector.Servers(root, runs[0].Commit)));
                Print(runs);
                return 0;
            case ["check", var folder]:
                // tools/Measure-Capacity.ps1 repeats a step that says nothing.
                var step = CapacityCollector.Step(root, folder);
                Print(step);
                return step.Any(run => run.Verdict == CapacityVerdict.Invalid) ? 2 : 0;
            case ["predict", var part, var players, var instances]:
                var made = ReadList<CapacityPrediction>(predictions);
                var prediction = CapacityPredictions.Create(ReadList<CapacityRun>(measurements), part, Number(players), Number(instances), DateTime.UtcNow);
                if (made.Any(old => (old.Part, old.Players, old.Instances, old.Servers, old.Computer)
                    == (prediction.Part, prediction.Players, prediction.Instances, prediction.Servers, prediction.Computer)))
                {
                    throw new InvalidDataException("This prediction exists, and a prediction is never changed.");
                }

                Files.Write(predictions, made.Append(prediction).ToArray());
                foreach (var (metric, value) in prediction.Values)
                {
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{metric}: {value.Low:0.####} to {value.High:0.####}"));
                }

                return 0;
            case ["compare"]:
                foreach (var row in CapacityPredictions.Compare(ReadList<CapacityPrediction>(predictions), ReadList<CapacityRun>(measurements)))
                {
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"{row.Part} {row.Players} {row.Metric}: predicted {row.Predicted.Low:0.####} to {row.Predicted.High:0.####}, measured {row.Measured:0.####}, miss {row.Miss:+0.0%;-0.0%;0%}{(row.Counts ? string.Empty : " (not judged: the run failed or the computer was full)")}"));
                }

                return 0;
            case ["answer", var output, var perShard, var perGroup, .. var sizes] when sizes.Length > 0:
                var all = ReadList<CapacityRun>(measurements);
                var assumptions = Files.Read<CapacityAssumptions>(Path.Combine(data, "assumptions.json"));
                var compared = CapacityPredictions.Compare(ReadList<CapacityPrediction>(predictions), all);
                var calculation = new CapacityCalculation(all, assumptions, CapacityPredictions.Widening(compared));
                var answers = sizes.Select(size => calculation.Answer(new(Number(size), Number(perShard), Number(perGroup)))).ToArray();
                Directory.CreateDirectory(output);
                Files.Write(Path.Combine(output, "capacity.json"), answers);
                var page = Path.Combine(output, "capacity.html");
                var older = CapacityCollector.OlderParts(all, CapacityCollector.Servers(root, "HEAD"));
                await File.WriteAllTextAsync(page, CapacityPage.Create(answers, assumptions, all, compared, older), token);
                CapacityPage.Print(answers, older, Console.Out);
                Console.WriteLine(page);
                return 0;
            default:
                throw new ArgumentException("Unknown capacity command. Use tools/Get-Capacity.ps1.");
        }
    }

    private static void Print(IEnumerable<CapacityRun> runs)
    {
        foreach (var run in runs)
        {
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{run.Id}: {run.Part}, {run.Players} players, {run.Verdict}, computer {run.BusyPercent:0} percent busy. {string.Join(" ", run.Reasons)}"));
        }
    }

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static T[] ReadList<T>(string path) => File.Exists(path) ? Files.Read<T[]>(path) : [];
}
