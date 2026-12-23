using Dapper;

namespace Mmorpg.GameService.Accounts;

// The sliding end of an account session: the earlier of the last activity plus the idle lifetime
// and the login plus the maximum lifetime. Activity moves it forward at most once an hour, and
// only while the session is active, so an extension never revives an ended session, which
// retention may already have deleted. A session is active while nobody revoked it and its end has
// not passed or a character of it is in the World, which only the group knows.
internal static class AccountSessionActivity
{
    // Activity writes the end only when it moves by more than this, so a busy session costs at
    // most one write an hour.
    public static readonly TimeSpan ExtensionStep = TimeSpan.FromHours(1);

    // The end that activity now gives the account session row of the alias.
    public static string EndSql(string sessionAlias)
    {
        return $"""
            least(
                now() + make_interval(secs => @SessionIdleLifetimeSeconds),
                {sessionAlias}.created_at + make_interval(secs => @SessionMaximumLifetimeSeconds))
            """;
    }

    // The condition, in the statement that writes, under which the activity of a session that its
    // caller found active moves its end: nobody revoked it and the end moves by more than an hour.
    // A session that this statement waited for is checked again in its newest version.
    public static string ExtendsSql(string sessionAlias)
    {
        return $"""
            {sessionAlias}.revoked_at is null
              and {EndSql(sessionAlias)} > {sessionAlias}.expires_at + make_interval(secs => @SessionExtensionStepSeconds)
            """;
    }

    // The parameters of EndSql and ExtendsSql, beside the statement's own values.
    public static DynamicParameters EndParameters(AccountsModuleOptions options, object values)
    {
        ArgumentNullException.ThrowIfNull(options);
        var parameters = new DynamicParameters(values);
        parameters.Add("SessionIdleLifetimeSeconds", options.SessionIdleLifetime.TotalSeconds);
        parameters.Add("SessionMaximumLifetimeSeconds", options.SessionMaximumLifetime.TotalSeconds);
        parameters.Add("SessionExtensionStepSeconds", ExtensionStep.TotalSeconds);
        return parameters;
    }
}
