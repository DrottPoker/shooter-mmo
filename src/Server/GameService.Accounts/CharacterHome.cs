using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Accounts;

// The home of every character while there is one Shard Group. The home number grows by one with
// every move between groups, as docs/SCALING_DESIGN.md describes under Moving To Another Group.
internal static class CharacterHome
{
    public const string HomeGroup = ShardGroups.First;
    public const long HomeNumber = 1;
}
