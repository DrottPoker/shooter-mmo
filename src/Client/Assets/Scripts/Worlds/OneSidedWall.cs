using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A box on the boundary of an underground room that stops movement but not the pointer from
    // behind it, such as a panel that closes a stair's top and is not drawn. Its box collider
    // stops movement for everyone alike, since the baked collision holds the whole box. A
    // pointer ray stops on its front face alone and passes the box anywhere else, as
    // OneSidedWalls decides.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class OneSidedWall : MonoBehaviour
    {
        [SerializeField] private Vector3 face = Vector3.forward;

        // The front face's outward normal in the box's own space: one of its six axes.
        public Vector3 Face
        {
            get { return face; }
        }

        // Called by the world builder: the front face's outward normal along one of the box's
        // own axes.
        public void Configure(Vector3 frontFace)
        {
            face = frontFace.normalized;
        }
    }
}
