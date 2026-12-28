using System.Diagnostics;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.ControlPanel.Admin;
using Mmorpg.Tools.ControlPanel.Operations;

namespace Mmorpg.Tools.ControlPanel;

// The control panel of the game on this computer. tools/ControlPanel.ps1 starts it, see docs/CONTROL_PANEL.md.
internal static class Program
{
    private const string Usage = "Usage: run tools/ControlPanel.ps1 from the repository.";

    private static async Task<int> Main(string[] args)
    {
        string root = Directory.GetCurrentDirectory();
        if (args.Length != 3 || !PanelSite.Pages.Contains(args[0]) || args[2] is not ("browser" or "no-browser") ||
            !File.Exists(Path.Combine(root, "Mmorpg.slnx")))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        var benchmark = Panel.Create(root, args[1]);
        using var monitoring = new GrafanaClient(new(PanelSite.GrafanaAddress));
        using var services = new ServiceStatus(LocalService.All);
        using var admin = new GameAdmin(root, LocalService.All);
        var stack = new StackControl((command, line) => EngineProcess.Command(root, command.File, command.Arguments, line));
        await using var app = PanelSite.Create(root, PanelSite.Port, benchmark, admin, new(root, monitoring), new(services, monitoring), stack);
        await app.StartAsync(stop.Token);
        string address = $"http://127.0.0.1:{PanelSite.Port}/{args[0]}/";
        Console.WriteLine($"Control panel: {address}");
        Console.WriteLine("Keep this window open. Ctrl+C closes the panel and stops its benchmark run. The game's services go on.");
        if (args[2] == "browser")
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        try
        {
            await Task.Delay(Timeout.Infinite, stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
        if (!benchmark.Running.IsCompleted)
        {
            Console.WriteLine("Stopping the run and removing its services. This can take a few minutes.");
            benchmark.Stop();
            await benchmark.Running;
        }
        // A stack script that is cut off would leave half a stack.
        await stack.Running;
        await app.StopAsync(CancellationToken.None);
        return 0;
    }
}
