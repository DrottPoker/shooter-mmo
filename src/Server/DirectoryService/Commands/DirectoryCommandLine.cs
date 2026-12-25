using Mmorpg.DirectoryService.Config;
using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.DirectoryService.Commands;

// The commands of an operator, which run instead of the web host. All but migrate need a current
// schema and never apply a migration. Exit code 0 means that the command did its work, 1 that it did
// not, or that the opening check left databases closed.
internal static class DirectoryCommandLine
{
    private const string PlanOption = "--plan";
    private const string AuditOption = "--audit";
    private const string KeepDirectoryOption = "--keep-directory";

    private const string ImportUsage =
        "import [--plan | --keep-directory], with the game's database in the setting " + ImportSettings.GameDatabaseKey
        + ", such as the environment variable Import__GameDatabase";

    private const string OpeningCheckUsage = "opening-check [--audit]";
    private const string CloseUsage = "close <name>..., where a name is directory or the id of a Shard Group";
    private const string HoldsUsage = "holds";
    private const string ReleaseCharacterUsage = "release-character <character-id> <source-id> <note>";
    private const string EmptyGroupUsage = "empty-group <group-id> <target-group-id>...";
    private const string KeepGroupUsage = "keep-group <group-id>";
    private const string RemoveGroupUsage = "remove-group <group-id>";

    private static readonly string AllUsages = string.Join(
        Environment.NewLine + "  ",
        "Commands:",
        "migrate [--plan]",
        ImportUsage,
        OpeningCheckUsage,
        CloseUsage,
        HoldsUsage,
        ReleaseCharacterUsage,
        EmptyGroupUsage,
        KeepGroupUsage,
        RemoveGroupUsage,
        "chat-mute <account-id> <positive-minutes> <reason_code>",
        "chat-unmute <account-id>");

    // The words that no setting has as its whole key.
    private static readonly string[] CommandWords =
    [
        ServiceDatabaseCommandLine.MigrateVerb,
        "import",
        "opening-check",
        "close",
        "holds",
        "release-character",
        "empty-group",
        "keep-group",
        "remove-group",
        "chat-mute",
        "chat-unmute",
        "plan",
        "audit",
        "keep-directory"
    ];

    // The command that the first argument names, or none, and the arguments for the configuration.
    // Only migrate and a start take those, so a word of another command is never read as a setting.
    // A first word that names no command is refused, because the service would start instead.
    public static (DirectoryCommand? Command, string[] ConfigurationArguments) Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length == 0)
        {
            return (null, args);
        }

        switch (args)
        {
            case [ServiceDatabaseCommandLine.MigrateVerb, ..]:
                var (command, configurationArguments) = ParseMigrate(args);
                return (new DirectoryCommand.Migrate(command), configurationArguments);
            case ["import"]:
                return (new DirectoryCommand.Import(ImportMode.Import), []);
            case ["import", PlanOption]:
                return (new DirectoryCommand.Import(ImportMode.Plan), []);
            case ["import", KeepDirectoryOption]:
                return (new DirectoryCommand.Import(ImportMode.KeepDirectory), []);
            case ["import", ..]:
                throw Refused("import", ImportUsage);
            case ["opening-check"]:
                return (new DirectoryCommand.OpeningCheck(AuditOnly: false), []);
            case ["opening-check", AuditOption]:
                return (new DirectoryCommand.OpeningCheck(AuditOnly: true), []);
            case ["opening-check", ..]:
                throw Refused("opening-check", OpeningCheckUsage);
            case ["close", _, ..]:
                return (new DirectoryCommand.Close(args[1..]), []);
            case ["close"]:
                throw Refused("close", CloseUsage);
            case ["holds"]:
                return (new DirectoryCommand.Holds(), []);
            case ["holds", ..]:
                throw Refused("holds", HoldsUsage);
            case ["release-character", var character, var source, var note]
                when Guid.TryParse(character, out var characterId)
                    && Guid.TryParse(source, out var sourceId)
                    && !string.IsNullOrWhiteSpace(note):
                return (new DirectoryCommand.ReleaseCharacter(characterId, sourceId, note), []);
            case ["release-character", ..]:
                throw Refused("release-character", ReleaseCharacterUsage);
            case ["empty-group", var group, _, ..]:
                return (new DirectoryCommand.EmptyGroup(group, [.. args[2..].Distinct(StringComparer.Ordinal)]), []);
            case ["empty-group", ..]:
                throw Refused("empty-group", EmptyGroupUsage);
            case ["keep-group", var group]:
                return (new DirectoryCommand.KeepGroup(group), []);
            case ["keep-group", ..]:
                throw Refused("keep-group", KeepGroupUsage);
            case ["remove-group", var group]:
                return (new DirectoryCommand.RemoveGroup(group), []);
            case ["remove-group", ..]:
                throw Refused("remove-group", RemoveGroupUsage);
            case ["chat-mute" or "chat-unmute", ..]:
                return (new DirectoryCommand.Chat(args), []);
            case [var word, ..] when !ServiceDatabaseCommandLine.IsConfiguration(word):
                throw new DirectoryCommandLineException($"DirectoryService has no command '{word}'. {AllUsages}");
            default:
                return FindCommandWord(args) is { } commandWord
                    ? throw new DirectoryCommandLineException(
                        $"'{commandWord}' is no setting. A command is the first word and has no dash. {AllUsages}")
                    : (null, args);
        }
    }

    public static async Task<int> RunAsync(
        DirectoryCommand command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (command is DirectoryCommand.Migrate migrate)
        {
            return await ServiceDatabaseCommandLine.RunAsync(migrate.Command, services, output, error, cancellationToken);
        }

        try
        {
            if (FindMissingSetting(command, services) is { } usage)
            {
                await error.WriteLineAsync(usage);
                return 1;
            }

            if (await FindPendingAsync(services, cancellationToken) is { } pending)
            {
                await error.WriteLineAsync($"{command.Verb} did not run: {pending}");
                return 1;
            }

            return command switch
            {
                DirectoryCommand.Import import =>
                    await ImportAsync(import, services, output, error, cancellationToken),
                DirectoryCommand.OpeningCheck { AuditOnly: true } =>
                    await AuditAsync(services, output, cancellationToken),
                DirectoryCommand.OpeningCheck =>
                    await CheckOpeningAsync(services, output, cancellationToken),
                DirectoryCommand.Close close =>
                    await CloseAsync(close, services, output, cancellationToken),
                DirectoryCommand.Holds =>
                    await ListHoldsAsync(services, output, cancellationToken),
                DirectoryCommand.ReleaseCharacter release =>
                    await ReleaseAsync(release, services, output, error, cancellationToken),
                DirectoryCommand.EmptyGroup empty =>
                    await EmptyGroupAsync(empty, services, output, error, cancellationToken),
                DirectoryCommand.KeepGroup keep =>
                    await KeepGroupAsync(keep, services, output, error, cancellationToken),
                DirectoryCommand.RemoveGroup remove =>
                    await RemoveGroupAsync(remove, services, output, error, cancellationToken),
                DirectoryCommand.Chat chat =>
                    await ChatCommandLine.TryRunAsync(services, [.. chat.Arguments]) ?? 1,
                _ => throw new ArgumentOutOfRangeException(nameof(command), command.Verb, "The command has nothing that runs it.")
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await error.WriteLineAsync($"{command.Verb} failed: {ServiceDatabaseCommandLine.Describe(exception)}");
            return 1;
        }
    }

    private static (ServiceDatabaseCommand Command, string[] ConfigurationArguments) ParseMigrate(string[] args)
    {
        try
        {
            var (command, configurationArguments) = ServiceDatabaseCommandLine.Parse(DirectoryServiceIdentity.Value, args);
            return (command!.Value, configurationArguments);
        }
        catch (ServiceDatabaseCommandLineException exception)
        {
            throw new DirectoryCommandLineException(exception.Message);
        }
    }

    // A command that is written like a setting, such as --close or --plan. The configuration
    // takes it for a key that nobody reads, so the service would start instead.
    private static string? FindCommandWord(IReadOnlyList<string> args)
    {
        for (var index = 0; index < args.Count; index++)
        {
            var key = args[index].TrimStart('-', '/').Split('=')[0];
            if (CommandWords.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                return key;
            }

            // The configuration reads the next argument as the value.
            if ((args[index].StartsWith("--", StringComparison.Ordinal) || args[index].StartsWith('/'))
                && !args[index].Contains('=', StringComparison.Ordinal))
            {
                index++;
            }
        }

        return null;
    }

    private static DirectoryCommandLineException Refused(string verb, string usage)
    {
        return new DirectoryCommandLineException($"{verb} did not run. Usage: {DirectoryServiceIdentity.Value.ProcessName} {usage}");
    }

    // What the arguments need of the configuration. Asked before the database is.
    private static string? FindMissingSetting(DirectoryCommand command, IServiceProvider services)
    {
        switch (command)
        {
            case DirectoryCommand.Import when services.GetRequiredService<ImportSettings>().GameDatabase is null:
                return Refused(command.Verb, ImportUsage).Message;
            case DirectoryCommand.Import when services.GetRequiredService<ShardGroups>().Find(ShardGroups.First) is null:
                return $"import did not run. The characters of the game get their home in {ShardGroups.First}, and the settings have no such Shard Group.";
            case DirectoryCommand.Close close:
                return FindUnknownGroup(
                        close.Databases.Where(name => name != DirectoryOperations.DirectoryDatabase)) is { } database
                    ? $"No database of the game is called '{database}'. {Refused(command.Verb, CloseUsage).Message}"
                    : null;
            case DirectoryCommand.EmptyGroup empty:
                return RefuseUnknown([empty.GroupId, .. empty.Targets], EmptyGroupUsage);
            case DirectoryCommand.KeepGroup keep:
                return RefuseUnknown([keep.GroupId], KeepGroupUsage);
            default:
                return null;
        }

        string? RefuseUnknown(IEnumerable<string> ids, string usage)
        {
            return FindUnknownGroup(ids) is { } unknown
                ? $"The settings have no Shard Group '{unknown}'. {Refused(command.Verb, usage).Message}"
                : null;
        }

        string? FindUnknownGroup(IEnumerable<string> ids)
        {
            var groups = services.GetRequiredService<ShardGroups>();
            return ids.FirstOrDefault(id => groups.Find(id) is null);
        }
    }

    // Reads only. A database that a newer release migrated passes, as it does for a start.
    private static async Task<string?> FindPendingAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var plan = await services.GetRequiredService<ServiceDatabaseInitializer>().PlanAsync(cancellationToken);
        return plan.IsEmpty
            ? null
            : "the directory's database is not current. "
                + ServiceDatabaseCommandLine.MigrateAdvice(DirectoryServiceIdentity.Value) + Environment.NewLine
                + plan.Describe("Pending migrations", "Pending seed changes").TrimEnd();
    }

    private static async Task<int> ImportAsync(
        DirectoryCommand.Import command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        var report = await services.GetRequiredService<GameDatabaseImport>().RunAsync(
            services.GetRequiredService<ImportSettings>().GameDatabase!, command.Mode, cancellationToken);
        if (report.Refusal is { } refusal)
        {
            await error.WriteLineAsync($"import did nothing: {refusal.TrimEnd('.')}.");
            return 1;
        }

        await WriteLinesAsync(output, report.Lines);
        await output.WriteLineAsync(command.Mode == ImportMode.Plan
            ? "This was the plan. Nothing was changed."
            : "The import is done.");
        return 0;
    }

    private static async Task<int> CheckOpeningAsync(
        IServiceProvider services,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var (isOpen, problems) = await DirectoryOperations.CheckOpeningAsync(services, cancellationToken);
        await WriteLinesAsync(output, problems);
        await output.WriteLineAsync(isOpen
            ? "The databases are open."
            : "The databases stay closed. Run the check again when the problems are solved.");
        return isOpen ? 0 : 1;
    }

    private static async Task<int> AuditAsync(
        IServiceProvider services,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        var findings = await DirectoryOperations.AuditAsync(services, cancellationToken);
        await WriteLinesAsync(output, findings);
        await output.WriteLineAsync(findings.Count == 0 ? "The audit found nothing." : $"Findings: {findings.Count}");
        return findings.Count == 0 ? 0 : 1;
    }

    private static async Task<int> CloseAsync(
        DirectoryCommand.Close command,
        IServiceProvider services,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        await DirectoryOperations.CloseAsync(services, command.Databases, cancellationToken);
        await output.WriteLineAsync(
            $"Closed until opening-check opens them: {string.Join(", ", command.Databases.Distinct(StringComparer.Ordinal))}");
        return 0;
    }

    private static async Task<int> ListHoldsAsync(
        IServiceProvider services,
        TextWriter output,
        CancellationToken cancellationToken)
    {
        foreach (var held in await DirectoryOperations.ReadHeldCharactersAsync(services, cancellationToken))
        {
            await output.WriteLineAsync(string.Join(
                '\t', held.CharacterId, held.Name ?? "-", held.Reason, held.SourceId, held.Details));
        }

        return 0;
    }

    private static async Task<int> ReleaseAsync(
        DirectoryCommand.ReleaseCharacter command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (!await DirectoryOperations.ReleaseCharacterAsync(
            services, command.CharacterId, command.SourceId, command.Note, cancellationToken))
        {
            await error.WriteLineAsync($"Character {command.CharacterId} has no hold with source {command.SourceId}.");
            return 1;
        }

        await output.WriteLineAsync($"Character {command.CharacterId} is released.");
        return 0;
    }

    private static async Task<int> EmptyGroupAsync(
        DirectoryCommand.EmptyGroup command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (await DirectoryOperations.RetireGroupAsync(
            services, command.GroupId, command.Targets, cancellationToken) is { } refusal)
        {
            await error.WriteLineAsync($"empty-group did nothing: {refusal}");
            return 1;
        }

        await output.WriteLineAsync($"Nobody begins to play in {command.GroupId} from now on.");
        var report = await DirectoryOperations.MoveCharactersAsync(
            services, command.GroupId, command.Targets, cancellationToken);
        await output.WriteLineAsync($"Characters moved: {report.Moved}");
        await WriteLinesAsync(output, report.Left);
        await output.WriteLineAsync(report.IsEmpty
            ? $"{command.GroupId} is empty."
            : $"{command.GroupId} is not empty. Run the command again.");
        return report.IsEmpty ? 0 : 1;
    }

    private static async Task<int> KeepGroupAsync(
        DirectoryCommand.KeepGroup command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        if (!await DirectoryOperations.KeepGroupAsync(services, command.GroupId, cancellationToken))
        {
            await error.WriteLineAsync($"{command.GroupId} is not being emptied.");
            return 1;
        }

        await output.WriteLineAsync(
            $"Players can choose {command.GroupId} again. The characters that moved stay where they are.");
        return 0;
    }

    private static async Task<int> RemoveGroupAsync(
        DirectoryCommand.RemoveGroup command,
        IServiceProvider services,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        var problems = await DirectoryOperations.RemoveGroupAsync(services, command.GroupId, cancellationToken);
        if (problems.Count > 0)
        {
            await WriteLinesAsync(error, problems);
            return 1;
        }

        await output.WriteLineAsync($"The directory has forgotten {command.GroupId}. Its database can go.");
        return 0;
    }

    private static async Task WriteLinesAsync(TextWriter output, IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            await output.WriteLineAsync(line);
        }
    }
}

// A command line that is refused before the configuration or the database is touched.
internal sealed class DirectoryCommandLineException(string message) : Exception(message);
