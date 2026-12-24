namespace Mmorpg.GameService.Accounts.Contracts;

// Where a group reports how its plays stand. Exactly one implementation is registered.
public interface IDirectoryPlays
{
    // Takes the reports of a group and answers with the plays whose report the directory took. The
    // group repeats the others. May be repeated, and reports may come in any order.
    Task<IReadOnlyCollection<Guid>> ReportAsync(
        string groupId,
        IReadOnlyCollection<PlayReport> reports,
        CancellationToken cancellationToken);
}
