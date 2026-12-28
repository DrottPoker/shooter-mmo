using System.Diagnostics;
using System.IO.Pipes;
using System.Text;

namespace Mmorpg.Tools.Benchmark;

// A second engine that measures for the panel. A pipe ties them together: when the panel closes it, or ends in
// any way, the engine stops as after Ctrl+C and cleans up by itself.
internal static class EngineProcess
{
    internal const string StopWith = "stop-with";
    private const int ConnectMilliseconds = 10_000;

    // Builds the checkout as it is now, so a run from the panel measures the same as one from the command line.
    internal static async Task<int> Run(string root, string suite, string selection, Action<string> line, CancellationToken stop)
    {
        line("Building the benchmark.");
        int built = await Command(root, "dotnet", ["build", "tools/Benchmark", "-c", "Release", "--nologo", "-v", "q"], line);
        stop.ThrowIfCancellationRequested();
        return built != 0 ? built
            : await Run(root, Path.Combine(root, "tools/Benchmark/bin/Release/net10.0/Mmorpg.Tools.Benchmark.exe"), ["run", suite, selection], line, stop);
    }

    // Runs a program to its end and passes its output on.
    internal static async Task<int> Command(string root, string file, string[] arguments, Action<string> line)
    {
        using var process = Start(root, file, arguments, line, out var output);
        await Finish(process, output);
        return process.ExitCode;
    }

    internal static async Task<int> Run(string root, string file, string[] arguments, Action<string> line, CancellationToken stop)
    {
        string name = "mmorpg-benchmark-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = pipe.WaitForConnectionAsync(CancellationToken.None).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        using var process = Start(root, file, [.. arguments, StopWith, name], line, out var output);
        using var closing = stop.Register(pipe.Dispose);
        await Finish(process, output);
        return process.ExitCode;
    }

    // The engine's end of the pipe.
    internal static async Task Listen(string name, CancellationTokenSource stop)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(ConnectMilliseconds);
        _ = Watch();

        async Task Watch()
        {
            using (pipe)
            {
                try
                {
                    _ = await pipe.ReadAsync(new byte[1]);
                }
                catch (IOException)
                {
                    // The panel ended without closing its end.
                }
                await stop.CancelAsync();
            }
        }
    }

    private static Process Start(string root, string file, string[] arguments, Action<string> line, out Task output)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        var process = Process.Start(info) ?? throw new IOException($"Could not start {file}.");
        output = Task.WhenAll(Read(process.StandardOutput), Read(process.StandardError));
        return process;

        async Task Read(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } text)
            {
                line(text);
            }
        }
    }

    private static async Task Finish(Process process, Task output)
    {
        await process.WaitForExitAsync();
        try
        {
            // A build server can outlive the build and keep its output open.
            await output.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
    }
}
