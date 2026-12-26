using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Mmorpg.Testing.Load;

// Which logical processors a load measurement gives to each process under test, and which ones the
// test process keeps for its clients and stand-ins. A computer with fast and slow processors gives
// the fast ones to the services, so a number does not depend on where Windows put them.
public sealed record ProcessorSets(IReadOnlyList<IReadOnlyList<int>> Services, IReadOnlyList<int> Clients, bool Mixed)
{
    // An affinity mask has one bit per processor.
    private const int MaximumProcessors = 64;
    private static readonly Lock Starting = new();

    // Processors as the computer names them, each with its class: a higher class is faster.
    public static ProcessorSets Choose(
        IReadOnlyList<(int Index, int Class)> processors, int services, int perService, bool allowMixed)
    {
        ArgumentNullException.ThrowIfNull(processors);
        ArgumentOutOfRangeException.ThrowIfLessThan(services, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(perService, 1);
        var needed = services * perService;
        var ordered = processors.OrderByDescending(processor => processor.Class).ThenBy(processor => processor.Index).ToArray();
        var fast = ordered.Count(processor => processor.Class == ordered[0].Class);
        if (needed > fast && fast < ordered.Length && !allowMixed)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"{services} processes with {perService} processors each need {needed} processors of the fastest class, and this computer has {fast}. Choose fewer, or allow slower ones with -MixedProcessors."));
        }

        if (needed >= ordered.Length)
        {
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                $"{services} processes with {perService} processors each leave none of {ordered.Length} processors to the clients."));
        }

        var indexes = ordered.Select(processor => processor.Index).ToArray();
        return new ProcessorSets(
            [.. indexes.Take(needed).Chunk(perService)],
            [.. indexes.Skip(needed).Order()],
            Mixed: needed > fast);
    }

    public static ProcessorSets ForThisComputer(int services, int perService, bool allowMixed) =>
        Choose(ReadProcessors(), services, perService, allowMixed);

    // The processors of this computer with their efficiency class. Where the system names none, all
    // have the same one.
    public static IReadOnlyList<(int Index, int Class)> ReadProcessors()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [.. Enumerable.Range(0, Math.Min(Environment.ProcessorCount, MaximumProcessors)).Select(index => (index, 0))];
        }

        GetSystemCpuSetInformation(null, 0, out var length, 0, 0);
        var buffer = new byte[length];
        return GetSystemCpuSetInformation(buffer, length, out length, 0, 0)
            ? ParseCpuSets(buffer.AsSpan(0, (int)length))
            : throw new InvalidOperationException("Windows did not name its processors.");
    }

    // SYSTEM_CPU_SET_INFORMATION: the size of the entry at 0, the logical processor at 14 and its
    // efficiency class at 18.
    public static IReadOnlyList<(int Index, int Class)> ParseCpuSets(ReadOnlySpan<byte> entries)
    {
        var processors = new List<(int, int)>();
        while (!entries.IsEmpty)
        {
            var size = entries.Length < 19 ? 0 : BitConverter.ToInt32(entries);
            if (size < 19 || size > entries.Length)
            {
                throw new InvalidOperationException("Windows described its processors in a way that this does not know.");
            }

            processors.Add((entries[14], entries[18]));
            entries = entries[size..];
        }

        return processors;
    }

    public static nint MaskOf(IEnumerable<int> processors)
    {
        ArgumentNullException.ThrowIfNull(processors);
        return (nint)processors.Aggregate(0L, (mask, index) => mask | (1L << index));
    }

    // Keeps this process on the clients' processors until the answer is disposed.
    public IDisposable HoldClients()
    {
        var before = Affinity;
        Affinity = MaskOf(Clients);
        return new Hold(before);
    }

    // Starts a process that has the given processors from its first instruction on, because .NET
    // reads them when it starts. A child gets the processors of the process that starts it.
    public static Process Start(ProcessStartInfo start, IReadOnlyCollection<int> processors)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(processors);
        lock (Starting)
        {
            var before = Affinity;
            try
            {
                if (processors.Count > 0)
                {
                    start.Environment["DOTNET_PROCESSOR_COUNT"] = processors.Count.ToString(CultureInfo.InvariantCulture);
                    Affinity = MaskOf(processors);
                }

                return Process.Start(start) ?? throw new InvalidOperationException($"{start.FileName} did not start.");
            }
            finally
            {
                Affinity = before;
            }
        }
    }

    // Zero where the system has none to set.
    private static nint Affinity
    {
        get
        {
            using var self = Process.GetCurrentProcess();
            return OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? self.ProcessorAffinity : 0;
        }
        set
        {
            using var self = Process.GetCurrentProcess();
            if ((OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) && self.ProcessorAffinity != value)
            {
                self.ProcessorAffinity = value;
            }
        }
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        [Out] byte[]? information, uint length, out uint returned, nint process, uint flags);

    private sealed class Hold(nint before) : IDisposable
    {
        public void Dispose() => Affinity = before;
    }
}
