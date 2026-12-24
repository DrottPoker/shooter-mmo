namespace Mmorpg.GameService.Accounts.Contracts;

// Where a group asks for the notes that it has not confirmed, so none is lost with a process that
// stopped between a change and its delivery. Every method may be repeated. Exactly one
// implementation is registered.
public interface IDirectoryNotes
{
    // The oldest unconfirmed notes for the group, without those about the given accounts.
    Task<IReadOnlyList<AccountNote>> ReadAsync(
        string groupId,
        IReadOnlyCollection<Guid> exceptAccountIds,
        int maximum,
        CancellationToken cancellationToken);

    // Forgets the notes that the group has stored.
    Task ConfirmAsync(string groupId, IReadOnlyCollection<Guid> noteIds, CancellationToken cancellationToken);
}
