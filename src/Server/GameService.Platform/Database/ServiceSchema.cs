using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Modules;

namespace Mmorpg.GameService.Platform.Database;

// The complete migration list of a service: the host's migrations and every module's own, merged
// by ordinal id. That reproduces the original application order exactly.
public sealed class ServiceSchema
{
    private ServiceSchema(IReadOnlyList<DatabaseMigration> migrations)
    {
        Migrations = migrations;
    }

    public IReadOnlyList<DatabaseMigration> Migrations { get; }

    // The frozen history is the id of every migration that the service has shipped, in application
    // order. A list that does not start with it is refused.
    public static ServiceSchema Create(
        ServiceIdentity service,
        IReadOnlyList<string> frozenHistory,
        IEnumerable<DatabaseMigration> hostMigrations,
        IEnumerable<IGameServiceModule> modules)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(frozenHistory);
        ArgumentNullException.ThrowIfNull(hostMigrations);
        ArgumentNullException.ThrowIfNull(modules);

        var migrations = hostMigrations
            .Concat(modules.SelectMany(module => module.Migrations))
            .OrderBy(migration => migration.Id, StringComparer.Ordinal)
            .ToArray();
        Validate(service, frozenHistory, migrations);
        return new ServiceSchema(migrations);
    }

    private static void Validate(
        ServiceIdentity service,
        IReadOnlyList<string> frozenHistory,
        IReadOnlyList<DatabaseMigration> migrations)
    {
        var errors = migrations
            .GroupBy(migration => migration.Id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"- Migration id {group.Key} is defined more than once.")
            .ToList();

        // A sorted list that starts with the frozen history also places every newer id
        // after the last shipped migration.
        for (var index = 0; index < frozenHistory.Count; index++)
        {
            if (index >= migrations.Count
                || !string.Equals(migrations[index].Id, frozenHistory[index], StringComparison.Ordinal))
            {
                errors.Add(
                    $"- Migration {index + 1} must be {frozenHistory[index]}, the shipped history cannot change.");
                break;
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"{service.Name} migration history is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, errors));
        }
    }
}
