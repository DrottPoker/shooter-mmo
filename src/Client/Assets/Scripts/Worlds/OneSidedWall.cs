using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A wall, or a panel of dark, on the boundary of an underground room that is drawn on one
    // face only, the face toward the room, so back-face culling leaves it out while the camera
    // is behind it. Its box collider still stops movement for everyone alike, since the baked
    // collision holds the whole box. A pointer ray stops on the drawn face alone and passes the
    // box anywhere else, as OneSidedWalls decides.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class OneSidedWall : MonoBehaviour
    {
        [SerializeField] private Vector3 face = Vector3.forward;

        // The drawn face's outward normal in the box's own space: one of its six axes.
        public Vector3 Face
        {
            get { return face; }
        }

        // Called by the world builder: the drawn face's outward normal along one of the box's
        // own axes.
        public void Configure(Vector3 drawnFace)
        {
            face = drawnFace.normalized;
        }
    }
}
