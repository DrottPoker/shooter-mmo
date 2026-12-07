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
        StairsDown = 3,

        // A mine mouth in a rock face, seen from outside the mine.
        MineEntrance = 4,

        // The way out of a mine, a framed opening in its rock seen from inside.
        MineExit = 5,

        // A ladder that leads up through a shaft.
        LadderUp = 6,

        // A ladder that leads down into a shaft in the ground.
        LadderDown = 7
    }
}
