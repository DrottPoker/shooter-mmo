namespace Mmorpg.Client.Worlds
{
    // What the opening of a transition end looks like, which names its option in the world menu.
    // It is presentation that the world builder sets where it builds the look of the opening,
    // not content of the World manifest. None is an end whose look nobody named, which only an
    // arrival-only end may be. The scenes store the kinds as numbers, so a kind keeps its number
    // and a removed kind's number stays unused: 1 was a hatch in the floor.
    public enum TransitionOpeningKind
    {
        None = 0,

        // A stair that leads up.
        StairsUp = 2,

        // A stair that leads down through the floor.
        StairsDown = 3,

        // A framed mouth in a rock face that leads into a passage, seen from outside.
        PassageEntrance = 4,

        // A framed opening in a room's rock that leads out through a passage, seen from inside.
        PassageExit = 5,

        // A ladder that leads up through a shaft.
        LadderUp = 6,

        // A ladder that leads down into a shaft in the ground.
        LadderDown = 7,

        // A pit in the ground that a character jumps down into.
        PitDown = 8,

        // A hatch under a nailed lid, which only opens from below: an arrival-only end.
        ClosedHatch = 9,

        // A framed mouth with boards nailed across it, which only opens from inside: an
        // arrival-only end.
        BoardedMouth = 10
    }
}
