using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Redis;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Tests;

public sealed class SessionServiceCacheTests
{
    [Fact]
    public async Task ResolveTokenUsesCacheWithoutOpeningPostgresConnection()
    {
        var accountId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var cache = new HitSessionCache(new AccountSessionCacheEntry(
            accountId,
            "cached_player",
            sessionId,
            DateTime.UtcNow.AddMinutes(5)));
        await using var dataSource = NpgsqlDataSource.Create(
            "Host=127.0.0.1;Port=1;Database=unreachable;Username=test;Password=test;Timeout=1");
        var group = new ShardGroup(
            ShardGroups.First,
            Unasked<IGroupNotes>(),
            Unasked<IGroupPlays>(),
            Unasked<IGroupCharacters>(),
            Unasked<IGroupMoves>(),
            Unasked<IGroupItems>(),
            Unasked<IGroupShards>());
        var service = new SessionService(
            dataSource,
            new AccountsModuleOptions(
                TimeSpan.FromDays(14),
                TimeSpan.FromDays(90),
                5,
                TimeSpan.FromSeconds(60),
                5,
                new RedisOptions("127.0.0.1:1", TimeSpan.FromSeconds(2))),
            new AccountNotes(
                dataSource,
                new ShardGroups([group]),
                NullLogger<AccountNotes>.Instance),
            cache);

        var result = await service.ResolveTokenAsync(
            "valid-looking-session-token",
            CancellationToken.None);

        Assert.NotNull(result.Account);
        Assert.Equal(accountId, result.Account.AccountId);
        Assert.Equal(sessionId, result.Account.SessionId);
        Assert.Equal(1, cache.Reads);
    }

    // Resolving a token never changes sessions or plays, so no group hears of anything.
    private static T Unasked<T>()
        where T : class
    {
        return DispatchProxy.Create<T, UnaskedGroup>();
    }

    private class UnaskedGroup : DispatchProxy
    {
        protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            throw new InvalidOperationException("Token resolution must not ask a group.");
        }
    }

    private sealed class HitSessionCache(AccountSessionCacheEntry entry) : IAccountSessionCache
    {
        public int Reads { get; private set; }

        public ValueTask<AccountSessionCacheLookup> GetAsync(
            string tokenHash,
            CancellationToken cancellationToken)
        {
            Reads++;
            return ValueTask.FromResult(new AccountSessionCacheLookup(
                AccountSessionCacheLookupStatus.Hit,
                entry));
        }

        public ValueTask TryStoreAsync(
            string tokenHash,
            AccountSessionCacheEntry cacheEntry,
            CancellationToken cancellationToken)
        {
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> PrepareRevocationsAsync(
            IReadOnlyCollection<AccountSessionCacheRevocation> revocations,
            CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(true);
        }
    }
}
