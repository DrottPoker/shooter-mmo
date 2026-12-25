namespace Mmorpg.Tools.StackStressGenerator;

// DirectoryService of a run with a GameService: where it listens, its own database, and the
// settings that make GameService the Shard Group that it knows. It has the local stack's place
// beside GameService, so a client that is started against it finds the game as a player does.
internal static class StressDirectoryServicePlan
{
    public const string LogName = "directory-service";
    public const string GroupId = "group-1";

    // The section of a scenario with settings for it.
    public const string SettingsSection = "directoryServiceSettings";

    public static Dictionary<string, string> CreateEnvironment(int gameServices, bool hasSecondGroup = false)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // As GameService: only Development takes a secret that the repository publishes.
            ["DOTNET_ENVIRONMENT"] = "Development",
            ["ASPNETCORE_URLS"] = StressLoadPlan.FullStackDirectoryServiceUrl,
            ["ConnectionStrings__Directory"] = StressLoadPlan.DirectoryPostgresConnection,
            ["ConnectionStrings__Redis"] = StressLoadPlan.RedisConnection,
            ["Database__RunMigrationsOnStartup"] = "true",
            [$"ServiceAuthentication__ShardGroups__{GroupId}"] = StressLoadPlan.GroupSecret,
            [$"ShardGroups__{GroupId}__ServiceAddresses"] = StressGameServicePlan.Addresses(gameServices),
            [$"ShardGroups__{GroupId}__PublicAddress"] = StressLoadPlan.FullStackGameServiceUrl
        };
        if (hasSecondGroup)
        {
            StressSecondGroupPlan.AddToDirectory(environment);
        }

        return environment;
    }

    // The limits that count per address, for bots that all share one.
    public static void AllowOneAddress(Dictionary<string, string> environment, bool loginBurst)
    {
        // Covers the registration and login of 1,000 bots within one minute, the highest limit that
        // DirectoryService takes. All accounts share this address, so the logins of a burst count per
        // second. Players with addresses of their own would not meet the limit.
        environment["RateLimiting__Authentication__PermitLimit"] = "1000";
        environment["RateLimiting__Authentication__WindowSeconds"] = loginBurst ? "1" : "60";
        // Every bot reads the Shard list from the same address at its admission and at
        // each rejoin, far more than one player's address does.
        environment["RateLimiting__Public__PermitLimit"] = "100000";
        environment["RateLimiting__Public__WindowSeconds"] = "60";
    }

    public static IReadOnlyList<string> GeneratorArguments =>
    [
        "--directory-service-url", StressLoadPlan.FullStackDirectoryServiceUrl,
        "--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase
    ];
}
