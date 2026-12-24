using Npgsql;

namespace Mmorpg.DirectoryService.Config;

// The game database that the import command reads. Only that command needs it. Not a record, so
// nothing that prints the configuration prints the connection string.
internal sealed class ImportSettings(string? gameDatabase)
{
    public const string GameDatabaseKey = "Import:GameDatabase";

    // Null when it is not set.
    public string? GameDatabase { get; } = gameDatabase;

    // The error of a connection string can quote a part of it, so it is not passed on.
    public static ImportSettings Read(IConfiguration configuration, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var value = configuration[GameDatabaseKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return new ImportSettings(null);
        }

        if (!NamesADatabase(value))
        {
            errors.Add($"{GameDatabaseKey} must be a PostgreSQL connection string with host, database, and username.");
        }

        return new ImportSettings(value);
    }

    private static bool NamesADatabase(string value)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(value);
            return !string.IsNullOrWhiteSpace(builder.Host)
                && !string.IsNullOrWhiteSpace(builder.Database)
                && !string.IsNullOrWhiteSpace(builder.Username);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidCastException)
        {
            return false;
        }
    }
}
