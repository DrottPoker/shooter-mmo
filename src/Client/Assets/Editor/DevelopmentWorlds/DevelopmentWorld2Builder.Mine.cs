namespace Mmorpg.Client.Editor
{
    // The mine below the quarry, the underground place quarry-mine of world.json, and its two
    // ways out: the mine mouth in the quarry's east rock wall (quarry-mine-mouth) and a shaft
    // with a ladder up to the open ground in the World's south-east corner (quarry-mine-shaft).
    // The mine is an underground room that UndergroundRoomBuilder builds of the cave kit from its
    // room map, content/worlds/development-world-2/rooms/quarry-mine.json; the kit's Frame and
    // Shaft are the underground ends of the two transitions, and the map names the entrances of
    // the library at their surface ends, the Mouth in the quarry and the Hatch of the shaft,
    // which the room builder builds too.
    public static partial class DevelopmentWorld2Builder
    {
        public const string MinePlaceId = "quarry-mine";
        public const string MineMouthTransitionId = "quarry-mine-mouth";
        public const string MineShaftTransitionId = "quarry-mine-shaft";
    }
}
