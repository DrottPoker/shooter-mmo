using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Server.Common.Tests;

public sealed class ConnectionStringTests
{
    [Fact]
    public void PostgresParserReadsHostAliasAndPort()
    {
        var endpoint = PostgresConnectionString.ParseEndpoint("Server=db.internal;Port=5544;Database=game");

        Assert.Equal("db.internal", endpoint.Host);
        Assert.Equal(5544, endpoint.Port);
    }

    [Fact]
    public void PostgresParserUsesDefaultsForMissingConfiguration()
    {
        var endpoint = PostgresConnectionString.ParseEndpoint(null);

        Assert.Equal("localhost", endpoint.Host);
        Assert.Equal(5432, endpoint.Port);
    }

    [Fact]
    public void RedisParserReadsTheFirstEndpoint()
    {
        var endpoint = RedisConnectionString.ParseEndpoint("cache.internal:6380,ssl=true");

        Assert.Equal("cache.internal", endpoint.Host);
        Assert.Equal(6380, endpoint.Port);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost")]
    [InlineData("localhost:not-a-port")]
    [InlineData("localhost:70000")]
    public void RequiredRedisParserRejectsInvalidConfiguration(string? value)
    {
        Assert.Throws<InvalidOperationException>(() => RedisConnectionString.ParseRequiredEndpoint(value));
    }

    [Fact]
    public void RedisCredentialsComeFromTheOptionsOfTheConnectionString()
    {
        Assert.Equal(
            new RedisCredentials("game", "secret=with=equals"),
            RedisConnectionString.ParseCredentials("redis:6379, User=game ,PASSWORD=secret=with=equals,ssl=false"));
        Assert.Equal(new RedisCredentials(null, null), RedisConnectionString.ParseCredentials("127.0.0.1:6379"));
        Assert.Equal(new RedisCredentials(null, null), RedisConnectionString.ParseCredentials("127.0.0.1:6379,password="));
    }
}
