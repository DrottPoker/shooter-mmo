using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The frame's decision of the room cutaway: from where the local player's character stands
    // and where the camera wants to be, which underground rooms are open and which of their
    // pieces are hidden. A room is open while its footprint covers the character, seen from
    // above; a character enters a room through a place transition, so a room needs no approach
    // distance. In an open room a piece is cut by itself while it is an outer wall that faces
    // the camera, or while, seen from above, it lies on the line between the character and the
    // camera, and for RoomCutHoldSeconds after. A piece is hidden while it is cut by itself or a
    // piece it joins is, so a cut run of wall ends on a cut corner post; a hidden piece is also
    // passable. A part is a piece's cut root, numbered room by room in the order of its pieces.
    // This class only keeps what the rules need from the frame before: each room's open state
    // and how long each piece stays cut.
    public sealed class RoomCutawayDecision
    {
        private readonly Room[] rooms;
        private readonly Transform[] partRoots;
        private readonly bool[] hidden;

        // Only valid rooms; see RoomCutaway.TryValidate. The colliders that are enabled below a
        // piece's cut root now are the space it takes in plan.
        public RoomCutawayDecision(IReadOnlyList<RoomCutaway> validRooms)
        {
            var count = validRooms != null ? validRooms.Count : 0;
            rooms = new Room[count];
            var roots = new List<Transform>();
            for (var index = 0; index < count; index++)
            {
                rooms[index] = new Room(validRooms[index], roots);
            }

            partRoots = roots.ToArray();
            hidden = new bool[partRoots.Length];
        }

        public int RoomCount
        {
            get { return rooms.Length; }
        }

        public int PartCount
        {
            get { return partRoots.Length; }
        }

        // Whether any piece is hidden.
        public bool HidesAnything { get; private set; }

        public RoomCutaway RoomAt(int room)
        {
            return rooms[room].Component;
        }

        // Whether the room is open: its footprint covers the character.
        public bool IsOpen(int room)
        {
            return rooms[room].Open;
        }

        public Transform PartRoot(int part)
        {
            return partRoots[part];
        }

        // Whether the decision hides the piece, which also makes it passable.
        public bool IsHidden(int part)
        {
            return hidden[part];
        }

        // The first part with the root, or -1.
        public int IndexOf(Transform root)
        {
            return Array.IndexOf(partRoots, root);
        }

        // Decides the frame for the character's rendered position, the point the camera orbits,
        // the position the camera wants, and the time since the frame before. True when an open
        // room or the hidden set changed.
        public bool Decide(Vector3 characterPosition, Vector3 cameraFocus, Vector3 cameraPosition, float deltaTime)
        {
            var changed = false;
            var hidesAnything = false;
            for (var index = 0; index < rooms.Length; index++)
            {
                var room = rooms[index];
                var localCharacter = room.Transform.InverseTransformPoint(characterPosition);
                var open = BuildingCutawayRules.FootprintContains(
                    room.Footprint,
                    new Vector2(localCharacter.x, localCharacter.z));
                var wasOpen = room.Open;
                changed |= open != wasOpen;
                room.Open = open;
                if (!open && !wasOpen)
                {
                    // A room that stays closed has no cut piece, so its pieces cost nothing.
                    continue;
                }

                var localCamera = open ? room.Transform.InverseTransformPoint(cameraPosition) : Vector3.zero;
                var pieces = room.Pieces;
                for (var pieceIndex = 0; pieceIndex < pieces.Length; pieceIndex++)
                {
                    var piece = pieces[pieceIndex];
                    if (!open)
                    {
                        piece.Reset();
                        continue;
                    }

                    var hasReason = (piece.Exterior
                            && BuildingCutawayRules.IsOuterWallFacingCamera(
                                piece.OutsidePoint,
                                piece.OutwardNormal,
                                localCamera,
                                piece.CutByItself))
                        || piece.LiesBetweenInPlan(cameraFocus, cameraPosition);
                    piece.Advance(hasReason, deltaTime);
                }

                // A piece hidden only through a join does not pass the cut on.
                for (var pieceIndex = 0; pieceIndex < pieces.Length; pieceIndex++)
                {
                    var piece = pieces[pieceIndex];
                    var pieceHidden = piece.CutByItself || room.JoinsACutPiece(piece);
                    changed |= SetHidden(piece.Part, pieceHidden);
                    hidesAnything |= pieceHidden;
                }
            }

            HidesAnything = hidesAnything;
            return changed;
        }

        // Closes every room and shows every piece. True when anything changed.
        public bool Clear()
        {
            var changed = false;
            HidesAnything = false;
            for (var index = 0; index < hidden.Length; index++)
            {
                changed |= SetHidden(index, false);
            }

            for (var index = 0; index < rooms.Length; index++)
            {
                changed |= rooms[index].Open;
                rooms[index].Reset();
            }

            return changed;
        }

        private bool SetHidden(int part, bool value)
        {
            if (hidden[part] == value)
            {
                return false;
            }

            hidden[part] = value;
            return true;
        }

        private sealed class Room
        {
            public Room(RoomCutaway component, List<Transform> roots)
            {
                Component = component;
                Transform = component.transform;
                Footprint = component.Footprint;
                var pieces = component.Pieces;
                Pieces = new Piece[pieces.Length];
                for (var index = 0; index < pieces.Length; index++)
                {
                    Pieces[index] = new Piece(pieces[index], roots.Count);
                    roots.Add(pieces[index].CutRoot);
                }
            }

            public RoomCutaway Component { get; }

            public Transform Transform { get; }

            public Vector2[] Footprint { get; }

            public Piece[] Pieces { get; }

            public bool Open { get; set; }

            // Whether a piece the piece joins is cut by itself this frame.
            public bool JoinsACutPiece(Piece piece)
            {
                var joins = piece.Joins;
                for (var index = 0; index < joins.Length; index++)
                {
                    if (Pieces[joins[index]].CutByItself)
                    {
                        return true;
                    }
                }

                return false;
            }

            public void Reset()
            {
                Open = false;
                foreach (var piece in Pieces)
                {
                    piece.Reset();
                }
            }
        }

        private sealed class Piece
        {
            private readonly CutawayBox[] boxes;

            // How long the piece stays cut from now without a reason.
            private float cutSeconds;

            public Piece(RoomCutawayPiece piece, int part)
            {
                Exterior = piece.Exterior;
                OutsidePoint = piece.OutsidePoint;
                OutwardNormal = piece.OutwardNormal;
                Joins = (int[])piece.Joins.Clone();
                Part = part;
                boxes = CollectBoxes(piece.CutRoot);
            }

            public bool Exterior { get; }

            public Vector3 OutsidePoint { get; }

            public Vector3 OutwardNormal { get; }

            // The pieces of the same room, by index, whose cut also cuts this one.
            public int[] Joins { get; }

            public int Part { get; }

            // Whether the piece is cut for its own reasons, before the joins, which never hold it.
            public bool CutByItself
            {
                get { return cutSeconds > 0f; }
            }

            // Cuts the piece for a frame with a reason and otherwise runs its time down.
            public void Advance(bool hasReason, float deltaTime)
            {
                cutSeconds = hasReason ? BuildingCutawayRules.RoomCutHoldSeconds : Mathf.Max(0f, cutSeconds - deltaTime);
            }

            public void Reset()
            {
                cutSeconds = 0f;
            }

            // Whether, seen from above, the camera's path from its focus to the position it
            // wants passes within CameraPathMargin of a collider of the piece's cut root: the
            // piece lies on the line between the character and the camera.
            public bool LiesBetweenInPlan(Vector3 cameraFocus, Vector3 cameraPosition)
            {
                for (var index = 0; index < boxes.Length; index++)
                {
                    if (boxes[index].TouchesInPlan(cameraFocus, cameraPosition, BuildingCutawayRules.CameraPathMargin))
                    {
                        return true;
                    }
                }

                return false;
            }

            // The boxes of the enabled non-trigger colliders below the root.
            private static CutawayBox[] CollectBoxes(Transform root)
            {
                var collected = new List<CutawayBox>();
                foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                {
                    if (collider.enabled && !collider.isTrigger)
                    {
                        collected.Add(CutawayBox.FromCollider(collider));
                    }
                }

                return collected.ToArray();
            }
        }
    }
}
