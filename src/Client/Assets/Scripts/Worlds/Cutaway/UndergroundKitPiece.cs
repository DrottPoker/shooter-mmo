using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A piece of an underground kit that is cut down toward the camera, as the import of the kit's
    // model makes it from the piece's hierarchy: what the cut hides, and for a piece of the outer
    // wall the plane of its back face in the piece's own space. It holds values only: the builder of
    // a room reads it when it sets the piece in a room and makes the room's RoomCutaway.
    [DisallowMultipleComponent]
    public sealed class UndergroundKitPiece : MonoBehaviour
    {
        // How far a normal may be from unit length, and lean up or down, and still count.
        private const float NormalTolerance = 0.001f;

        [SerializeField] private Transform cutRoot;
        [SerializeField] private bool exterior;
        [SerializeField] private Vector3 outsidePoint;
        [SerializeField] private Vector3 outwardNormal;

        // What the cut hides: the piece above the base that stays. Its colliders are the space the
        // piece takes in plan.
        public Transform CutRoot
        {
            get { return cutRoot; }
        }

        // Whether the piece is a length of the room's outer wall, with rock behind it.
        public bool Exterior
        {
            get { return exterior; }
        }

        // A point on the back face, and the unit normal out of the room, in the piece's space.
        public Vector3 OutsidePoint
        {
            get { return outsidePoint; }
        }

        public Vector3 OutwardNormal
        {
            get { return outwardNormal; }
        }

        // A partition, a post, or a pillar.
        public void Configure(Transform cutRoot)
        {
            this.cutRoot = cutRoot;
            exterior = false;
            outsidePoint = Vector3.zero;
            outwardNormal = Vector3.zero;
        }

        // A length of the room's outer wall.
        public void Configure(Transform cutRoot, Vector3 outsidePoint, Vector3 outwardNormal)
        {
            this.cutRoot = cutRoot;
            exterior = true;
            this.outsidePoint = outsidePoint;
            this.outwardNormal = outwardNormal;
        }

        // The cut root is a direct child of this object with an enabled non-trigger collider below
        // it, and an exterior piece has a unit normal that lies flat (no Y).
        public bool TryValidate(out string error)
        {
            if (cutRoot == null || cutRoot.parent != transform)
            {
                error = name + " needs a cut root that is a direct child of the piece.";
                return false;
            }

            if (exterior && (Mathf.Abs(outwardNormal.sqrMagnitude - 1f) > NormalTolerance || Mathf.Abs(outwardNormal.y) > NormalTolerance))
            {
                error = name + " is a piece of the outer wall and needs a unit normal that lies flat.";
                return false;
            }

            foreach (var collider in cutRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider.enabled && !collider.isTrigger)
                {
                    error = string.Empty;
                    return true;
                }
            }

            error = name + " needs an enabled collider below its cut root " + cutRoot.name + ".";
            return false;
        }
    }
}
