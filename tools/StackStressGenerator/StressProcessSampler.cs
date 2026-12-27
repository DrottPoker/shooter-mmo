using System.Diagnostics;

namespace Mmorpg.Tools.StackStressGenerator;

public sealed record StressProcessSummary(
    int ProcessId,
    string ProcessName,
    int Samples,
    double AverageSingleCoreCpuPercent,
    double MaximumSingleCoreCpuPercent,
    double AverageMachineCpuPercent,
    double MaximumMachineCpuPercent,
    long InitialWorkingSetBytes,
    long AverageWorkingSetBytes,
    long MaximumWorkingSetBytes,
    long FinalWorkingSetBytes,
    long InitialPrivateMemoryBytes,
    long AveragePrivateMemoryBytes,
    long MaximumPrivateMemoryBytes,
    long FinalPrivateMemoryBytes,
    int SteadyStateSamples,
    long SteadyStateInitialWorkingSetBytes,
    long SteadyStateFinalWorkingSetBytes,
    long SteadyStateMaximumWorkingSetBytes,
    long SteadyStateFirstWindowAverageWorkingSetBytes,
    long SteadyStateLastWindowAverageWorkingSetBytes,
    double SteadyStateWorkingSetTrendBytesPerMinute,
    long SteadyStateInitialPrivateMemoryBytes,
    long SteadyStateFinalPrivateMemoryBytes,
    long SteadyStateMaximumPrivateMemoryBytes,
    long SteadyStateFirstWindowAveragePrivateMemoryBytes,
    long SteadyStateLastWindowAveragePrivateMemoryBytes,
    double SteadyStatePrivateMemoryTrendBytesPerMinute,
    int MaximumThreadCount)
{
    // The working set, and for the generator its own managed heap, over the steady interval.
    public StressMemoryTrend? Memory { get; init; }

    // How many processes the numbers are the sum of, one that ended or joined on the way included.
    // ProcessId is the first of them.
    public int Processes { get; init; } = 1;
}

// Samples one process, or the sum of several processes of one service, once a second. It keeps
// sums, extremes, and the steady interval's trend accumulators instead of the samples, so a long
// run does not grow the generator's memory with its own measurements. The steady windows are the
// first and the last fifth of the planned steady interval.
public sealed class StressProcessSampler : IDisposable
{
    private const double Mebibyte = 1024d * 1024d;

    private readonly List<MeasuredProcess> processes = [];
    private readonly bool current;
    private readonly string label;

    // Read once: a process that exited, such as GameService stopped for an outage, no longer
    // answers them, and its summary still names it.
    private readonly int processId;
    private readonly string processName;
    private int samples;
    private double singleCoreCpuSum;
    private double singleCoreCpuMaximum;
    private double machineCpuSum;
    private double machineCpuMaximum;
    private long initialWorkingSet;
    private double workingSetSum;
    private long maximumWorkingSet;
    private long finalWorkingSet;
    private long initialPrivateMemory;
    private double privateMemorySum;
    private long maximumPrivateMemory;
    private long finalPrivateMemory;
    private int maximumThreads;
    private SteadyWindow? steady;
    private bool steadyEnded;

    // The generator's own collections and allocation over the steady interval.
    private int steadyStartGeneration2;
    private long steadyStartAllocated;
    private int steadyEndGeneration2;
    private long steadyEndAllocated;
    private long steadyEndTimestamp;
    private TimeSpan? steadyStartProcessorTime;
    private TimeSpan? steadyEndProcessorTime;

    private StressProcessSampler(Process process, bool current, string label)
    {
        processes.Add(new MeasuredProcess(process));
        this.current = current;
        this.label = label;
        processId = process.Id;
        processName = NameOf(process);
    }

    public static StressProcessSampler AttachCurrent()
    {
        return new StressProcessSampler(Process.GetCurrentProcess(), true, "generator");
    }

    public const string GameServiceProcessName = "Mmorpg.GameService";
    public const string DirectoryServiceProcessName = "Mmorpg.DirectoryService";
    public const string WorkerProcessName = "Mmorpg.SimulationWorker";

    public static StressProcessSampler? TryAttach(DateTime workerStartedAt)
    {
        return TryAttach(WorkerProcessName, workerStartedAt);
    }

    // Attaches to exactly the process with this id, which must run under the expected name. It
    // never falls back to a search by name, so a run always measures the process it was given.
    public static StressProcessSampler AttachById(int processId, string expectedName)
    {
        return new StressProcessSampler(OpenById(processId, expectedName), false, Label(expectedName));
    }

    // DirectoryService of the run, by its id when the run was given one.
    public static StressProcessSampler? AttachDirectoryService(StressGeneratorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.DirectoryServiceProcessId is { } processId
            ? AttachById(processId, DirectoryServiceProcessName)
            : TryAttach(DirectoryServiceProcessName);
    }

    // The same for several processes, which are measured as one.
    public static StressProcessSampler AttachByIds(IReadOnlyList<int> processIds, string expectedName)
    {
        ArgumentNullException.ThrowIfNull(processIds);
        var sampler = AttachById(processIds[0], expectedName);
        try
        {
            foreach (var processId in processIds.Skip(1))
            {
                sampler.AddById(processId, expectedName);
            }

            return sampler;
        }
        catch
        {
            sampler.Dispose();
            throw;
        }
    }

    // Measures one more process from now on, such as the one that takes the place of an ended one.
    public void AddById(int processId, string expectedName)
    {
        processes.Add(new MeasuredProcess(OpenById(processId, expectedName)));
    }

    private static Process OpenById(int processId, string expectedName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedName);
        Process process;
        try
        {
            process = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            throw new StressProcessAttachException(
                $"{expectedName} process {processId} cannot be measured because no process with that id runs.");
        }

        try
        {
            if (process.HasExited)
            {
                throw new StressProcessAttachException(
                    $"{expectedName} process {processId} cannot be measured because it has exited.");
            }

            if (NameOf(process) is var name && !string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase))
            {
                throw new StressProcessAttachException(
                    $"{expectedName} process {processId} cannot be measured because process {processId} is {name}.");
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            process.Dispose();
            throw new StressProcessAttachException(
                $"{expectedName} process {processId} cannot be measured because it cannot be read: {exception.Message}");
        }
        catch
        {
            process.Dispose();
            throw;
        }

        Console.WriteLine($"Monitoring {expectedName} process {processId}, the process id the generator was given.");
        return process;
    }

    private static string NameOf(Process process)
    {
        try
        {
            return OperatingSystem.IsLinux()
                ? NameOf(process.ProcessName, File.ReadAllText($"/proc/{process.Id}/cmdline"))
                : process.ProcessName;
        }
        catch (IOException)
        {
            // It ended.
            return process.ProcessName;
        }
    }

    // A Linux container runs a service as "dotnet <dll>", so only its command line names it.
    public static string NameOf(string processName, string commandLine)
    {
        return processName == "dotnet" && commandLine.Split('\0') is [_, var program, ..] && program.EndsWith(".dll", StringComparison.Ordinal)
            ? Path.GetFileNameWithoutExtension(program)
            : processName;
    }

    public static StressProcessSampler? TryAttach(
        string processName,
        DateTime? expectedStartedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(processName);
        var candidates = Process.GetProcessesByName(processName)
            .Where(process => !process.HasExited)
            .ToArray();
        var selected = expectedStartedAt.HasValue
            ? candidates
                .Select(process => new
                {
                    Process = process,
                    StartDistance = GetStartDistance(process, expectedStartedAt.Value)
                })
                .Where(candidate => candidate.StartDistance <= TimeSpan.FromMinutes(2))
                .OrderBy(candidate => candidate.StartDistance)
                .Select(candidate => candidate.Process)
                .FirstOrDefault()
            : candidates.Length == 1
                ? candidates[0]
                : null;
        if (selected is null)
        {
            foreach (var candidate in candidates)
            {
                candidate.Dispose();
            }

            Console.WriteLine(
                candidates.Length == 0
                    ? $"{processName} process metrics are unavailable because no native process was found."
                    : expectedStartedAt.HasValue
                        ? $"{processName} process metrics are unavailable because no native process matched the expected start time."
                        : $"{processName} process metrics are unavailable because multiple native processes are running.");
            return null;
        }

        foreach (var candidate in candidates.Where(candidate => candidate.Id != selected.Id))
        {
            candidate.Dispose();
        }

        Console.WriteLine($"Monitoring {processName} process {selected.Id}.");
        return new StressProcessSampler(selected, false, Label(processName));
    }

    private static string Label(string processName)
    {
        return processName switch
        {
            WorkerProcessName => "worker",
            GameServiceProcessName => "gameService",
            DirectoryServiceProcessName => "directoryService",
            _ => processName
        };
    }

    private static TimeSpan GetStartDistance(Process process, DateTime workerStartedAt)
    {
        try
        {
            return (process.StartTime.ToUniversalTime() - workerStartedAt).Duration();
        }
        catch (InvalidOperationException)
        {
            return TimeSpan.MaxValue;
        }
    }

    // One sample is the sum of the processes that run. One that ended adds nothing more, and one
    // that joined adds from its second sample on, once it has processor time to compare with.
    public void Sample()
    {
        var measured = processes.Select(process => process.Read()).OfType<ProcessReading>().ToArray();
        if (measured.Length == 0)
        {
            return;
        }

        Add(
            measured[^1].Timestamp,
            measured.Sum(reading => reading.SingleCoreCpuPercent),
            measured.Sum(reading => reading.MachineCpuPercent),
            measured.Sum(reading => reading.WorkingSet),
            measured.Sum(reading => reading.PrivateMemory),
            measured.Sum(reading => reading.Threads),
            current ? GC.GetGCMemoryInfo().HeapSizeBytes : null);
    }

    // The steady interval starts; its windows are fifths of the planned duration.
    // The run's steady interval starts at this Stopwatch timestamp; its windows are fifths of the
    // planned duration.
    public void MarkSteadyState(long startTimestamp, TimeSpan plannedDuration)
    {
        if (steady is not null)
        {
            return;
        }

        steady = new SteadyWindow(startTimestamp, plannedDuration);
        steadyStartGeneration2 = GC.CollectionCount(2);
        steadyStartAllocated = GC.GetTotalAllocatedBytes();
        steadyStartProcessorTime = ReadProcessorTime();
    }

    // The run's steady interval ended at this Stopwatch timestamp; later samples count only for
    // the whole run.
    public void MarkSteadyEnd(long endTimestamp)
    {
        if (steady is null || steadyEnded)
        {
            return;
        }

        steadyEnded = true;
        steadyEndGeneration2 = GC.CollectionCount(2);
        steadyEndAllocated = GC.GetTotalAllocatedBytes();
        steadyEndTimestamp = endTimestamp;
        steadyEndProcessorTime = ReadProcessorTime();
    }

    // The processor time of the steady interval, or null before it ended and when a process was gone
    // at one of its ends.
    public double? SteadyProcessorSeconds => (steadyEndProcessorTime - steadyStartProcessorTime)?.TotalSeconds;

    private TimeSpan? ReadProcessorTime()
    {
        return processes.Aggregate((TimeSpan?)TimeSpan.Zero, (sum, process) => sum + process.ReadProcessorTime());
    }

    public StressProcessSummary? CreateSummary()
    {
        if (samples == 0)
        {
            return null;
        }

        var window = steady is { WorkingSet.Samples: > 0 } ? steady : null;
        return new StressProcessSummary(
            processId,
            processName,
            samples,
            singleCoreCpuSum / samples,
            singleCoreCpuMaximum,
            machineCpuSum / samples,
            machineCpuMaximum,
            initialWorkingSet,
            (long)(workingSetSum / samples),
            maximumWorkingSet,
            finalWorkingSet,
            initialPrivateMemory,
            (long)(privateMemorySum / samples),
            maximumPrivateMemory,
            finalPrivateMemory,
            window?.WorkingSet.Samples ?? 0,
            window?.InitialWorkingSet ?? 0,
            window?.FinalWorkingSet ?? 0,
            window?.MaximumWorkingSet ?? 0,
            (long)(window?.WorkingSet.FirstFifth() ?? 0d),
            (long)(window?.WorkingSet.LastFifth() ?? 0d),
            (window?.WorkingSet.SlopePerHour() ?? 0d) / 60d,
            window?.InitialPrivateMemory ?? 0,
            window?.FinalPrivateMemory ?? 0,
            window?.MaximumPrivateMemory ?? 0,
            (long)(window?.PrivateMemory.FirstFifth() ?? 0d),
            (long)(window?.PrivateMemory.LastFifth() ?? 0d),
            (window?.PrivateMemory.SlopePerHour() ?? 0d) / 60d,
            maximumThreads)
        {
            Processes = processes.Count,
            Memory = window is null
                ? null
                : new StressMemoryTrend(
                    label,
                    window.WorkingSet.Samples,
                    window.WorkingSet.SlopePerHour() / Mebibyte,
                    window.WorkingSet.Fifths(1d / Mebibyte),
                    window.ManagedHeap?.SlopePerHour() / Mebibyte,
                    window.ManagedHeap?.Fifths(1d / Mebibyte),
                    SteadySeconds() is { } seconds ? (steadyEndGeneration2 - steadyStartGeneration2) / seconds * 3600d : null,
                    SteadySeconds() is { } allocationSeconds ? (steadyEndAllocated - steadyStartAllocated) / allocationSeconds : null)
        };
    }

    // The length of the steady interval for the generator's own counters, or null for another
    // process or before the interval ended.
    private double? SteadySeconds()
    {
        return current && steadyEnded && steady is not null && steadyEndTimestamp > steady.StartTimestamp
            ? (steadyEndTimestamp - steady.StartTimestamp) / (double)Stopwatch.Frequency
            : null;
    }

    public void Dispose()
    {
        foreach (var process in processes)
        {
            process.Dispose();
        }
    }

    private void Add(
        long timestamp,
        double singleCoreCpuPercent,
        double machineCpuPercent,
        long workingSet,
        long privateMemory,
        int threads,
        long? managedHeap)
    {
        if (samples == 0)
        {
            initialWorkingSet = workingSet;
            initialPrivateMemory = privateMemory;
        }

        samples++;
        singleCoreCpuSum += singleCoreCpuPercent;
        singleCoreCpuMaximum = Math.Max(singleCoreCpuMaximum, singleCoreCpuPercent);
        machineCpuSum += machineCpuPercent;
        machineCpuMaximum = Math.Max(machineCpuMaximum, machineCpuPercent);
        workingSetSum += workingSet;
        maximumWorkingSet = Math.Max(maximumWorkingSet, workingSet);
        finalWorkingSet = workingSet;
        privateMemorySum += privateMemory;
        maximumPrivateMemory = Math.Max(maximumPrivateMemory, privateMemory);
        finalPrivateMemory = privateMemory;
        maximumThreads = Math.Max(maximumThreads, threads);
        if (steady is not null && !steadyEnded && timestamp >= steady.StartTimestamp)
        {
            steady.Add(timestamp, workingSet, privateMemory, managedHeap);
        }
    }

    private sealed record ProcessReading(
        long Timestamp,
        double SingleCoreCpuPercent,
        double MachineCpuPercent,
        long WorkingSet,
        long PrivateMemory,
        int Threads);

    // One process with the processor time of its previous sample.
    private sealed class MeasuredProcess(Process process) : IDisposable
    {
        private TimeSpan previousProcessorTime;
        private long previousTimestamp;
        private bool hasBaseline;

        // Null for the first reading, which only sets what the next one compares with, and for a
        // process that ended.
        public ProcessReading? Read()
        {
            try
            {
                process.Refresh();
                if (process.HasExited)
                {
                    return null;
                }

                var now = Stopwatch.GetTimestamp();
                var processorTime = process.TotalProcessorTime;
                ProcessReading? reading = null;
                if (hasBaseline)
                {
                    var elapsedSeconds = (now - previousTimestamp) / (double)Stopwatch.Frequency;
                    var processorSeconds = (processorTime - previousProcessorTime).TotalSeconds;
                    var singleCore = elapsedSeconds <= 0d ? 0d : Math.Max(0d, processorSeconds / elapsedSeconds * 100d);
                    reading = new ProcessReading(
                        now,
                        singleCore,
                        singleCore / Environment.ProcessorCount,
                        process.WorkingSet64,
                        process.PrivateMemorySize64,
                        process.Threads.Count);
                }

                previousTimestamp = now;
                previousProcessorTime = processorTime;
                hasBaseline = true;
                return reading;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        // Null for a process that ended.
        public TimeSpan? ReadProcessorTime()
        {
            try
            {
                process.Refresh();
                return process.HasExited ? null : process.TotalProcessorTime;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        public void Dispose() => process.Dispose();
    }

    private sealed class SteadyWindow(long startTimestamp, TimeSpan plannedDuration)
    {
        public long StartTimestamp { get; } = startTimestamp;

        public StressTrendAccumulator WorkingSet { get; } = new(startTimestamp, plannedDuration);

        public StressTrendAccumulator PrivateMemory { get; } = new(startTimestamp, plannedDuration);

        public StressTrendAccumulator? ManagedHeap { get; private set; }

        public long InitialWorkingSet { get; private set; }

        public long FinalWorkingSet { get; private set; }

        public long MaximumWorkingSet { get; private set; }

        public long InitialPrivateMemory { get; private set; }

        public long FinalPrivateMemory { get; private set; }

        public long MaximumPrivateMemory { get; private set; }

        public void Add(long timestamp, long workingSet, long privateMemory, long? managedHeap)
        {
            if (WorkingSet.Samples == 0)
            {
                InitialWorkingSet = workingSet;
                InitialPrivateMemory = privateMemory;
            }

            WorkingSet.Add(timestamp, workingSet);
            PrivateMemory.Add(timestamp, privateMemory);
            FinalWorkingSet = workingSet;
            FinalPrivateMemory = privateMemory;
            MaximumWorkingSet = Math.Max(MaximumWorkingSet, workingSet);
            MaximumPrivateMemory = Math.Max(MaximumPrivateMemory, privateMemory);
            if (managedHeap is { } heap)
            {
                ManagedHeap ??= new StressTrendAccumulator(StartTimestamp, plannedDuration);
                ManagedHeap.Add(timestamp, heap);
            }
        }
    }
}

// A process the generator was told to measure by id cannot be measured, so the run cannot run.
public sealed class StressProcessAttachException(string message) : Exception(message);
