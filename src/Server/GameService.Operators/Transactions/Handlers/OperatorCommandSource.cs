using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;

namespace Mmorpg.GameService.Operators.Transactions.Handlers;

// An order runs with its own id as the operation id, whoever carries it out and however often, so
// it changes the character once. A rejection releases the id for the next attempt.
internal sealed class OperatorCommandSource(
    ICharacterWallet wallet,
    ICharacterProgression progression,
    ISimulationPresence presence) : IItemCommandSource
{
    public const string OperationKind = "operator_order";

    public IReadOnlyList<ItemCommandRegistration> Registrations { get; } =
    [
        new ItemCommandRegistration<CarryOutOperatorOrderCommand>(
            OperationKind,
            static command => command.CharacterId,
            new OperatorOrderCommandHandler(wallet, progression, presence))
        {
            RetriedSystemOperation = true,
            OperationallySignificant = true
        }
    ];
}
