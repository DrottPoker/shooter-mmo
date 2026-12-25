using System.Globalization;

namespace Mmorpg.Tools.StackStressGenerator;

// The second Shard Group of a game-service run: a GameService of its own with a PostgreSQL server of
// its own, which tools/Test-Load.ps1 starts from ComposeFile beside the first group's. Redis and
// DirectoryService are shared.
public sealed record StressSecondGroupPlan(
    string GroupId,
    // The name of GameService's log files.
    string Name,
    string GameServiceUrl,
    IReadOnlyDictionary<string, string> GameServiceEnvironment,
    string ComposeFile,
    string PostgresService)
{
    public const string Id = "group-2";
    public const string LogName = "game-service-group-2";
    public const string GroupComposeFile = "docker-compose.stack-stress-group-2.yml";
    public const string PostgresServiceName = "postgres-group-2";
    public const int GameServicePort = StressLoadPlan.FullStackGameServicePort + 1;
    public const int PostgresPort = 56433;
    public const string Database = "shooter_mmo_stack_stress_group_2_test";

    public static readonly string Url = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{GameServicePort}");

    internal const string PostgresConnection =
        "Host=127.0.0.1;Port=56433;Database=shooter_mmo_stack_stress_group_2_test;Username=shooter_mmo_stack_stress;Password=stack_stress_local_only";

    private const string Secret = "stack-stress-local-shard-group-2-secret-2026";
    private const string DirectorySecretSetting = $"ServiceAuthentication__ShardGroups__{Id}";

    // What the plan of a run with two groups masks beside the names of every run.
    public static readonly IReadOnlyList<string> SensitiveNames =
    [
        DirectorySecretSetting,
        StressGeneratorOptions.SecondGroupPostgresConnectionEnvironmentVariable
    ];

    // Everything of the first group's GameService, so both have the same settings and limits, except
    // what makes it another group.
    internal static StressSecondGroupPlan Create(IReadOnlyDictionary<string, string> firstGroup)
    {
        return new StressSecondGroupPlan(
            Id,
            LogName,
            Url,
            new Dictionary<string, string>(firstGroup, StringComparer.Ordinal)
            {
                ["ASPNETCORE_URLS"] = Url,
                ["ConnectionStrings__Postgres"] = PostgresConnection,
                ["Directory__ShardGroupId"] = Id,
                ["Directory__Secret"] = Secret
            },
            GroupComposeFile,
            PostgresServiceName);
    }

    internal static void AddToDirectory(Dictionary<string, string> environment)
    {
        environment[DirectorySecretSetting] = Secret;
        environment[$"ShardGroups__{Id}__ServiceAddresses"] = Url;
        environment[$"ShardGroups__{Id}__PublicAddress"] = Url;
    }

    internal static IReadOnlyList<string> GeneratorArguments =>
    [
        "--second-group-url", Url,
        "--confirm-disposable-second-group-database", Database
    ];
}

// Where the generator finds the second group. Its database has the same guards as the first one's.
public sealed record StressSecondGroupOptions(Uri GameServiceUrl, string PostgresConnectionString, string ConfirmedDisposableDatabase);
