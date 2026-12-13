namespace Mmorpg.Client.Gameplay
{
    // The fixed order of a frame's late presentation. Characters move in Update, the camera
    // follows them in LateUpdate, and whatever is placed on screen at a world position, such as
    // a health bar over a head, is placed after the camera moved. Without a fixed order Unity
    // may place it with the previous frame's camera, and it trails the character.
    public static class PresentationExecutionOrder
    {
        // Character animation reads how far its character moved this frame, after every
        // character moved and before the Animator evaluates.
        public const int Locomotion = 50;

        // Projectiles and the arrows on archers' strings follow the weapons in LateUpdate, after the
        // bodies posed their hands and drew their strings there.
        public const int Projectiles = 60;

        // A change of place covers the picture, turns the camera, switches its collision, and puts
        // on the place's light before the cutaway and the camera decide, so the frame that draws a
        // new place already has the cover, the light, and the camera of that place.
        public const int Place = 80;

        // The building cutaway asks the camera for this frame's pose and opens what stands in its
        // way. The camera resolves its collision afterwards in the same frame, and its spherecast
        // passes the parts the cutaway hid.
        public const int Cutaway = 90;

        // The characters on a storey the cutaway hides are concealed after it decided, before
        // anything is placed over their heads.
        public const int Concealment = 95;

        // Markers on the ground under characters, such as the target ring, follow the characters
        // in LateUpdate, after the concealment decided which characters show.
        public const int GroundMarkers = 97;

        public const int Camera = 100;

        // Bodies cast the sun's shadow or not in LateUpdate, after the camera moved, so they cast
        // for this frame's views before anything draws.
        public const int BodyShadows = 105;

        // Cloth chains move in LateUpdate, after the Animator posed the bodies and the camera moved,
        // so the cloth is laid for the bodies this frame's camera sees.
        public const int Cloth = 110;

        // Eyelids turn in LateUpdate, after the Animator posed the bodies, which leaves the lids
        // alone, and after the camera moved, so a body blinks for this frame's views.
        public const int Eyelids = 120;

        public const int ScreenAnchoredInterface = 200;

        // The client measurements read what every presentation drew this frame.
        public const int Measurements = 300;
    }
}
