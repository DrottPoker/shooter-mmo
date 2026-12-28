namespace Mmorpg.GameService.Placement.Contracts;

// One thing that an operator wants done to a character that plays in this session.
public sealed record SimulationCharacterOrder(Guid OrderId, Guid SimulationSessionId);

// The open operator orders for characters in the World. The registry heartbeat hands them to the
// worker that simulates the character, which carries them out there: only it may change a character
// that plays. An order is in every answer until it is no longer open.
public interface ISimulationCharacterOrders
{
    Task<IReadOnlyList<SimulationCharacterOrder>> ListAsync(
        string workerId,
        long sessionLeaseEpoch,
        CancellationToken cancellationToken);
}
