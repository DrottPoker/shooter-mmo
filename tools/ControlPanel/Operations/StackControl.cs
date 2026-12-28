namespace Mmorpg.Tools.ControlPanel.Operations;

internal sealed record StackCommand(string File, string[] Arguments);
internal sealed record StackResult(string Action, int ExitCode, string[] Output);
internal sealed record StackState(string? Running, string[] Output, StackResult? Last);

// Starts and stops the local services and the monitoring stack with the same scripts as the command line. One at
// a time, and always to its end.
internal sealed class StackControl(Func<StackCommand, Action<string>, Task<int>> run)
{
    private const int KeptLines = 200;
    private static readonly string[] Compose = ["compose", "-f", "docker-compose.observability.yml"];

    internal static readonly IReadOnlyDictionary<string, StackCommand> Commands = new Dictionary<string, StackCommand>(StringComparer.Ordinal)
    {
        ["start-game"] = Script("./tools/LocalStack.ps1 Start"),
        ["stop-game"] = Script("./tools/LocalStack.ps1 Stop"),
        ["restart-directory"] = Restart("DirectoryService"),
        ["restart-game"] = Restart("GameService"),
        ["restart-social"] = Restart("SocialService"),
        ["start-monitoring"] = new("docker", [.. Compose, "up", "-d", "--wait"]),
        ["stop-monitoring"] = new("docker", [.. Compose, "down"])
    };

    private readonly Lock gate = new();
    private readonly Queue<string> output = [];
    private string? action;
    private StackResult? last;

    internal Task Running { get; private set; } = Task.CompletedTask;
    internal bool IsRunning => !Running.IsCompleted;

    // Null when the command started, else why not.
    internal string? Start(string wanted)
    {
        if (!Commands.TryGetValue(wanted, out var command))
        {
            return "Unknown action.";
        }
        lock (gate)
        {
            if (IsRunning)
            {
                return "The local stack is already starting or stopping.";
            }
            action = wanted;
            output.Clear();
            Running = Task.Run(() => Run(wanted, command));
            return null;
        }
    }

    internal StackState State()
    {
        lock (gate)
        {
            return new(IsRunning ? action : null, [.. output], last);
        }
    }

    private async Task Run(string wanted, StackCommand command)
    {
        int code = 1;
        try
        {
            code = await run(command, Line);
        }
        catch (Exception ex)
        {
            Line($"The command did not start. {ex.Message}");
        }
        lock (gate)
        {
            last = new(wanted, code, [.. output]);
        }
    }

    private void Line(string text)
    {
        lock (gate)
        {
            output.Enqueue(text);
            if (output.Count > KeptLines)
            {
                output.Dequeue();
            }
        }
    }

    private static StackCommand Restart(string service) =>
        Script($"./tools/LocalStack.ps1 Stop {service}; ./tools/LocalStack.ps1 Start {service}");

    private static StackCommand Script(string script) =>
        new("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", $"$ErrorActionPreference = 'Stop'; {script}"]);
}
