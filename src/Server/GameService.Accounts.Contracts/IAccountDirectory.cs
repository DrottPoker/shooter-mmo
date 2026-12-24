namespace Mmorpg.GameService.Accounts.Contracts;

// A login that plays in the group right now, and the revision of the block filter that the group
// already holds for its account.
public sealed record PlayingLogin(Guid AccountId, Guid? AccountSessionId, long KnownBlockRevision);

// What the directory says about a login that plays. EndReason is an AccountSessionRevocationReason
// when the login ended, and null while it is active or when the session names no login. The facts
// leave BlockedAccounts out unless the filter is newer than the one that the group holds.
public sealed record PlayingLoginAnswer(Guid AccountId, Guid? AccountSessionId, string? EndReason, AccountFacts Facts);

// A character that the group had before the directory kept an entry for it.
public sealed record RegisteredCharacter(
    Guid Id,
    Guid AccountId,
    string Name,
    string NormalizedName,
    DateTime CreatedAt,
    DateTime? DeletedAt);

// What a group asks the directory, each question in a transaction of the directory's own. The
// caller holds no lock and no connection while it asks. Every method may be repeated. A group hears
// only of its own accounts, those with a character that lives in it or with an open play there, and
// what it says about any other changes nothing. Exactly one implementation is registered.
public interface IAccountDirectory
{
    // The facts of the group's accounts, in no order.
    Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);

    // The usernames of the group's accounts.
    Task<IReadOnlyDictionary<Guid, string>> ReadUsernamesAsync(
        string groupId,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);

    // Counts the play of the given logins as their activity, so no login ends by the clock while
    // its character is in the World, and answers which of them ended otherwise and the facts of
    // their accounts. The report is what holds a login past its end: it says that it plays now.
    // An end moves only when that makes a difference of more than an hour, so a repeated report
    // writes nothing. Never waits for a login or a logout under way.
    Task<IReadOnlyList<PlayingLoginAnswer>> ReportPlayingLoginsAsync(
        string groupId,
        IReadOnlyCollection<PlayingLogin> logins,
        CancellationToken cancellationToken);

    // Keeps an entry for each character from before the directory that has none, with this group as
    // its home. An entry that exists stays as it is. Only the first group has such characters.
    Task RegisterCharactersAsync(
        string groupId,
        IReadOnlyCollection<RegisteredCharacter> characters,
        CancellationToken cancellationToken);

    // The looks of the characters that no group has had yet, each different look once. Their packages
    // wait in the directory, so no group finds them among its own.
    Task<IReadOnlyList<CharacterLook>> ReadLooksWithoutHomeAsync(CancellationToken cancellationToken);

    // Keeps the previews for character select, which shows them when the group does not answer. One
    // that is older than the preview that the directory has changes nothing, nor does one from a
    // home that the character does not have now.
    Task ReportPreviewsAsync(
        string groupId,
        IReadOnlyCollection<CharacterPreview> previews,
        CancellationToken cancellationToken);
}
