using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.GameService.Platform.Database;

// A database that records migrations, and none of this service's own: the connection string names
// the database of another service. A newer release of this service would have recorded its own too.
public sealed class DatabaseOfAnotherServiceException(ServiceIdentity service)
    : InvalidOperationException(
        $"The database in {service.ConnectionStringKey} belongs to another service: it records migrations, and {service.Name} "
        + $"has none of them. {service.Name} changes nothing there. Correct {service.ConnectionStringKey}.");
