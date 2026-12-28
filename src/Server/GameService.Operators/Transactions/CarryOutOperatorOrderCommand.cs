namespace Mmorpg.GameService.Operators.Transactions;

// Carries out one open order. What it orders is in its row, which the handler locks.
internal sealed record CarryOutOperatorOrderCommand(Guid CharacterId, Guid OrderId);

internal static class OperatorOrderErrorCodes
{
    public const string OrderEnded = "operator_order_ended";
    public const string OrderInvalid = "operator_order_invalid";
    public const string OrderWaits = "operator_order_waits";
}
