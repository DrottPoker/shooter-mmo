namespace Mmorpg.Server.Common.Networking;

// Whether a call that was cut off after it was sent may be sent once more to another process of
// the same service, and what makes that safe. The first process may have done the work and lost
// only its answer, so every call states its rule, and one that states none is never repeated.
//
// A call that is not Read needs a body. .NET itself sends a request without one again, to the same
// process and without telling, when a connection that it had used before closes with no answer.
public enum RepeatRule
{
    // The work happens at most once and a second call is refused, such as consuming a ticket.
    Never = 0,

    // Reads only.
    Read,

    // Carries an operation id, and the service answers a second call with the first one's result.
    OperationId,

    // Sets what the call names, or is fenced by a runtime, sequence, or revision, so a second call
    // finds the work done and changes nothing.
    Idempotent
}

public static class RepeatRules
{
    private static readonly HttpRequestOptionsKey<RepeatRule> Key = new("Mmorpg.RepeatRule");
    private static readonly HttpRequestOptionsKey<bool> RepeatedKey = new("Mmorpg.Repeated");

    public static void SetRepeatRule(this HttpRequestMessage request, RepeatRule rule)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Options.Set(Key, rule);
    }

    public static RepeatRule GetRepeatRule(this HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Options.TryGetValue(Key, out var rule) ? rule : RepeatRule.Never;
    }

    // Whether the call was cut off after it was sent and went to another process, so the answer is
    // that of the second one and the first one may still be doing the work.
    public static bool WasRepeated(this HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Options.TryGetValue(RepeatedKey, out var repeated) && repeated;
    }

    internal static void MarkRepeated(this HttpRequestMessage request)
    {
        request.Options.Set(RepeatedKey, true);
    }
}
