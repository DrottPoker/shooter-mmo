using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.Tests;

// The rule of ShardGroupAddress in the Unity client, which the tools that log in follow.
public sealed class ShardGroupAddressTests
{
    [Theory]
    [InlineData("https://localhost:8443", "/groups/group-1", "https://localhost:8443/groups/group-1/api/content")]
    [InlineData("https://play.example/base/", "/groups/group-1/", "https://play.example/base/groups/group-1/api/content")]
    [InlineData("http://localhost:5000", "http://localhost:5020", "http://localhost:5020/api/content")]
    [InlineData("http://localhost:5000", " http://localhost:5020/ ", "http://localhost:5020/api/content")]
    [InlineData("http://localhost:5000", null, "http://localhost:5000/api/content")]
    [InlineData("http://localhost:5000", "", "http://localhost:5000/api/content")]
    [InlineData("http://localhost:5000", "//elsewhere.example", "http://localhost:5000/api/content")]
    [InlineData("http://localhost:5000", "ftp://elsewhere.example", "http://localhost:5000/api/content")]
    public void AGroupIsReachedWhereTheShardListSays(string configured, string? named, string expected)
    {
        var address = ShardGroupAddress.Of(new Uri(configured), named);

        Assert.Equal(new Uri(expected), ShardGroupAddress.At(address, "/api/content"));
    }
}
