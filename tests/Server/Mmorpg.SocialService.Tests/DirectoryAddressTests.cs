using Microsoft.Extensions.Configuration;

namespace Mmorpg.SocialService.Tests;

// Where SocialService finds DirectoryService.
public sealed class DirectoryAddressTests
{
    [Theory]
    [InlineData(null, new[] { "http://localhost:5000/" })]
    [InlineData("http://directory-service:8080", new[] { "http://directory-service:8080/" })]
    [InlineData("http://first:8080;http://second:8080", new[] { "http://first:8080/", "http://second:8080/" })]
    public void TheAddressesComeFromTheSetting(string? value, string[] expected)
    {
        var addresses = DirectoryGateway.ReadAddresses(Settings(("Social:DirectoryServiceBaseUrl", value)));

        Assert.Equal(expected, addresses.Select(address => address.AbsoluteUri));
    }

    [Fact]
    public void AnAddressThatCannotBeReadIsNamed()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => DirectoryGateway.ReadAddresses(Settings(("Social:DirectoryServiceBaseUrl", "directory"))));

        Assert.StartsWith("Social:DirectoryServiceBaseUrl ", error.Message, StringComparison.Ordinal);
    }

    // The default would answer for it, and hide that the address goes nowhere.
    [Fact]
    public void ALeftOverAddressOfGameServiceIsAnErrorThatNamesTheNewSetting()
    {
        var error = Assert.Throws<InvalidOperationException>(() => DirectoryGateway.ReadAddresses(Settings(
            ("Social:GameServiceBaseUrl", "http://game-service:8080"),
            ("Social:DirectoryServiceBaseUrl", "http://directory-service:8080"))));

        Assert.Contains("Social:GameServiceBaseUrl is no longer used", error.Message, StringComparison.Ordinal);
        Assert.Contains("Social:DirectoryServiceBaseUrl", error.Message, StringComparison.Ordinal);
    }

    private static IConfiguration Settings(params (string Key, string? Value)[] settings)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, setting.Value)))
            .Build();
    }
}
