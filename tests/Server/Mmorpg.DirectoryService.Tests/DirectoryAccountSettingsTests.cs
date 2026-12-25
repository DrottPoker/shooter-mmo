using Microsoft.Extensions.Configuration;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Testing;

namespace Mmorpg.DirectoryService.Tests;

// The settings of accounts, logins and Redis, which came from GameService with their keys.
public sealed class DirectoryAccountSettingsTests
{
    [Fact]
    public void RedisAccelerationDefaultsAreSafeAndBounded()
    {
        var options = RedisAccelerationOptions.FromConfiguration(new ConfigurationBuilder().Build());

        Assert.True(options.Enabled);
        Assert.True(options.SessionCacheEnabled);
        Assert.Equal(TimeSpan.FromSeconds(60), options.SessionCacheTtl);
        Assert.Equal(TimeSpan.FromSeconds(2), options.SessionRevocationDeadline);
        Assert.True(options.SessionRevocationTombstoneLifetime >= options.SessionCacheTtl);
    }

    // The Redis client has its own command timeout, apart from the readiness probe's.
    [Fact]
    public void TheShippedSettingsAreRead()
    {
        var accounts = DirectoryTestService.Load(DirectoryTestService.Settings()).Accounts;

        Assert.Equal(TimeSpan.FromDays(14), accounts.SessionIdleLifetime);
        Assert.Equal(TimeSpan.FromDays(90), accounts.SessionMaximumLifetime);
        Assert.Equal(5, accounts.MaxCharactersPerAccount);
        Assert.Equal(TimeSpan.FromSeconds(2), accounts.Redis.CommandTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), accounts.PasswordHashing.MaxWait);
    }

    [Theory]
    [InlineData("Auth:SessionIdleLifetimeDays", "0", "from 1 to 365")]
    [InlineData("Auth:SessionIdleLifetimeDays", "366", "from 1 to 365")]
    [InlineData("Auth:SessionMaximumLifetimeDays", "3651", "from 1 to 3650")]
    [InlineData("Auth:SessionMaximumLifetimeDays", "13", "Auth:SessionMaximumLifetimeDays must be at least Auth:SessionIdleLifetimeDays")]
    [InlineData("Auth:SessionLifetimeHours", "24", "Auth:SessionLifetimeHours was removed")]
    [InlineData("Auth:PasswordHashing:MaxWaitSeconds", "11", "Auth:PasswordHashing:MaxWaitSeconds must be an integer from 1 to 10")]
    [InlineData("RateLimiting:Authentication:WindowSeconds", "0", "from 1 to 3600")]
    [InlineData("RateLimiting:Authentication:PermitLimit", "1001", "from 1 to 1000")]
    [InlineData("Redis:CommandTimeoutMilliseconds", "50", "Redis:CommandTimeoutMilliseconds must be an integer from 100 to 60000")]
    [InlineData("RedisAcceleration:SessionRevocationTombstoneSeconds", "30", "at least SessionCacheTtlSeconds")]
    [InlineData("RedisAcceleration:SessionRevocationDeadlineMilliseconds", "50", "SessionRevocationDeadlineMilliseconds must be between 100 and 30000")]
    [InlineData("ConnectionStrings:Redis", "redis:6379", "ConnectionStrings:Redis has no password or a placeholder one")]
    [InlineData("ConnectionStrings:Redis", "redis:6379,password=replace-with-redis-password", "ConnectionStrings:Redis has no password or a placeholder one")]
    public void ASettingOutsideItsLimitsStopsTheStart(string key, string value, string expected)
    {
        var settings = DirectoryTestService.Settings();
        settings[key] = value;

        var refusal = Assert.Throws<InvalidOperationException>(() => DirectoryTestService.Load(settings));

        Assert.Contains(expected, refusal.Message, StringComparison.OrdinalIgnoreCase);
    }
}
