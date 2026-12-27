using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Moves;

internal enum MoveOutcome
{
    // There is nothing to move: the character lives where it should, or its join is over.
    Settled,

    // The character lives in the group now.
    Arrived,

    // This move will not happen, and the character is back where it was.
    Refused,

    // The move ended without the character leaving, so another one may start.
    Cancelled,

    // A group did not answer. The move stays open and somebody goes on with it.
    Unanswered,

    // A group failed at this one move, as with a damaged package. The move stays open, and the
    // other moves of the group go on.
    Failed,

    // A group answered that the character cannot come back to it now. The move stays open too.
    Stuck
}

internal sealed record MoveResult(MoveOutcome Outcome, CharacterPreview? Preview = null, ErrorResponse? Refusal = null)
{
    public static MoveResult Settled { get; } = new(MoveOutcome.Settled);

    public static MoveResult Cancelled { get; } = new(MoveOutcome.Cancelled);

    public static MoveResult Unanswered { get; } = new(MoveOutcome.Unanswered);

    public static MoveResult Failed { get; } = new(MoveOutcome.Failed);

    public static MoveResult Stuck { get; } = new(MoveOutcome.Stuck);

    public bool HasArrived => Outcome == MoveOutcome.Arrived;

    // The move is still open, so nobody knows yet where the character will live.
    public bool IsOpen => Outcome is MoveOutcome.Unanswered or MoveOutcome.Failed or MoveOutcome.Stuck;

    public static MoveResult Arrived(CharacterPreview preview) => new(MoveOutcome.Arrived, preview);

    public static MoveResult Refused(ErrorResponse refusal) => new(MoveOutcome.Refused, Refusal: refusal);
}
