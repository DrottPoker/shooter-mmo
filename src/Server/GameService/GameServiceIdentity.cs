using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Contracts;

namespace Mmorpg.GameService;

internal static class GameServiceIdentity
{
    public static ServiceIdentity Value { get; } = new(
        "GameService",
        "Mmorpg.GameService",
        "src/Server/GameService",
        ServiceContract.Version);
}
