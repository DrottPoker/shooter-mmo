using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A box in this object's own space that stops walking and nothing else, such as the closed
    // rock above an underground room's low wall. It is no collider on purpose: a collider would
    // also stop the orbit camera, hide what the pointer picker looks for, and bake for combat's
    // line of sight, while the barrier only keeps walkers in. The collision bake reads it as a
    // box for character movement alone, and the click's ground ray passes it from every side, as
    // UndrawnBoxes decides. It draws nothing.
    [DisallowMultipleComponent]
    public sealed class MovementBarrier : MonoBehaviour
    {
        private static readonly Color GizmoColor = new Color(1f, 0.55f, 0.1f, 0.9f);

        [SerializeField] private Vector3 center;
        [SerializeField] private Vector3 size = Vector3.one;

        // The middle of the box in this object's own space.
        public Vector3 Center
        {
            get { return center; }
        }

        // The box's full size along this object's own axes.
        public Vector3 Size
        {
            get { return size; }
        }

        // Called by the world builder: the box in this object's own space.
        public void Configure(Vector3 localCenter, Vector3 localSize)
        {
            center = localCenter;
            size = localSize;
        }

        // A box with room in it: every side longer than zero.
        public bool TryValidate(out string error)
        {
            if (!(size.x > 0f) || !(size.y > 0f) || !(size.z > 0f))
            {
                error = "Its size " + size + " has a side that is not longer than zero.";
                return false;
            }

            error = null;
            return true;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = GizmoColor;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(center, size);
        }
    }
}
