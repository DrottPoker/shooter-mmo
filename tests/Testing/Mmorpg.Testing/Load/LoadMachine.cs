using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Mmorpg.Testing.Load;

// The computer of a load result, because numbers of two computers cannot be compared.
public sealed record LoadMachine(string Cpu, int LogicalProcessors, long MemoryBytes)
{
    private const double Gigabyte = 1024d * 1024 * 1024;

    public static LoadMachine Current() =>
        new(CpuName(), ProcessorSets.ReadProcessors().Count, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    // The commit of the checkout that is measured.
    public static string Commit()
    {
        var start = new ProcessStartInfo("git", ["-C", RepositoryPaths.Root, "rev-parse", "HEAD"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        using var git = Process.Start(start)!;
        var commit = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        return git.ExitCode == 0 ? commit : throw new InvalidOperationException("git did not name the commit.");
    }

    // The memory that a program can still get without another one losing some.
    public static double FreeGigabytes()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status)
                ? status.AvailablePhysical / Gigabyte
                : throw new InvalidOperationException("Windows did not say how much memory is free.");
        }

        var available = File.ReadLines("/proc/meminfo").First(line => line.StartsWith("MemAvailable:", StringComparison.Ordinal));
        return double.Parse(available.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture) * 1024 / Gigabyte;
    }

    private static string CpuName()
    {
        if (OperatingSystem.IsWindows())
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString") is string name ? name.Trim() : "unknown";
        }

        var model = File.ReadLines("/proc/cpuinfo").FirstOrDefault(line => line.StartsWith("model name", StringComparison.Ordinal));
        return model is null ? "unknown" : model[(model.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    // MEMORYSTATUSEX. Windows fills in all of it.
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
