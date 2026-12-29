using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Mmorpg.Testing;
using Mmorpg.Testing.Load;

namespace Mmorpg.SocialService.Tests;

// One SocialService as it runs in a stack: a process of its own with a port, a pool and a memory of its own.
internal sealed class SocialServiceProcess : LoadServiceProcess
{
    // Beside the service under test, so another release can take its place.
    internal const string AssemblyVariable = "MMORPG_SOCIAL_ASSEMBLY";

    // A loopback address has 16,384 ports for the clients' side, so many connections need several.
    internal const int Hosts = 8;

    private SocialServiceProcess(string connection, Uri directory, int port, IReadOnlyCollection<int> processors)
        : base(Assembly, new Dictionary<string, string>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["ASPNETCORE_URLS"] = string.Join(';', Enumerable.Range(1, Hosts).Select(host => $"http://127.0.0.{host}:{port}")),
            ["ConnectionStrings__Social"] = connection,
            ["Social__ServiceKey"] = DirectoryStandIn.Key,
            ["Social__DirectoryServiceBaseUrl"] = directory.ToString()
        }, processors)
    {
        Endpoints = [.. Enumerable.Range(1, Hosts).Select(host => new Uri($"ws://127.0.0.{host}:{port}/social"))];
    }

    internal Uri[] Endpoints { get; }

    private static string Assembly => Environment.GetEnvironmentVariable(AssemblyVariable) is { Length: > 0 } other
        ? other : typeof(SocialHub).Assembly.Location;

    // Without processors of its own it shares them all.
    internal static async Task<SocialServiceProcess> StartAsync(
        string connection, Uri directory, IReadOnlyCollection<int> processors, CancellationToken ct)
    {
        var service = new SocialServiceProcess(connection, directory, LoopbackPorts.Take(), processors);
        try
        {
            await service.WaitUntilReadyAsync(
                new UriBuilder(service.Endpoints[0]) { Scheme = "http", Path = "/health/ready" }.Uri, ct);
            return service;
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }

    // Stops every thread without closing anything, like a computer that hangs, until it goes on.
    internal void Hang(bool hang)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(0, hang ? NtSuspendProcess(Handle) : NtResumeProcess(Handle));
            return;
        }

        using var signal = Process.Start("kill", [hang ? "-STOP" : "-CONT", Id.ToString(CultureInfo.InvariantCulture)]);
        signal.WaitForExit();
        Assert.Equal(0, signal.ExitCode);
    }

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtSuspendProcess(nint process);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtResumeProcess(nint process);
}
