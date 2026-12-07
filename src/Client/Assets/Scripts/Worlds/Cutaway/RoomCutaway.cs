using System;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A piece of an underground room that is cut down to the base that stays while it covers
    // the room from the camera: a length of wall, a partition, a corner post, or a pillar. A
    // length of the room's outer wall also holds the plane it faces the rock behind it with, in
    // the room's local space; a partition, a post, and a pillar have none. A corner post names
    // the pieces that meet at it, so a cut run of wall ends on a cut post.
    [Serializable]
    public sealed class RoomCutawayPiece
    {
        [SerializeField] private Transform cutRoot;
        [SerializeField] private bool exterior;
        [SerializeField] private Vector3 outsidePoint;
        [SerializeField] private Vector3 outwardNormal;
        [SerializeField] private int[] joins = Array.Empty<int>();

        // A partition, a post, or a pillar.
        public RoomCutawayPiece(Transform cutRoot, int[] joins = null)
        {
            this.cutRoot = cutRoot;
            this.joins = joins ?? Array.Empty<int>();
        }

        // A length of the room's outer wall.
        public RoomCutawayPiece(Transform cutRoot, Vector3 outsidePoint, Vector3 outwardNormal)
        {
            this.cutRoot = cutRoot;
            exterior = true;
            this.outsidePoint = outsidePoint;
            this.outwardNormal = outwardNormal;
        }

        // What the cut hides: the piece above the base that stays. Its colliders are the space
        // the piece takes in plan.
        public Transform CutRoot
        {
            get { return cutRoot; }
        }

        // Whether the piece is a length of the room's outer wall, with rock behind it.
        public bool Exterior
        {
            get { return exterior; }
        }

        // A point on the back face of an outer wall's piece, the face toward the rock.
        public Vector3 OutsidePoint
        {
            get { return outsidePoint; }
        }

        // The unit normal of that back face, pointing out of the room.
        public Vector3 OutwardNormal
        {
            get { return outwardNormal; }
        }

        // The pieces of the same room, by index, whose cut also cuts this one.
        public int[] Joins
        {
            get { return joins ?? Array.Empty<int>(); }
        }
    }

    // An underground room whose walls are cut down toward the camera while the player's
    // character stands in it, as Buildings And Underground in docs/GAME_DESIGN.md decides. It
    // holds values only and does nothing in the game: BuildingCutawayController reads it.
    [DisallowMultipleComponent]
    public sealed class RoomCutaway : MonoBehaviour
    {
        [SerializeField] private Vector2[] footprint = Array.Empty<Vector2>();
        [SerializeField] private RoomCutawayPiece[] pieces = Array.Empty<RoomCutawayPiece>();

        // The room's area seen from above, out to the back faces of its outer walls, as
        // triangles in the room's local XZ plane: three points per triangle, x for local X and
        // y for local Z, in any winding. A character inside it stands in the room.
        public Vector2[] Footprint
        {
            get { return footprint ?? Array.Empty<Vector2>(); }
        }

        public RoomCutawayPiece[] Pieces
        {
            get { return pieces ?? Array.Empty<RoomCutawayPiece>(); }
        }

        public void Configure(Vector2[] footprintTriangles, RoomCutawayPiece[] roomPieces)
        {
            footprint = footprintTriangles ?? Array.Empty<Vector2>();
            pieces = roomPieces ?? Array.Empty<RoomCutawayPiece>();
        }

        public bool TryValidate(out string error)
        {
            var area = Footprint;
            if (area.Length == 0 || area.Length % 3 != 0)
            {
                error = "A room needs a footprint of whole triangles.";
                return false;
            }

            var all = Pieces;
            for (var index = 0; index < all.Length; index++)
            {
                if (!TryValidatePiece(all, index, out error))
                {
                    return false;
                }
            }

            error = string.Empty;
            return true;
        }

        private bool TryValidatePiece(RoomCutawayPiece[] all, int index, out string error)
        {
            var piece = all[index];
            if (piece == null || piece.CutRoot == null || piece.CutRoot == transform || !piece.CutRoot.IsChildOf(transform))
            {
                error = "Piece " + index + " needs a cut root below the room.";
                return false;
            }

            if (piece.Exterior && Mathf.Abs(piece.OutwardNormal.sqrMagnitude - 1f) > 0.001f)
            {
                error = "Piece " + index + " is an outer wall and needs a unit normal.";
                return false;
            }

            foreach (var join in piece.Joins)
            {
                if (join < 0 || join >= all.Length || join == index)
                {
                    error = "Piece " + index + " joins a piece that the room does not have.";
                    return false;
                }
            }

            foreach (var collider in piece.CutRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider.enabled && !collider.isTrigger)
                {
                    error = string.Empty;
                    return true;
                }
            }

            error = "Piece " + index + " needs an enabled collider below its cut root.";
            return false;
        }
    }
}
