using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.DirectoryService;

internal static class DirectoryServiceIdentity
{
    public static ServiceIdentity Value { get; } = new(
        "DirectoryService",
        "Mmorpg.DirectoryService",
        "src/Server/DirectoryService",
        ServiceCalls.Version);
}
