using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The calls of a move, and how a test loses one of them.
internal static class MoveFaults
{
    // Every call that a move makes, in its order. A join asks for a place first and for the ticket
    // last.
    public static readonly (string Method, int Number, bool AtTheTarget)[] Steps =
    [
        (nameof(IGroupPlays.JoinAsync), 1, true),
        (nameof(IGroupMoves.DescribeAsync), 1, false),
        (nameof(IGroupMoves.CheckAsync), 1, true),
        (nameof(IGroupMoves.SealAsync), 1, false),
        (nameof(IGroupMoves.UnpackAsync), 1, true),
        (nameof(IGroupPlays.JoinAsync), 2, true)
    ];

    public static IEnumerable<((string Method, int Number, bool AtTheTarget) Step, LineFault Fault)> Losses()
    {
        return Steps.SelectMany(step => new[] { (step, LineFault.LosesTheRequest), (step, LineFault.LosesTheAnswer) });
    }

    public static string NameOf((string Method, int Number, bool AtTheTarget) step, LineFault fault)
    {
        var place = Array.IndexOf(Steps, step);
        return $"lost{(char)('a' + place)}{(fault == LineFault.LosesTheRequest ? 'q' : 'w')}";
    }

    // Loses one call of the next move, and every later one of the same kind, so nobody finishes the
    // move meanwhile.
    public static ServiceLine Lose(
        SplitGameService game,
        (string Method, int Number, bool AtTheTarget) step,
        LineFault fault)
    {
        var line = (step.AtTheTarget ? game.Second : game.First).FromDirectory;
        var first = line.CallsOf(step.Method).Count + step.Number;
        line.Choose = call => call.Method == step.Method && line.CallsOf(step.Method).Count >= first ? fault : null;
        return line;
    }
}
