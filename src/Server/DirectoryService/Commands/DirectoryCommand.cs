using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.DirectoryService.Commands;

// What a command line asks for instead of the web host. Verb is the word that names it.
internal abstract record DirectoryCommand(string Verb)
{
    public sealed record Migrate(ServiceDatabaseCommand Command)
        : DirectoryCommand(ServiceDatabaseCommandLine.MigrateVerb);

    public sealed record Import(ImportMode Mode) : DirectoryCommand("import");

    public sealed record OpeningCheck(bool AuditOnly) : DirectoryCommand("opening-check");

    public sealed record Close(IReadOnlyList<string> Databases) : DirectoryCommand("close");

    public sealed record Holds() : DirectoryCommand("holds");

    public sealed record ReleaseCharacter(Guid CharacterId, Guid SourceId, string Note)
        : DirectoryCommand("release-character");

    // ChatCommandLine reads the arguments itself.
    public sealed record Chat(IReadOnlyList<string> Arguments) : DirectoryCommand(Arguments[0]);
}
