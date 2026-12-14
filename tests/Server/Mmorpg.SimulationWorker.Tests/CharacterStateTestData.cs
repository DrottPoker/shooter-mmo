using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Quests;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Tests;

// The post-commit character state that every GameService mutation response carries.
internal static class CharacterStateTestData
{
    // The look GameService sends for a person's character; a development bot has none.
    public static SimulationAppearance Appearance { get; } = new(
        "Human_Male",
        [
            new SimulationAppearanceChoice("face", "", "Stubble"),
            new SimulationAppearanceChoice("eyes", "", "Teal"),
            new SimulationAppearanceChoice("underwear", "legs", "Briefs")
        ],
        false);

    // The worker's per-character stores around the item state, with empty looks and quest logs.
    public static CharacterSessionStores SessionStores(CharacterItemStateStore itemStates)
    {
        return CharacterSessionStores.Create(itemStates, new CharacterLookStore(), new CharacterAbilityBarStore(), new CharacterActionBarStore(), new CharacterQuestLogStore());
    }

    public static SimulationCharacterState Create(
        Guid characterId,
        long itemStateRevision,
        long carriedWeight = 0,
        long carryCapacity = 200,
        IReadOnlyList<SimulationEquippedItem>? equipment = null)
    {
        return new SimulationCharacterState(
            characterId,
            itemStateRevision,
            carriedWeight,
            carryCapacity,
            equipment ?? []);
    }

    // The worker-side item state for a carry state and the given equipment.
    public static CharacterItemState ItemState(PlayerCarryState carry, params SimulationEquippedItem[] equipment)
    {
        return CharacterItemState.Create(carry, equipment);
    }
}
