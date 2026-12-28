using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Operators.Transactions;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.Server.Common.Identity;

namespace Mmorpg.GameService.Operators;

// Amount is gold, experience, the level, or how many of the item.
internal sealed record OperatorOrderRequest(
    Guid OperationId,
    string? Kind,
    long Amount,
    string? ItemDefinitionId,
    string? Reason);

internal sealed record SimulationOperatorOrderRequest(
    Guid AccountId,
    Guid CharacterId,
    string? WorkerId,
    string? WorkerRuntimeId,
    string? ShardId,
    string? SessionToken);

// Takes orders from the control panel and from the workers that carry them out.
internal sealed class OperatorOrderService(
    OperatorOrders orders,
    OperatorOrderExecution execution,
    OperatorCharacters characters,
    SimulationCharacterStates characterStates,
    ICharacterProgression progression)
{
    public const long MaximumExperience = 1_000_000_000_000;
    public const int MaximumItemQuantity = 10_000;
    public const int MaximumReasonLength = 200;

    // The order is stored first, so it is carried out once and also when the character is in the
    // World, where its worker hears of it with the next heartbeat. The answer says how far it came.
    public async Task<ServiceResult<OperatorOrder>> OrderAsync(
        Guid characterId,
        OperatorOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim();
        var maximum = request.Kind switch
        {
            OperatorOrderKinds.GrantGold or OperatorOrderKinds.TakeGold => CurrencyRules.MaximumBalance,
            OperatorOrderKinds.GrantExperience => MaximumExperience,
            OperatorOrderKinds.SetLevel => progression.MaximumLevel,
            OperatorOrderKinds.GrantItem => MaximumItemQuantity,
            _ => 0
        };
        var namesItem = request.Kind == OperatorOrderKinds.GrantItem;
        if (request.OperationId == Guid.Empty
            || maximum == 0
            || request.Amount < 1
            || request.Amount > maximum
            || namesItem != (request.ItemDefinitionId is not null)
            || (namesItem && !Identifiers.IsContentIdentifier(request.ItemDefinitionId))
            || reason is not { Length: > 0 and <= MaximumReasonLength })
        {
            return ServiceResult<OperatorOrder>.BadRequest(
                OperatorOrderErrorCodes.OrderInvalid,
                $"An order needs an operation id, a known kind with a valid amount, and a reason of at most {MaximumReasonLength} characters.");
        }

        var order = await orders.AddAsync(
            new OperatorOrder(
                request.OperationId, characterId, request.Kind!, request.Amount, request.ItemDefinitionId, reason,
                OperatorOrderStatuses.Open, null, default, null),
            cancellationToken);
        if (order is null)
        {
            return ServiceResult<OperatorOrder>.NotFound("character_not_found", "The character does not live here.");
        }

        if (order.CharacterId != characterId
            || order.Kind != request.Kind
            || order.Amount != request.Amount
            || order.ItemDefinitionId != request.ItemDefinitionId
            || order.Reason != reason)
        {
            return ServiceResult<OperatorOrder>.Conflict(
                "operation_conflict", "The operation id belongs to another order.");
        }

        if (order.Status == OperatorOrderStatuses.Open)
        {
            await execution.CarryOutAsync(order, ItemTransactionActor.ForSystem(), cancellationToken);
            order = await orders.FindAsync(order.Id, cancellationToken) ?? order;
        }

        return ServiceResult<OperatorOrder>.Ok(order);
    }

    public async Task<ServiceResult<OperatorOrder>> CancelAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await orders.EndAsync(orderId, OperatorOrderStatuses.Cancelled, null, cancellationToken);
        return order switch
        {
            null => ServiceResult<OperatorOrder>.NotFound("operator_order_not_found", "The order was not found."),
            { Status: OperatorOrderStatuses.Cancelled } => ServiceResult<OperatorOrder>.Ok(order),
            _ => ServiceResult<OperatorOrder>.Conflict(
                OperatorOrderErrorCodes.OrderEnded, "The order was already carried out or failed.")
        };
    }

    // Carries out an order for a character that the worker simulates, and answers with the
    // character's new state, as every other worker operation does.
    public async Task<ServiceResult<SimulationItemOperationResponse>> CarryOutLiveAsync(
        string authenticatedWorkerId,
        Guid simulationSessionId,
        Guid orderId,
        SimulationOperatorOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(authenticatedWorkerId, request.WorkerId, StringComparison.Ordinal))
        {
            return ServiceResult<SimulationItemOperationResponse>.Forbidden(
                ItemTransactionErrorCodes.WrongSimulationWorker,
                "The authenticated simulation worker cannot carry out another worker's order.");
        }

        if (simulationSessionId == Guid.Empty
            || orderId == Guid.Empty
            || request.AccountId == Guid.Empty
            || request.CharacterId == Guid.Empty
            || !Identifiers.IsServiceIdentifier(request.WorkerId)
            || !Identifiers.IsServiceIdentifier(request.WorkerRuntimeId)
            || !Identifiers.IsServiceIdentifier(request.ShardId)
            || string.IsNullOrWhiteSpace(request.SessionToken)
            || request.SessionToken.Length > 1024)
        {
            return ServiceResult<SimulationItemOperationResponse>.BadRequest(
                ItemTransactionErrorCodes.SimulationOperationInvalid,
                "The operator order is incomplete or invalid.");
        }

        if (await orders.FindAsync(orderId, cancellationToken) is not { } order
            || order.CharacterId != request.CharacterId)
        {
            return ServiceResult<SimulationItemOperationResponse>.NotFound(
                "operator_order_not_found", "The order was not found.");
        }

        var result = await execution.CarryOutAsync(
            order,
            ItemTransactionActor.ForSimulationWorker(
                request.AccountId,
                request.CharacterId,
                simulationSessionId,
                request.WorkerId!,
                request.WorkerRuntimeId!,
                request.ShardId!,
                TokenGenerator.HashToken(request.SessionToken.Trim()),
                ItemTransactionLiveAccess.None),
            cancellationToken);
        if (!result.Succeeded)
        {
            return SimulationItemRejections.Map<SimulationItemOperationResponse>(result);
        }

        // The stored result of an order that was carried out before may hold an older level than the
        // character has now, and the worker keeps what it gets.
        if (result.IsReplay && ProgressionSection.Read(result) is { } stored)
        {
            result = ProgressionSection.Replace(
                result, stored, await characters.ReadProgressionAsync(request.CharacterId, cancellationToken));
        }

        return ServiceResult<SimulationItemOperationResponse>.Ok(SimulationItemOperationResponse.From(
            result,
            await characterStates.ReadAsync(request.CharacterId, cancellationToken)));
    }
}
