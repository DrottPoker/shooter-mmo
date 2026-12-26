using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Mmorpg.SocialService.Tests;

// One SocialService as it runs in a stack: a process of its own with a port, a pool and a memory of its own.
internal sealed class SocialServiceProcess : IDisposable
{
    // Beside the service under test, so another release can take its place.
    internal const string AssemblyVariable = "MMORPG_SOCIAL_ASSEMBLY";
    private readonly Process process;
    private readonly Queue<string> log = new();

    private SocialServiceProcess(string connection, Uri directory, int port, int processors)
    {
        // A loopback address has 16,384 ports for the clients' side, so many connections need several.
        Endpoints = Enumerable.Range(1, 8).Select(host => new Uri($"ws://127.0.0.{host}:{port}/social")).ToArray();
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath()
        };
        start.ArgumentList.Add(Environment.GetEnvironmentVariable(AssemblyVariable) is { Length: > 0 } other
            ? other : typeof(SocialHub).Assembly.Location);
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["ASPNETCORE_URLS"] = string.Join(';', Enumerable.Range(1, 8).Select(host => $"http://127.0.0.{host}:{port}"));
        start.Environment["ConnectionStrings__Social"] = connection;
        start.Environment["Social__ServiceKey"] = DirectoryStandIn.Key;
        start.Environment["Social__DirectoryServiceBaseUrl"] = directory.ToString();
        if (processors > 0)
        {
            start.Environment["DOTNET_PROCESSOR_COUNT"] = processors.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        process = Process.Start(start)!;
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    internal Uri[] Endpoints { get; }
    internal int Id => process.Id;
    internal bool HasExited => process.HasExited;

    internal string Log
    {
        get
        {
            lock (log)
            {
                return string.Join(Environment.NewLine, log);
            }
        }
    }

    // Without a number of processors it shares them all.
    internal static async Task<SocialServiceProcess> StartAsync(string connection, Uri directory, int processors, int index, CancellationToken ct)
    {
        // Processors of its own, so two instances have twice the processors of one.
        var first = index * processors;
        if (first + processors > Environment.ProcessorCount)
        {
            throw new InvalidOperationException(
                $"Instance {index + 1} needs {processors} processors of its own, and the computer has {Environment.ProcessorCount}.");
        }

        var service = new SocialServiceProcess(connection, directory, FreePort(), processors);
        try
        {
            if (processors > 0 && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            {
                service.process.ProcessorAffinity = (nint)(((1L << processors) - 1) << first);
            }

            using var http = new HttpClient();
            var ready = new UriBuilder(service.Endpoints[0]) { Scheme = "http", Path = "/health/ready" }.Uri;
            for (var waited = Stopwatch.StartNew(); ; await Task.Delay(100, ct))
            {
                try
                {
                    using var answer = await http.GetAsync(ready, ct);
                    if (answer.IsSuccessStatusCode)
                    {
                        return service;
                    }
                }
                catch (HttpRequestException)
                {
                    // Not listening yet.
                }

                if (service.HasExited || waited.Elapsed > TimeSpan.FromSeconds(30))
                {
                    throw new InvalidOperationException("SocialService did not start: " + service.Log);
                }
            }
        }
        catch
        {
            service.Dispose();
            throw;
        }
    }

    internal (double ProcessorSeconds, long Bytes) Usage()
    {
        process.Refresh();
        return (process.TotalProcessorTime.TotalSeconds, process.PrivateMemorySize64);
    }

    internal void Kill()
    {
        process.Kill();
        process.WaitForExit();
    }

    // Stops every thread without closing anything, like a computer that hangs, until it goes on.
    internal void Hang(bool hang)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(0, hang ? NtSuspendProcess(process.Handle) : NtResumeProcess(process.Handle));
            return;
        }

        using var signal = Process.Start("kill", [hang ? "-STOP" : "-CONT", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        signal.WaitForExit();
        Assert.Equal(0, signal.ExitCode);
    }

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtSuspendProcess(nint process);

    [DllImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtResumeProcess(nint process);

    public void Dispose()
    {
        if (!process.HasExited)
        {
            Kill();
        }

        process.Dispose();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Keep(object sender, DataReceivedEventArgs line)
    {
        lock (log)
        {
            if (line.Data is not null)
            {
                log.Enqueue(line.Data);
                if (log.Count > 200)
                {
                    log.Dequeue();
                }
            }
        }
    }
}
