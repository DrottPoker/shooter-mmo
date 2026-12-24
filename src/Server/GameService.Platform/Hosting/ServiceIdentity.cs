namespace Mmorpg.GameService.Platform.Hosting;

// Which service a process is. Name is what texts, health answers, and logs say. ProcessName is the
// assembly, and the name that PostgreSQL sees the connections under. ProjectPath is the project in a
// checkout. ContractVersion is the version of the calls that every process of one release shares.
// There is no default: whoever builds the options of a service names it.
public sealed record ServiceIdentity(string Name, string ProcessName, string ProjectPath, int ContractVersion)
{
    // The connection string of the service's database: ConnectionStrings:<name>.
    public string ConnectionStringName { get; init; } = "Postgres";

    public string ConnectionStringKey => $"ConnectionStrings:{ConnectionStringName}";
}
