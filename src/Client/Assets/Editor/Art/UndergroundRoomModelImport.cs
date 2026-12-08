using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The import step of an underground room, a static model below Assets/Art/Models/Underground
    // that follows the rules of an underground room of docs/ART_PIPELINE.md: its collider proxies
    // become colliders without a renderer and its Light_<Name> objects get the point lights of its
    // export record, as a building's do. A room has no cutaway. ArtModelImportRules runs it after
    // the model imported.
    public static class UndergroundRoomModelImport
    {
        // Turns the imported hierarchy below the model root into a room that collides and shines.
        // Returns an empty string, or what keeps it from being one.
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
            return string.Empty;
        }
    }
}
