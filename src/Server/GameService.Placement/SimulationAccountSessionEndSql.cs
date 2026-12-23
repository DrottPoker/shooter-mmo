using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;

namespace Mmorpg.GameService.Placement;

// How the account session of a simulation session ended, which the simulation session knows by
// itself: whoever ends the account session marks it with the time and the reason, and a reconnect
// with a new account session clears the mark. A mark without a reason is from GameService before
// the directory, and the session comparison fills the reason in.
internal static class SimulationAccountSessionEndSql
{
    // A SQL expression over the session row with the given alias: null while it carries no mark,
    // otherwise a SimulationAccountSessionEnd value.
    public static string Of(string sessionAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionAlias);
        return $"""
            (case
                when {sessionAlias}.account_session_ended_at is null then null
                when {sessionAlias}.account_session_end_reason
                     = '{AccountSessionRevocationReason.SessionReplaced}' then {(int)SimulationAccountSessionEnd.Replaced}
                else {(int)SimulationAccountSessionEnd.Ended}
            end)
            """;
    }

    // The reason that a session row keeps when it is marked with the given one: the reason of a
    // mark that it already carries, otherwise the new one.
    public static string FirstReason(string reasonExpression)
    {
        return $"""
            case
                when account_session_ended_at is null then {reasonExpression}
                else coalesce(account_session_end_reason, {reasonExpression})
            end
            """;
    }

    public static SimulationAccountSessionEnd From(string endReason)
    {
        return endReason == AccountSessionRevocationReason.SessionReplaced
            ? SimulationAccountSessionEnd.Replaced
            : SimulationAccountSessionEnd.Ended;
    }
}
