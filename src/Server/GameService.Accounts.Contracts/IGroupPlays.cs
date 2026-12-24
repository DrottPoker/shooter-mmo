namespace Mmorpg.GameService.Accounts.Contracts;

// What a group does with the plays that the directory gives it. The group alone decides whether a
// play has ended, because only it knows whether the character is in the World. Each play is one
// transaction of the group's own. Exactly one implementation is registered.
public interface IGroupPlays
{
    // Issues a join ticket. The caller does not repeat a call that got no answer: the next join of
    // the player is a new order.
    Task<JoinAnswer> JoinAsync(JoinOrder order, CancellationToken cancellationToken);

    // Ends every given play whose character is not in the World and that no later join renewed, with
    // its tickets, and answers how each one stands. A play that the group never heard of ends too,
    // so an order for it that is still on its way is refused. Leaves out the plays that it could not
    // settle now. May be repeated.
    Task<IReadOnlyList<PlayReport>> SettleAsync(
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken cancellationToken);

    // Ends the connection of the play's player as a login elsewhere does. The play ends when the
    // body leaves the World. Nothing happens to a play that a later join renewed. May be repeated.
    Task DisconnectAsync(PlayAttempt play, CancellationToken cancellationToken);

    // For the opening check: every play that has not ended here, by id.
    Task<IReadOnlyList<PlayReport>> ReadOpenAsync(Guid afterPlayId, int maximum, CancellationToken cancellationToken);
}
