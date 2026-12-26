using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Mmorpg.Testing.Load;

// A service under test as it runs in a stack: a process of its own, on processors of its own when it
// gets some.
public abstract class LoadServiceProcess : IDisposable
{
    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(30);
    private readonly Process process;
    private readonly Queue<string> log = new();

    protected LoadServiceProcess(string assembly, IReadOnlyDictionary<string, string> environment, IReadOnlyCollection<int> processors)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // By its own program where it has one, so that a sampler finds the process by its name.
        var program = Path.ChangeExtension(assembly, ".exe");
        var isProgram = OperatingSystem.IsWindows() && File.Exists(program);
        var start = new ProcessStartInfo(isProgram ? program : "dotnet", isProgram ? [] : [assembly])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath()
        };
        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        process = ProcessorSets.Start(start, processors);
        process.OutputDataReceived += Keep;
        process.ErrorDataReceived += Keep;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public int Id => process.Id;
    public bool HasExited => process.HasExited;
    protected nint Handle => process.Handle;

    // The last lines that it wrote.
    public string Log
    {
        get
        {
            lock (log)
            {
                return string.Join(Environment.NewLine, log);
            }
        }
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public (double ProcessorSeconds, long Bytes) Usage()
    {
        process.Refresh();
        return (process.TotalProcessorTime.TotalSeconds, process.PrivateMemorySize64);
    }

    public void Kill()
    {
        process.Kill();
        process.WaitForExit();
    }

    public void Dispose()
    {
        if (!process.HasExited)
        {
            Kill();
        }

        process.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task WaitUntilReadyAsync(Uri ready, CancellationToken ct)
    {
        using var http = new HttpClient();
        for (var waited = Stopwatch.StartNew(); ; await Task.Delay(100, ct))
        {
            try
            {
                using var answer = await http.GetAsync(ready, ct);
                if (answer.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            if (HasExited || waited.Elapsed > StartTime)
            {
                throw new InvalidOperationException($"{GetType().Name} did not start: {Log}");
            }
        }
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
