namespace Mmorpg.GameService.Accounts.Contracts;

// A login that nobody can use any more. The reason is an AccountSessionRevocationReason.
public sealed record EndedLogin(Guid AccountSessionId, string Reason);

// Tells a Shard Group that something changed for an account that plays there: a login that ended,
// or, without one, a mute or a block filter. The facts are those of the account when the note was
// read, with their revision, so a note that comes late or twice changes nothing.
public sealed record AccountNote(Guid Id, AccountFacts Facts, EndedLogin? EndedLogin);
