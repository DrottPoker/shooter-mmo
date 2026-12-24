using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Accounts;

// The home of every character from before the directory. The home number grows with every move
// between groups, as docs/SCALING_DESIGN.md describes under Moving A Character.
internal static class CharacterHome
{
    public const string HomeGroup = ShardGroups.First;
    public const long HomeNumber = 1;
}
