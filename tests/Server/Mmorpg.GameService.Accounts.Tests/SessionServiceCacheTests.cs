using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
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
        var service = new SessionService(
            dataSource,
            new AccountsModuleOptions(
                TimeSpan.FromDays(14),
                TimeSpan.FromDays(90),
                5,
                TimeSpan.FromSeconds(60),
                5),
            new AccountNotes(
                dataSource,
                new ShardGroups([new ShardGroup(ShardGroups.First, new UnusedGroupNotes())]),
                NullLogger<AccountNotes>.Instance),
            new UnusedGroupPlaces(),
            cache);

        var result = await service.ResolveTokenAsync(
            "valid-looking-session-token",
            CancellationToken.None);

        Assert.NotNull(result.Account);
        Assert.Equal(accountId, result.Account.AccountId);
        Assert.Equal(sessionId, result.Account.SessionId);
        Assert.Equal(1, cache.Reads);
    }

    // Resolving a token never changes sessions, so no group hears of anything.
    private sealed class UnusedGroupNotes : IGroupNotes
    {
        public Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Token resolution must not end sessions.");
        }
    }

    // A cache hit asks the group nothing.
    private sealed class UnusedGroupPlaces : IGroupPlaces
    {
        public Task<IReadOnlyList<CharacterPlace>> ReadPlacesAsync(
            IReadOnlyCollection<Guid> accountSessionIds,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("A cache hit never asks whether a session is held.");
        }

        public Task<IReadOnlySet<Guid>> FindNamedLoginsAsync(
            IReadOnlyCollection<Guid> accountSessionIds,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Token resolution never asks for references.");
        }

        public Task<IReadOnlyList<string>> ReadOnlineShardIdsAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Token resolution never asks for Shards.");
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
