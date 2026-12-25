using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService;

// The first word of GameService's command line. The item commands of development begin with dashes
// and are read once the host is built.
internal static class GameServiceCommandLine
{
    // Commands that went to DirectoryService with the accounts.
    private static readonly string[] CommandsOfTheDirectory = ["chat-mute", "chat-unmute"];

    // The database command that the first argument names, or none, and the arguments that configure.
    // Any other word is refused, because the service would start instead.
    public static (ServiceDatabaseCommand? Command, string[] ConfigurationArguments) Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var parsed = ServiceDatabaseCommandLine.Parse(GameServiceIdentity.Value, args);
        if (parsed.Command is not null || args is [] || ServiceDatabaseCommandLine.IsConfiguration(args[0]))
        {
            return parsed;
        }

        throw new ServiceDatabaseCommandLineException(CommandsOfTheDirectory.Contains(args[0], StringComparer.Ordinal)
            ? $"{args[0]} did not run: it is a command of DirectoryService, which has the accounts."
            : $"GameService has no command '{args[0]}'. Commands: {ServiceDatabaseCommandLine.MigrateVerb} "
                + $"[{ServiceDatabaseCommandLine.PlanOption}], {ServiceDatabaseCommandLine.AuditVerb} "
                + $"[{ServiceDatabaseCommandLine.JsonOption}]");
    }
}
