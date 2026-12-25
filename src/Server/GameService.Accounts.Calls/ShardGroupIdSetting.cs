using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.GameService.Accounts.Calls;

// What the id of a Shard Group must be, on both sides of the calls.
public static class ShardGroupIdSetting
{
    public static void Validate(string key, string id, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (!ConfigurationValidation.IsValidIdentifier(id))
        {
            errors.Add($"{key} must use a valid Shard Group identifier.");
        }
    }
}
