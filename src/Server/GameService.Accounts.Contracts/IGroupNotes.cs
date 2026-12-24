namespace Mmorpg.GameService.Accounts.Contracts;

// What a group does with the notes that the directory sends it.
public interface IGroupNotes
{
    // Stores what the notes of one account say, all of them in one transaction of the group's own.
    // Returning is the confirmation: the group has them, whatever happens to the answer. May be
    // repeated, and the notes may come in any order.
    Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken);

    // For the opening check: the facts of every account that the group knows, by id.
    Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        Guid afterAccountId,
        int maximum,
        CancellationToken cancellationToken);
}
