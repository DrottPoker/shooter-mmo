namespace Mmorpg.Tools.DeploySmokeTest;

// The Docker steps in the middle of the test with two Shard Groups, which the caller takes. The test
// prints WAITING with the name of a step, and the caller makes the file <name>.done when it took it.
public sealed class GroupSteps(string directory, TextWriter output, TimeSpan? timeout = null)
{
    public const string WaitingMarker = "WAITING";

    // The longest step stops, restores and starts a group.
    private readonly TimeSpan limit = timeout ?? TimeSpan.FromMinutes(6);

    public async Task TakenAsync(string step, CancellationToken cancellationToken)
    {
        output.WriteLine($"{WaitingMarker} {step}");
        output.Flush();
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(limit);
        try
        {
            while (!File.Exists(Path.Combine(directory, $"{step}.done")))
            {
                await Task.Delay(100, waiting.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SmokeException($"the caller did not take the step {step} within {limit.TotalSeconds:0} s");
        }
    }
}
