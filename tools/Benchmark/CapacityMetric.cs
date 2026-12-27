namespace Mmorpg.Tools.Benchmark;

// The parts of the servers that are measured alone.
internal static class CapacityPart
{
    internal const string Worker = "worker";
    internal const string Group = "group";
    internal const string GroupWithDeletes = "group-with-deletes";
    internal const string DirectoryLogins = "directory-logins";
    internal const string DirectoryVisits = "directory-visits";
    internal const string DirectoryWithHistory = "directory-with-history";
    internal const string DirectoryWhole = "directory-whole";
    internal const string DirectoryReturn = "directory-return";
    internal const string Social = "social";
    internal const string SocialMail = "social-mail";
    internal const string SocialPresence = "social-presence";
    internal const string ProxySocial = "proxy-social";
    internal const string ProxyRequests = "proxy-requests";

    // Whether the part runs what is below src/Server or src/Shared under this name. SocialService runs only in
    // its own parts, and a real SimulationWorker only in its own: the other parts have synthetic Shards. Of the
    // realtime protocol GameService uses only the version, the keys and the join proof.
    internal static bool Runs(string part, string name) => name switch
    {
        "SocialService" => RunsSocialService(part),
        "SimulationWorker" or "GameProtocol" or "GameSimulation" => part == Worker,
        _ => true
    };

    internal static bool RunsSocialService(string part) => part is Social or SocialMail or SocialPresence or ProxySocial;
}

// The names of the values of a run. Processors, megabytes, or amounts per second unless the name says more.
internal static class CapacityMetric
{
    // How the usage file names what it counts.
    internal const string Worker = "Mmorpg.SimulationWorker";
    internal const string GameService = "Mmorpg.GameService";
    internal const string DirectoryService = "Mmorpg.DirectoryService";
    internal const string Postgres = "postgres-1";
    internal const string Redis = "redis-1";
    internal const string SocialService = "Mmorpg.SocialService";

    internal const string WorkerProcessors = "workerProcessors";
    internal const string WorkerMegabytes = "workerMegabytes";
    internal const string LoopBusyPercent = "loopBusyPercent";
    internal const string BitsOut = "bitsOut";
    internal const string BitsIn = "bitsIn";
    internal const string DatagramsOut = "datagramsOut";

    // Of the service that the part is about: GameService in a group, DirectoryService, SocialService or the proxy.
    internal const string ServiceProcessors = "serviceProcessors";
    internal const string ServiceMegabytes = "serviceMegabytes";
    internal const string DirectoryProcessors = "directoryProcessors";
    internal const string DatabaseProcessors = "databaseProcessors";
    internal const string DatabaseMegabytes = "databaseMegabytes";
    internal const string RedisProcessors = "redisProcessors";
    internal const string RedisMegabytes = "redisMegabytes";
    internal const string WalBytes = "walBytes";
    internal const string Transactions = "transactions";
    internal const string HistoryBytesPerPlayerHour = "historyBytesPerPlayerHour";

    // The stored results of item operations, which are not in HistoryBytesPerPlayerHour. The runs from
    // before they were cleared early do not have it and count them as history.
    internal const string ItemResultBytesPerPlayerHour = "itemResultBytesPerPlayerHour";
    internal const string KeptBytesPerPlayerHour = "keptBytesPerPlayerHour";
    internal const string JoinServiceSeconds = "joinServiceSeconds";
    internal const string JoinDatabaseSeconds = "joinDatabaseSeconds";
    internal const string JoinWalBytes = "joinWalBytes";
    internal const string JoinHistoryBytes = "joinHistoryBytes";
    internal const string P95Ms = "p95Ms";
    internal const string P99Ms = "p99Ms";

    // Of a phase of DirectoryService or SocialService, a second: the logins or joins that it is about,
    // the HTTP requests of players, and the socket messages that reached them.
    internal const string PerSecond = "perSecond";
    internal const string Requests = "requests";
    internal const string Messages = "messages";
    internal const string BytesSent = "bytesSent";
    internal const string SessionRowBytes = "sessionRowBytes";
    internal const string PlayRowBytes = "playRowBytes";
}
