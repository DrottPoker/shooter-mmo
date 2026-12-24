using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Contracts;

// A play is one visit of one character to one Shard, from the join until its body leaves the World.
// The directory opens it and names it to the Shard's group with everything that never changes.
public sealed record PlayKey(Guid PlayId, Guid AccountId, Guid CharacterId, string ShardId)
{
    // A join that has not brought its character to the World within this time is over. Every join
    // ticket lasts shorter.
    public const int UnfinishedJoinSeconds = 60;
}

// A play as far as one of its joins. What a group does with it leaves a later join alone.
public sealed record PlayAttempt(PlayKey Play, int Attempt);

public enum PlayState
{
    // The character is in the World, or its body is.
    InWorld,

    // Nothing of the play is left, and nothing can begin with it again. An ended play stays ended.
    Ended,

    // A join that is later than the one asked about can still bring the character to the World.
    OnItsWay
}

// How a play stands in its group: its last order, and for one in the World its login, whether the
// group heard that this login ended, and the name of its Shard.
public sealed record PlayReport(
    PlayKey Play,
    PlayState State,
    int Attempt = 0,
    Guid? AccountSessionId = null,
    string? ShardName = null,
    bool LoginHasEnded = false);

// What the directory asks of a group when a player joins: a ticket for a play that it opened, or
// for one that goes on after a lost connection.
public sealed record JoinOrder(
    PlayKey Play,
    // Counts the orders of the play. A group takes only one that is newer than the last, so an order
    // that comes late or twice changes nothing.
    int Attempt,
    AccountFacts Facts,
    Guid AccountSessionId,
    // The hash of the login's token, so the group knows its player without asking the directory.
    string LoginTokenHash,
    // The login's time ran out, so it counts only while its character is in the World.
    bool LoginPastItsEnd,
    JoinShardRequest Request,
    // The character does not live in the group yet. The group only keeps a place for it, and the
    // same order without this gets the ticket once the character has moved in.
    bool Arriving = false);

public enum JoinOutcome
{
    // Result holds the ticket.
    Issued,

    // The Shard keeps a place for the character that is on its way.
    Reserved,

    // Result says why there is no ticket. The order changed nothing in the group.
    Refused,

    // A newer order of the play came first. The order changed nothing in the group.
    Outdated,

    // The play has ended in the group. The join needs a new one.
    PlayEnded,

    // The account has a character in the World that belongs to the play that Other reports. The
    // order changed nothing in the group.
    OtherPlay
}

public sealed record JoinAnswer(JoinOutcome Outcome, ServiceResult<JoinShardResponse>? Result = null, PlayReport? Other = null)
{
    public static JoinAnswer Issued(JoinShardResponse ticket)
    {
        return new JoinAnswer(JoinOutcome.Issued, ServiceResult<JoinShardResponse>.Ok(ticket));
    }

    public static JoinAnswer Refused(ServiceResult<JoinShardResponse> why)
    {
        return new JoinAnswer(JoinOutcome.Refused, why);
    }

    public static JoinAnswer OtherPlay(PlayReport other)
    {
        return new JoinAnswer(JoinOutcome.OtherPlay, Other: other);
    }
}
