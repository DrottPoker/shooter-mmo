using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Accounts.Opening;

// One pass of the opening check. A pass that corrects writes what it decides. The audit makes the
// same decisions and writes nothing, so it finds whatever is not right.
internal sealed record OpeningRun(IReadOnlyDictionary<string, Guid> Closings, bool Corrects)
{
    // How many characters, items, plays or accounts one request is about.
    public const int PageSize = 500;

    private readonly List<string> problems = [];

    // The names of the closed databases.
    public IReadOnlySet<string> Closed { get; } = Closings.Keys.ToHashSet(StringComparer.Ordinal);

    // The moves whose package no group can take now. The first pass finds them, and the second one
    // is given them, because it asks no group to do anything.
    public ISet<Guid> StuckMoves { get; init; } = new HashSet<Guid>();

    // One closing of this run, for the holds that are about no move.
    public Guid ClosingId => Closings.OrderBy(closing => closing.Key, StringComparer.Ordinal).FirstOrDefault().Value;

    // What keeps the databases closed.
    public IReadOnlyList<string> Problems => problems;

    public bool IsDirectoryClosed => Closed.Contains(ClosedDatabases.Directory);

    // A database can only differ from the others when one of them went back. The audit of a game
    // that is open compares everything.
    public bool Compares(ShardGroup one, ShardGroup other) =>
        Closed.Count == 0 || Closed.Contains(one.Id) || Closed.Contains(other.Id);

    public void Report(string problem)
    {
        problems.Add(problem);
    }

    // Every page of a list that is read by id.
    public static async Task ForEachPageAsync<T>(
        Func<Guid, Task<IReadOnlyList<T>>> readAsync,
        Func<T, Guid> idOf,
        Func<IReadOnlyList<T>, Task> handleAsync)
    {
        var after = Guid.Empty;
        IReadOnlyList<T> page;
        do
        {
            page = await readAsync(after);
            if (page.Count == 0)
            {
                return;
            }

            after = idOf(page[^1]);
            await handleAsync(page);
        }
        while (page.Count == PageSize);
    }
}
