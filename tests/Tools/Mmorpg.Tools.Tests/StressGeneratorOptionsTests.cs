using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class StressGeneratorOptionsTests
{
    [Fact]
    public void DefaultsUseLoopbackAuthorityAndBoundedRamp()
    {
        var options = StressGeneratorOptions.Parse([], Directory.GetCurrentDirectory());

        Assert.Equal(StressRunMode.WorkerOnly, options.Mode);
        Assert.Equal(StressWorkloadProfile.Lifecycle, options.Workload);
        Assert.True(options.AuthorityUrl.IsLoopback);
        Assert.Equal(100, options.BotCount);
        Assert.Equal(25, options.RampStep);
        Assert.Equal("development-world-1", options.WorldId);
        Assert.Equal("local-shard-2", options.ShardId);
        Assert.Equal("local-simulation-worker-2", options.WorkerId);
        Assert.Equal(27016, options.WorkerUdpPort);
        Assert.Equal((0, 0, 0), (options.LootHotspotX, options.LootHotspotY, options.LootHotspotZ));
        Assert.Equal("Stress Bot 1", $"Stress Bot {options.BotStartIndex}");
        Assert.NotNull(options.WorkerSecret);
        Assert.True(options.WorkerSecret.Length >= 32);
    }

    [Fact]
    public void WorkerOnlyRejectsDurableGameplayWorkload()
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                ["--mode", "worker-only", "--workload", "inventory"],
                Directory.GetCurrentDirectory()));

        Assert.Contains("full-stack", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RejectsNonLoopbackAuthority()
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                ["--authority-url", "http://192.0.2.1:5099"],
                Directory.GetCurrentDirectory()));

        Assert.Contains("loopback", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParsesExplicitStressShape()
    {
        var options = StressGeneratorOptions.Parse(
            [
                "--bots", "40",
                "--bot-start-index", "101",
                "--ramp-step", "10",
                "--duration-seconds", "30",
                "--worker-secret", "0123456789abcdef0123456789abcdef"
            ],
            Directory.GetCurrentDirectory());

        Assert.Equal(40, options.BotCount);
        Assert.Equal(101, options.BotStartIndex);
        Assert.Equal(10, options.RampStep);
        Assert.Equal(TimeSpan.FromSeconds(30), options.SteadyDuration);
    }

    // A burst is a login or a logout burst of the full stack, and it and its deadline fit the
    // steady interval.
    [Fact]
    public void ABurstNeedsTheFullStackAndFitsTheSteadyInterval()
    {
        string[] fullStack =
        [
            "--mode", "full-stack",
            "--postgres-connection-string", "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
            "--confirm-disposable-database", "shooter_mmo_stack_stress_test",
            "--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase,
            "--duration-seconds", "90"
        ];

        var login = StressGeneratorOptions.Parse(
            [.. fullStack, "--login-burst-accounts", "500", "--burst-at-seconds", "10", "--burst-deadline-seconds", "60"],
            Directory.GetCurrentDirectory(),
            DirectoryDatabase);
        var logout = StressGeneratorOptions.Parse(
            [.. fullStack, "--logout-burst-accounts", "250"],
            Directory.GetCurrentDirectory(),
            DirectoryDatabase);
        var none = StressGeneratorOptions.Parse(fullStack, Directory.GetCurrentDirectory(), DirectoryDatabase);

        Assert.Equal(new StressBurstOptions(StressBurstKind.Login, 500, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60)), login.Burst);
        Assert.Equal(new StressBurstOptions(StressBurstKind.Logout, 250, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60)), logout.Burst);
        Assert.Null(none.Burst);
        AssertRefused([.. fullStack, "--login-burst-accounts", "5", "--logout-burst-accounts", "5"], "not both");
        AssertRefused([.. fullStack, "--login-burst-accounts", "5", "--burst-at-seconds", "40", "--burst-deadline-seconds", "60"], "does not fit");
        AssertRefused([.. fullStack, "--burst-at-seconds", "5"], "need --login-burst-accounts");
        AssertRefused(["--login-burst-accounts", "5"], "full-stack");

        static void AssertRefused(string[] arguments, string expected)
        {
            var exception = Assert.Throws<StressGeneratorOptionException>(() =>
                StressGeneratorOptions.Parse(arguments, Directory.GetCurrentDirectory(), DirectoryDatabase));
            Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FullStackRequiresDisposableDatabaseConfirmation()
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                [
                    "--mode", "full-stack",
                    "--postgres-connection-string",
                    "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test"
                ],
                Directory.GetCurrentDirectory()));

        Assert.Contains(
            "confirm-disposable-database",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    // The run writes to the databases of both services, so both are named and confirmed.
    [Theory]
    [InlineData(false, true, "STACK_STRESS_DIRECTORY_POSTGRES")]
    [InlineData(true, false, "confirm-disposable-directory-database")]
    public void FullStackRequiresTheDatabaseOfDirectoryServiceAndItsConfirmation(bool named, bool confirmed, string expected)
    {
        string[] confirmation = confirmed ? ["--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase] : [];
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                [
                    "--mode", "full-stack",
                    "--postgres-connection-string",
                    "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
                    "--confirm-disposable-database", "shooter_mmo_stack_stress_test",
                    .. confirmation
                ],
                Directory.GetCurrentDirectory(),
                name => named ? DirectoryDatabase(name) : null));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParsesSafeFullStackMode()
    {
        var options = StressGeneratorOptions.Parse(
            [
                "--mode", "full-stack",
                "--postgres-connection-string",
                "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
                "--confirm-disposable-database", "shooter_mmo_stack_stress_test",
                "--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase,
                "--run-id", "smoke01",
                "--session-validation-requests-per-bot", "20"
            ],
            Directory.GetCurrentDirectory(),
            DirectoryDatabase);

        Assert.Equal(StressRunMode.FullStack, options.Mode);
        Assert.Equal(new Uri("http://127.0.0.1:5020"), options.AuthorityUrl);
        Assert.Equal(new Uri("http://127.0.0.1:5000"), options.DirectoryServiceUrl);
        Assert.Null(options.WorkerSecret);
        Assert.Equal("smoke01", options.RunId);
        Assert.Equal(20, options.SessionValidationRequestsPerBot);
    }

    [Fact]
    public void ParsesTheProcessIdsToMeasure()
    {
        var options = StressGeneratorOptions.Parse(
            [
                "--mode", "full-stack",
                "--postgres-connection-string",
                "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
                "--confirm-disposable-database", "shooter_mmo_stack_stress_test",
                "--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase,
                "--game-service-process-id", "4242",
                "--worker-process-id", "4343",
                "--directory-service-process-id", "4444"
            ],
            Directory.GetCurrentDirectory(),
            DirectoryDatabase);

        Assert.Equal([4242], options.GameServiceProcessIds);
        Assert.Equal(4343, options.WorkerProcessId);
        Assert.Equal(4444, options.DirectoryServiceProcessId);
    }

    [Fact]
    public void ProcessIdsAreOptional()
    {
        var options = StressGeneratorOptions.Parse([], Directory.GetCurrentDirectory());

        Assert.Empty(options.GameServiceProcessIds);
        Assert.Null(options.WorkerProcessId);
    }

    [Fact]
    public void WorkerOnlyTakesAWorkerProcessIdButNoGameServiceProcessId()
    {
        var options = StressGeneratorOptions.Parse(
            ["--worker-process-id", "4343"],
            Directory.GetCurrentDirectory());
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                ["--game-service-process-id", "4242"],
                Directory.GetCurrentDirectory()));

        Assert.Equal(4343, options.WorkerProcessId);
        Assert.Contains("full-stack", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("--worker-process-id", "0")]
    [InlineData("--worker-process-id", "-1")]
    [InlineData("--worker-process-id", "worker")]
    public void RejectsAnInvalidProcessId(string option, string value)
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse([option, value], Directory.GetCurrentDirectory()));

        Assert.Contains(option, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KnowsWhetherItGeneratedTheWorkerSecret()
    {
        var generated = StressGeneratorOptions.Parse([], Directory.GetCurrentDirectory());
        var supplied = StressGeneratorOptions.Parse(
            ["--worker-secret", "0123456789abcdef0123456789abcdef"],
            Directory.GetCurrentDirectory());

        Assert.True(generated.WorkerSecretGenerated);
        Assert.False(supplied.WorkerSecretGenerated);
    }

    [Fact]
    public void WorkerOnlyRejectsSessionValidationRequests()
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressGeneratorOptions.Parse(
                ["--session-validation-requests-per-bot", "1"],
                Directory.GetCurrentDirectory()));

        Assert.Contains("full-stack", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(
        "Host=database.example;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
        "shooter_mmo_stack_stress_test",
        "loopback")]
    [InlineData(
        "Host=127.0.0.1;Database=shooter_mmo;Username=test;Password=test",
        "shooter_mmo",
        "stress")]
    [InlineData(
        "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
        "different_database",
        "exactly match")]
    public void RejectsUnsafeFullStackDatabase(
        string connectionString,
        string confirmation,
        string expectedMessage)
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() =>
            StressPostgresSampler.ValidateConnectionString(
                connectionString,
                confirmation));

        Assert.Contains(
            expectedMessage,
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    private static string? DirectoryDatabase(string name) =>
        name == StressGeneratorOptions.DirectoryPostgresConnectionEnvironmentVariable
            ? $"Host=127.0.0.1;Database={StressLoadPlan.DirectoryDatabase};Username=test;Password=test"
            : null;
}
