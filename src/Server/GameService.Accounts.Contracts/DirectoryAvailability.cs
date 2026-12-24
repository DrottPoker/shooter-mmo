namespace Mmorpg.GameService.Accounts.Contracts;

// Why the directory answers no question right now, with the texts that a player can read.
public static class DirectoryAvailability
{
    // Its database came back from a backup, and the opening check has not passed yet.
    public const string ClosedCode = "directory_closed";
    public const string ClosedMessage = "The game is being checked and opens again in a while.";

    // No answer came, so nobody knows whether it did what it was asked.
    public const string UnavailableCode = "directory_unavailable";
    public const string UnavailableMessage = "The account service does not answer right now. Try again in a moment.";
}
