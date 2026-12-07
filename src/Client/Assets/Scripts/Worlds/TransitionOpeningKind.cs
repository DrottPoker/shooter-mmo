namespace Mmorpg.Client.Worlds
{
    // What the opening of a transition end looks like, which names its option in the world menu.
    // It is presentation that the world builder sets where it builds the look of the opening,
    // not content of the World manifest. None is an end whose look nobody named.
    public enum TransitionOpeningKind
    {
        None = 0,

        // A hatch in the floor that leads down.
        HatchDown = 1,

        // A stair that leads up.
        StairsUp = 2,

        // A stair that leads down through the floor.
        StairsDown = 3
    }
}
