using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class StressWorkerOnlyInstructionsTests
{
    [Fact]
    public void PrintsASecretTheGeneratorGenerated()
    {
        var options = StressGeneratorOptions.Parse([], Directory.GetCurrentDirectory());
        using var output = new StringWriter();

        StressWorkerOnlyInstructions.Write(options, output);

        Assert.Contains($"$env:SIMULATION_WORKER_SERVICE_SECRET='{options.WorkerSecret}'", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(StressWorkerOnlyInstructions.SuppliedSecretPlaceholder, output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void PrintsAPlaceholderForASuppliedSecret()
    {
        const string secret = "0123456789abcdef0123456789abcdef";
        var options = StressGeneratorOptions.Parse(["--worker-secret", secret], Directory.GetCurrentDirectory());
        using var output = new StringWriter();

        StressWorkerOnlyInstructions.Write(options, output);

        Assert.Contains(
            $"$env:SIMULATION_WORKER_SERVICE_SECRET='{StressWorkerOnlyInstructions.SuppliedSecretPlaceholder}'",
            output.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain(secret, output.ToString(), StringComparison.Ordinal);
    }
}
