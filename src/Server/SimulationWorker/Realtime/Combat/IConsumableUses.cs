namespace Mmorpg.SimulationWorker.Realtime;

// What combat decides about the use of a consumable, for the authority that marks the use in
// flight. Loop-confined.
internal interface IConsumableUses
{
    // Null when the use may start; otherwise the refusal, by the first check that fails.
    (string Code, string Message)? CheckUse(PlayerCombatSession combatSession, string definitionId);

    // GameService committed the spend: the cooldown group starts, and unless the character died
    // while the spend was on its way, the effects wait for the next combat phase.
    void Used(PlayerCombatSession combatSession, string definitionId, bool applyEffects);
}
