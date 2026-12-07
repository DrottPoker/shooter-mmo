using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The import step of an underground kit, a static model below Assets/Art/Models/UndergroundKits
    // that follows the rules of an underground kit of docs/ART_PIPELINE.md: its collider proxies
    // become colliders without a renderer and its Light_<Name> objects get the point lights of its
    // export record, as an underground room's do. Every piece, a child of the model root, with a
    // child <Piece>_Upper gets an UndergroundKitPiece that names it as what the cut hides; a piece
    // with a child Outside_<Piece> is a piece of the outer wall, whose marker gives the point and
    // the normal of its back face and is then removed, so no stray object reaches a scene.
    // ArtModelImportRules runs it after the model imported.
    public static class UndergroundKitModelImport
    {
        public const string UpperSuffix = "_Upper";
        public const string OutsidePrefix = "Outside_";

        // Turns the imported pieces below the model root into pieces that collide, shine, and carry
        // the values of their cut. Returns an empty string, or what keeps it from being a kit.
        public static string Apply(GameObject modelRoot, IReadOnlyList<ArtLightRecord> lights)
        {
            var model = modelRoot.transform;
            var lightError = StaticModelParts.AddLights(model, lights, "underground kit");
            if (lightError.Length > 0)
            {
                return lightError;
            }

            if (model.childCount == 0)
            {
                return "An underground kit has one or more root objects, its pieces.";
            }

            StaticModelParts.AddColliders(model);
            foreach (Transform piece in model)
            {
                var cutRoot = piece.Find(piece.name + UpperSuffix);
                if (cutRoot == null)
                {
                    continue;
                }

                var values = piece.gameObject.AddComponent<UndergroundKitPiece>();
                var marker = piece.Find(OutsidePrefix + piece.name);
                if (marker == null)
                {
                    values.Configure(cutRoot);
                }
                else
                {
                    // The marker lies on the back face, and its Blender +Y points out of the room.
                    values.Configure(cutRoot, piece.InverseTransformPoint(marker.position),
                        piece.InverseTransformDirection(StaticModelParts.PlusYOf(marker)).normalized);
                    UnityEngine.Object.DestroyImmediate(marker.gameObject);
                }

                if (!values.TryValidate(out var error))
                {
                    return error;
                }
            }

            return string.Empty;
        }
    }
}
