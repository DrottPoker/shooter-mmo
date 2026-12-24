using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Placement;

// Fetches the notes that the directory could not deliver when their change happened: the process
// that made it stopped, or no answer came in time.
internal sealed class DirectoryNoteInbox(
    IDirectoryNotes directoryNotes,
    IGroupNotes groupNotes,
    PlacementModuleOptions options)
{
    // The most notes that one transaction stores.
    public const int BatchSize = 200;

    // Stores and confirms every note that waits, and returns how many there were. The notes are
    // confirmed after they are stored, so a stop in between only brings them again.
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

            await groupNotes.StoreAsync(notes, cancellationToken);
            await directoryNotes.ConfirmAsync(
                options.ShardGroupId,
                notes.Select(note => note.Id).ToArray(),
                cancellationToken);
            collected += notes.Count;
            if (notes.Count < BatchSize)
            {
                return collected;
            }
        }
    }
}
