using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts;

// A character that waits for support. The name is missing when nobody knows it, and the details are
// JSON in one line.
public sealed record HeldCharacter(Guid CharacterId, string? Name, string Reason, Guid SourceId, string Details);

// What an operator does with the databases of the game after one of them went back in time, as
// docs/GAME_SERVICE_MODULES.md describes under The Opening Check. Only a command of the host calls it.
public static class DirectoryOperations
{
    // What the directory's own database is called among the closed ones. The others have the ids of
    // their groups.
    public const string DirectoryDatabase = ClosedDatabases.Directory;

    // Corrects and opens the closed databases. Every problem that is left keeps them closed.
    public static async Task<(bool IsOpen, IReadOnlyList<string> Problems)> CheckOpeningAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var report = await services.GetRequiredService<OpeningCheck>().RunAsync(cancellationToken);
        return (report.IsOpen, report.Problems);
    }

    // What the check would correct or refuse. Changes nothing.
    public static Task<IReadOnlyList<string>> AuditAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        return services.GetRequiredService<OpeningCheck>().AuditAsync(cancellationToken);
    }

    public static Task CloseAsync(
        IServiceProvider services,
        IReadOnlyCollection<string> databases,
        CancellationToken cancellationToken)
    {
        return services.GetRequiredService<ClosedDatabases>().CloseAsync(databases, cancellationToken);
    }

    public static Task<IReadOnlyList<HeldCharacter>> ReadHeldCharactersAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        return services.GetRequiredService<CharacterHolds>().ReadUnreleasedAsync(cancellationToken);
    }

    // False when the character is not held for this.
    public static Task<bool> ReleaseCharacterAsync(
        IServiceProvider services,
        Guid characterId,
        Guid sourceId,
        string note,
        CancellationToken cancellationToken)
    {
        return services.GetRequiredService<CharacterHolds>().ReleaseAsync(characterId, sourceId, note, cancellationToken);
    }
}
