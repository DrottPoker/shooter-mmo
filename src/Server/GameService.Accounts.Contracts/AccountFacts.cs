namespace Mmorpg.GameService.Accounts.Contracts;

// What a group must know about an account that plays there. The directory owns every one of these
// facts and the group keeps a copy, which a join and every later change renew. BlockedAccounts is
// null and BlockRevision 0 while the account has no block filter. Revision grows with every change
// of the facts, so an answer or a note that comes late never takes a copy back.
public sealed record AccountFacts(
    Guid AccountId,
    DateTime CreatedAt,
    DateTime? ChatMutedUntil,
    string? ChatMuteReason,
    long BlockRevision,
    Guid[]? BlockedAccounts,
    long Revision);
