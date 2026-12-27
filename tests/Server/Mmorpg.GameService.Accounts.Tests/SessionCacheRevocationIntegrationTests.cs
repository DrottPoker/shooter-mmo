using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Accounts.Tests;

public sealed class SessionCacheRevocationIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task FailedCacheInvalidationDoesNotCommitDurableRevocation()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var service = ActivatorUtilities.CreateInstance<SessionService>(
            context.Services,
            new RejectingSessionCache());

        var result = await service.RevokeAsync(
            player.Registration.AccountId,
            player.Registration.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(503, result.StatusCode);
        var stillAuthenticated = await context.SessionService.AuthenticateTokenAsync(
            player.Registration.SessionToken,
            CancellationToken.None);
        Assert.NotNull(stillAuthenticated);
    }

    // An open play may hold such a login. The next request with it would then extend it, and the cache
    // could keep it after its end.
    [PostgresIntegrationFact]
    public async Task ALoginPastItsEndLeavesTheCacheToo()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var login = (await context.RegisterPlayerAsync()).Registration;
        await context.ExecuteAsync(
            """
            update account_sessions
            set created_at = now() - interval '2 days', expires_at = now() - interval '1 minute';
            """);
        var service = ActivatorUtilities.CreateInstance<SessionService>(
            context.Services,
            new RejectingSessionCache());

        var logout = await service.RevokeAsync(
            login.AccountId,
            login.SessionId,
            AccountSessionRevocationReason.Logout,
            CancellationToken.None);
        Assert.Equal(503, logout.StatusCode);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Assert.ThrowsAsync<SessionCacheInvalidationUnavailableException>(() => service.ReplaceSessionAsync(
            connection, transaction, login.AccountId, CancellationToken.None));
    }

    private sealed class RejectingSessionCache : IAccountSessionCache
    {
        public ValueTask<AccountSessionCacheLookup> GetAsync(
            string tokenHash,
            CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new AccountSessionCacheLookup(
                AccountSessionCacheLookupStatus.Miss));
        }

        public ValueTask TryStoreAsync(
            string tokenHash,
            AccountSessionCacheEntry entry,
            CancellationToken cancellationToken)
        {
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> PrepareRevocationsAsync(
            IReadOnlyCollection<AccountSessionCacheRevocation> revocations,
            CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(false);
        }
    }
}
