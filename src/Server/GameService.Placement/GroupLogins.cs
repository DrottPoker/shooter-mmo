using Dapper;
using Microsoft.Extensions.Caching.Memory;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Security;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Whose login the token of a client's request is, as docs/GAME_SERVICE_MODULES.md describes under
// The Login Of A Request To A Group. The directory knows. A read may use an answer that is a few
// seconds old, and one of a player in the World needs no directory at all. A request that changes
// something always asks.
internal sealed class GroupLogins(NpgsqlDataSource dataSource, IAccountLogins directory, RecentLogins recent)
{
    public async Task<LoginAnswer> CheckAsync(string token, bool isRead, CancellationToken cancellationToken)
    {
        var tokenHash = TokenGenerator.HashToken(token);
        if (isRead
            && (recent.Find(tokenHash) ?? await FindInWorldAsync(tokenHash, cancellationToken)) is { } known)
        {
            return new LoginAnswer(known);
        }

        var askedAt = recent.Now;
        var answer = await directory.CheckAsync(tokenHash, cancellationToken);
        if (answer.Login is { } login)
        {
            recent.Keep(tokenHash, login, askedAt);
        }
        else
        {
            recent.Forget(tokenHash);
        }

        return answer;
    }

    // The login whose character is in the World now, unless the group heard that it ended. The
    // session names the login that plays, and the play the one that joined last.
    private async Task<ActiveLogin?> FindInWorldAsync(string tokenHash, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<ActiveLogin>(new CommandDefinition(
            $"""
            select play.account_id as "AccountId", play.account_session_id as "AccountSessionId"
            from simulation_plays play
            join character_simulation_sessions simulation_session
              on simulation_session.account_id = play.account_id
             and simulation_session.play_id = play.id
             and simulation_session.account_session_id = play.account_session_id
             and simulation_session.account_session_ended_at is null
            where play.login_token_hash = @TokenHash
              and play.ended_at is null
              and {SimulationSessionLeaseSql.IsLive("simulation_session")}
              and not exists (
                  select 1 from simulation_ended_logins ended
                  where ended.account_session_id = play.account_session_id);
            """,
            new { TokenHash = tokenHash },
            cancellationToken: cancellationToken));
    }
}

// The logins that the directory answered for a moment ago, in this process.
internal sealed class RecentLogins(TimeProvider clock) : IDisposable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(10);

    // Beyond this many the group asks the directory instead of remembering more.
    public const int MaximumLogins = 20_000;

    private readonly MemoryCache logins = new(new MemoryCacheOptions { SizeLimit = MaximumLogins });

    public long Now => clock.GetTimestamp();

    public ActiveLogin? Find(string tokenHash)
    {
        return logins.TryGetValue(tokenHash, out Answer? answer) && clock.GetElapsedTime(answer!.AskedAt) < Lifetime
            ? answer.Login
            : null;
    }

    // The age counts from the question, so a slow answer is not used for longer.
    public void Keep(string tokenHash, ActiveLogin login, long askedAt)
    {
        logins.Set(tokenHash, new Answer(login, askedAt), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = Lifetime
        });
    }

    public void Forget(string tokenHash)
    {
        logins.Remove(tokenHash);
    }

    public void Dispose()
    {
        logins.Dispose();
    }

    private sealed record Answer(ActiveLogin Login, long AskedAt);
}
