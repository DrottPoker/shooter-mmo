using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Server.Common.Tests;

public sealed class ServiceAddressesTests
{
    [Fact]
    public void OneAddressIsTakenAsItIs()
    {
        Assert.True(ServiceAddresses.TryParse("https://game.example/base", out var addresses, out _));

        Assert.Equal([new Uri("https://game.example/base")], addresses);
    }

    [Fact]
    public void SeveralAddressesKeepTheirOrder()
    {
        Assert.True(ServiceAddresses.TryParse(" http://game-service:8080 ; http://game-service-2:8080; ", out var addresses, out _));

        Assert.Equal([new Uri("http://game-service:8080"), new Uri("http://game-service-2:8080")], addresses);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ; ")]
    [InlineData("game-service:8080")]
    [InlineData("/health")]
    [InlineData("ftp://game-service")]
    [InlineData("http://game-service:8080;game-service-2")]
    [InlineData("http://game-service:8080,http://game-service-2:8080")]
    [InlineData("http://game-service:8080;http://game-service-2:8080/base")]
    [InlineData("http://game-service:8080;http://user:secret@game-service-2:8080")]
    [InlineData("http://game-service:8080;http://GAME-SERVICE:8080/")]
    public void AnythingElseIsRefusedWithAReason(string value)
    {
        Assert.False(ServiceAddresses.TryParse(value, out var addresses, out var problem));

        Assert.Null(addresses);
        Assert.StartsWith("must ", problem, StringComparison.Ordinal);
    }
}
