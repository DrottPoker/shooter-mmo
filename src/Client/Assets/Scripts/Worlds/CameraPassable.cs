using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A small single thing that the orbit camera passes instead of stopping in front of it, such
    // as a tree trunk, a sign post, a boulder, a crate, a cover block, or a corpse: every collider
    // on and below this object. The occluded character silhouette shows the character behind it.
    // A thing without the mark is a world barrier that stops the camera, such as the ground, a
    // wall, or a building, so a new wall or floor is never passed by mistake. Movement and the
    // baked collision do not read the mark.
    [DisallowMultipleComponent]
    public sealed class CameraPassable : MonoBehaviour
    {
    }
}
