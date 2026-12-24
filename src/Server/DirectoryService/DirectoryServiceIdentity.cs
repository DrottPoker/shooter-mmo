using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.DirectoryService;

internal static class DirectoryServiceIdentity
{
    public static ServiceIdentity Value { get; } = new(
        "DirectoryService",
        "Mmorpg.DirectoryService",
        "src/Server/DirectoryService",
        ServiceCalls.Version)
    {
        // Both services can read one .env, so the directory's database has a setting of its own.
        ConnectionStringName = "Directory"
    };
}
