using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Placement;

// Fetches the notes that the directory could not deliver when their change happened: the process
// that made it stopped, or no answer came in time.
internal sealed class DirectoryNoteInbox(
    IDirectoryNotes directoryNotes,
    IGroupNotes groupNotes,
    PlacementModuleOptions options,
    ILogger<DirectoryNoteInbox> logger)
{
    // The most notes that one answer of the directory brings.
    public const int BatchSize = 200;

    // How long the notes of one account wait for a row that something else holds.
    public static readonly TimeSpan StoreTime = TimeSpan.FromSeconds(2);

    // Stores and confirms every note that waits, and returns how many it stored. Each account has a
    // transaction and a time limit of its own, so a player whose row something else holds hardly
    // delays the others. The notes are confirmed after they are stored, so a stop in between only brings them
    // again.
    public async Task<int> CollectAsync(CancellationToken cancellationToken)
    {
        var collected = 0;
        while (true)
        {
            var notes = await directoryNotes.ReadAsync(options.ShardGroupId, BatchSize, cancellationToken);
            if (notes.Count == 0)
            {
                return collected;
            }

            var stored = new List<Guid>(notes.Count);
            foreach (var account in notes.GroupBy(note => note.Facts.AccountId))
            {
                if (await TryStoreAsync([.. account], cancellationToken))
                {
                    stored.AddRange(account.Select(note => note.Id));
                }
            }

            await directoryNotes.ConfirmAsync(options.ShardGroupId, stored, cancellationToken);
            collected += stored.Count;

            // What could not be stored would come again at once, so it waits for the next round.
            if (notes.Count < BatchSize || stored.Count < notes.Count)
            {
                return collected;
            }
        }
    }

    private async Task<bool> TryStoreAsync(AccountNote[] notes, CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(StoreTime);
            await groupNotes.StoreAsync(notes, limit.Token);
            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                exception,
                "{NoteCount} notes about account {AccountId} could not be stored. They are fetched again.",
                notes.Length,
                notes[0].Facts.AccountId);
            return false;
        }
    }
}
