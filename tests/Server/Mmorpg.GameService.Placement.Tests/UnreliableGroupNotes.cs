using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The line from the directory to the group, on which a test chooses what gets through.
internal sealed class UnreliableGroupNotes(IGroupNotes group) : IGroupNotes
{
    public enum Line
    {
        Works,

        // The group never hears of the notes.
        LosesTheRequest,

        // The group stores the notes and the directory never hears that it did.
        LosesTheAnswer,

        // Nothing comes back for as long as the caller waits.
        Hangs
    }

    public Line State { get; set; }

    // Every note that was sent, whether it arrived or not.
    public List<AccountNote> Sent { get; } = [];

    public async Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken)
    {
        Sent.AddRange(notes);
        if (State == Line.Hangs)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        if (State == Line.LosesTheRequest)
        {
            throw new HttpRequestException("The request was lost.");
        }

        await group.StoreAsync(notes, cancellationToken);
        if (State == Line.LosesTheAnswer)
        {
            throw new HttpRequestException("The answer was lost.");
        }
    }

    public Task<IReadOnlyList<AccountFacts>> ReadFactsAsync(
        Guid afterAccountId, int maximum, CancellationToken cancellationToken) =>
        group.ReadFactsAsync(afterAccountId, maximum, cancellationToken);

    // The directory's end of the line, on the context's database.
    public static (UnreliableGroupNotes Line, AccountNotes Notes) Create(PostgresIntegrationTestContext context, Line state)
    {
        var line = new UnreliableGroupNotes(context.Services.GetRequiredService<IGroupNotes>()) { State = state };
        return (line, new AccountNotes(
            context.DataSource,
            new ShardGroups([context.Services.GetRequiredService<ShardGroups>().All[0] with { Notes = line }]),
            NullLogger<AccountNotes>.Instance));
    }
}
