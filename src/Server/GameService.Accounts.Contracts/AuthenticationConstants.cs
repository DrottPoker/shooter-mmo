namespace Mmorpg.GameService.Accounts.Contracts;

public static class AuthenticationConstants
{
    public const string AccountSessionScheme = "AccountSession";
    public const string GroupAccountSessionScheme = "GroupAccountSession";
    public const string SimulationWorkerScheme = "SimulationWorker";
    // The login of a request to the directory, which knows it, and of one to a Shard Group, which
    // checks it with the directory.
    public const string AccountSessionPolicy = "AccountSession";
    public const string GroupAccountSessionPolicy = "GroupAccountSession";
    public const string SimulationWorkerPolicy = "SimulationWorker";
    public const string AccountIdClaim = "account_id";
    public const string SessionIdClaim = "session_id";
    public const string SimulationWorkerIdClaim = "simulation_worker_id";
    public const string SimulationWorkerIdHeader = "X-Simulation-Worker-ID";
    public const string SimulationWorkerSecretHeader = "X-Simulation-Worker-Secret";
}
