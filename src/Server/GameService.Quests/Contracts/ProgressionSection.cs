using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;

namespace Mmorpg.GameService.Quests.Contracts;

// The character's progression after a transaction that granted experience or set its level, with
// the experience that counted and the levels it gained, which a set level may make negative.
// HighestMobLevelWithoutExperience is int.MaxValue at the highest level, where no Mob gives any.
public sealed record ItemTransactionProgressionChange(
    Guid CharacterId,
    int Level,
    long Experience,
    long ExperienceToNextLevel,
    int HighestMobLevelWithoutExperience,
    long ExperienceGained,
    int LevelsGained);

// The progression change of a result, in the section that the worker item response passes
// through as its progression. A result without one has no such key.
public static class ProgressionSection
{
    public const string Name = "progression";

    public static void Set(
        ItemChangeJournal journal,
        Guid characterId,
        CharacterProgressionSnapshot before,
        CharacterProgressionSnapshot after,
        long experienceGained)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        journal.SetSection(Name, new ItemTransactionProgressionChange(
            characterId,
            after.Level,
            after.Experience,
            after.ExperienceToNextLevel,
            after.HighestMobLevelWithoutExperience,
            experienceGained,
            after.Level - before.Level));
    }

    public static void Set(ItemChangeJournal journal, Guid characterId, CharacterExperienceChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Set(journal, characterId, change.Before, change.After, change.Gained);
    }

    public static ItemTransactionProgressionChange? Read(ItemTransactionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.ReadSection<ItemTransactionProgressionChange>(Name);
    }
}
