namespace Mmorpg.Client.Worlds
{
    // The storeys of a building for the character's height, from BuildingCutawayRules.LevelAt:
    // the storey the character stands on and the highest storey that shows, which is the one
    // above while the character climbs toward it and sees over its floor.
    public readonly struct BuildingCutawayLevel
    {
        public static readonly BuildingCutawayLevel None = new BuildingCutawayLevel(-1, -1, false);

        public BuildingCutawayLevel(int standing, int shown, bool cameDown)
        {
            Standing = standing;
            Shown = shown;
            CameDown = cameDown;
        }

        // The storey the character stands on, or -1 for none.
        public int Standing { get; }

        // The highest storey that shows: Standing, or the one above it.
        public int Shown { get; }

        // Whether the character came down from the storey above and has not yet left the range
        // below its floor in which that storey would show early.
        public bool CameDown { get; }
    }
}
