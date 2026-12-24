using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.GameService.Platform.Tests;

// A service that is not GameService, so a text of Platform that names one of its own fails here.
internal static class TestService
{
    public static ServiceIdentity Identity { get; } = new(
        "TestService",
        "Mmorpg.TestService",
        "src/Server/TestService",
        ContractVersion: 7);
}
