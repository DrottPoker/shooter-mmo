using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The import step of an underground room, a static model below Assets/Art/Models/Underground
    // that follows the rules of an underground room of docs/ART_PIPELINE.md: its collider proxies
    // become colliders without a renderer and its Light_<Name> objects get the point lights of its
    // export record, as a building's do, and every outer wall Wall_<Name> keeps its renderer while
    // its one box child gets a OneSidedWall that names the face the wall draws, toward the room. A
    // room has no cutaway. ArtModelImportRules runs it after the model imported.
    public static class UndergroundRoomModelImport
    {
        public const string WallPrefix = "Wall_";

        // How far the wall's +Y in the box's own space may lie from one of the box's axes.
        public const float AxisTolerance = 0.001f;

        // Turns the imported hierarchy below the model root into a room that collides, shines, and
        // draws its outer walls toward the room only. Returns an empty string, or what keeps it from
        // being one.
        public static string Apply(GameObject modelRoot, IReadOnlyList<ArtLightRecord> lights)
        {
            var model = modelRoot.transform;
            var lightError = StaticModelParts.AddLights(model, lights, "underground room");
            if (lightError.Length > 0)
            {
                return lightError;
            }

            if (model.childCount != 1)
            {
                return "An underground room has one root object, the empty at its origin.";
            }

            StaticModelParts.AddColliders(model);
            foreach (var wall in model.GetComponentsInChildren<Transform>(true))
            {
                if (!wall.name.StartsWith(WallPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var box = wall.childCount == 1 ? wall.GetChild(0) : null;
                var collider = box != null ? box.GetComponent<BoxCollider>() : null;
                if (collider == null)
                {
                    return wall.name + " needs exactly one child, its box Col_Box_<Name>, and has " + wall.childCount + " children.";
                }

                if (!TryAxis(box.InverseTransformDirection(StaticModelParts.PlusYOf(wall)), out var face))
                {
                    return "The box " + box.name + " of " + wall.name + " is turned against its wall, so the wall's face lies on none of its faces.";
                }

                box.gameObject.AddComponent<OneSidedWall>().Configure(face);
            }

            return string.Empty;
        }

        // The axis of a box's own space that a unit direction lies along, within AxisTolerance.
        public static bool TryAxis(Vector3 direction, out Vector3 axis)
        {
            foreach (var candidate in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                if ((direction.normalized - candidate).sqrMagnitude <= AxisTolerance * AxisTolerance)
                {
                    axis = candidate;
                    return true;
                }
            }

            axis = Vector3.zero;
            return false;
        }
    }
}
