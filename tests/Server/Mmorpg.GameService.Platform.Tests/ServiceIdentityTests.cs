using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.GameService.Platform.Tests;

// What Platform says and calls itself in a service that is not GameService.
public sealed class ServiceIdentityTests
{
    private static readonly ServiceIdentity Other = TestService.Identity with { ProcessName = "Mmorpg.OtherService" };

    [Fact]
    public void ARefusedCommandLineShowsTheUsageOfTheService()
    {
        var exception = Assert.Throws<ServiceDatabaseCommandLineException>(
            () => ServiceDatabaseCommandLine.Parse(TestService.Identity, ["migrate", "--unknown"]));

        Assert.Contains("Usage: Mmorpg.TestService migrate", exception.Message);
        Assert.DoesNotContain("GameService", exception.Message);
    }

    [Fact]
    public void TheMigrateAdviceNamesTheCommandAndTheProjectOfTheService()
    {
        var advice = ServiceDatabaseCommandLine.MigrateAdvice(TestService.Identity);

        Assert.Contains("`Mmorpg.TestService migrate`", advice);
        Assert.Contains("`dotnet run --project src/Server/TestService -- migrate`", advice);
        Assert.DoesNotContain("GameService", advice);
    }

    [Fact]
    public void AProcessSeesOnlyTheProcessesOfItsOwnService()
    {
        var own = ServicePeers.CreateApplicationName(TestService.Identity);
        var other = ServicePeers.CreateApplicationName(Other);

        Assert.StartsWith("Mmorpg.TestService/7/", own);
        Assert.Equal(7, ServicePeers.Parse(TestService.Identity, own)?.ContractVersion);
        Assert.Null(ServicePeers.Parse(TestService.Identity, other));
    }

    [Fact]
    public void AMigrationHistoryThatLostAShippedMigrationIsRefusedInTheNameOfTheService()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => ServiceSchema.Create(TestService.Identity, ["202601010000_first"], [], []));

        Assert.Contains("TestService migration history is invalid:", exception.Message);
        Assert.Contains("202601010000_first", exception.Message);
    }
}
