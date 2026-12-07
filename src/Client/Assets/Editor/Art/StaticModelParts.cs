using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The parts that the imports of a building and of an underground room share: collider proxies
    // become colliders without a renderer, and Light_<Name> objects get the point lights of the
    // export record; see docs/ART_PIPELINE.md, Buildings and Underground Rooms.
    public static class StaticModelParts
    {
        public const string BoxPrefix = "Col_Box_";
        public const string MeshPrefix = "Col_Mesh_";
        public const string LightPrefix = "Light_";

        // Gives every Col_Box_<Name> object a BoxCollider from its mesh's bounds and every
        // Col_Mesh_<Name> object a non-convex MeshCollider of its mesh, and removes their renderers.
        public static void AddColliders(Transform model)
        {
            foreach (var transform in model.GetComponentsInChildren<Transform>(true))
            {
                if (transform.name.StartsWith(BoxPrefix, StringComparison.Ordinal))
                {
                    // The proxy is a box in its own space, so its mesh's bounds are the box.
                    var bounds = MeshOf(transform).bounds;
                    var box = transform.gameObject.AddComponent<BoxCollider>();
                    box.center = bounds.center;
                    box.size = bounds.size;
                    RemoveDrawing(transform);
                }
                else if (transform.name.StartsWith(MeshPrefix, StringComparison.Ordinal))
                {
                    var collider = transform.gameObject.AddComponent<MeshCollider>();
                    collider.convex = false;
                    collider.sharedMesh = MeshOf(transform);
                    RemoveDrawing(transform);
                }
            }
        }

        // Gives every Light_<Name> object the realtime point light of its record. The importer makes
        // the Light from the FBX, but Blender's light carries watts, which mean nothing to URP, so
        // every value is set from the record. Returns an empty string, or the object without a
        // record or the record without an object; what names the model, such as "building", for
        // the advice to export it again.
        public static string AddLights(Transform model, IReadOnlyList<ArtLightRecord> lights, string what)
        {
            var records = new Dictionary<string, ArtLightRecord>(StringComparer.Ordinal);
            foreach (var record in lights ?? Array.Empty<ArtLightRecord>())
            {
                if (!records.TryAdd(record.name, record))
                {
                    return "The export record lists the light " + record.name + " twice.";
                }
            }

            var placed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var transform in model.GetComponentsInChildren<Transform>(true))
            {
                if (!transform.name.StartsWith(LightPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!records.TryGetValue(transform.name, out var record))
                {
                    return transform.name + " has no record in the export's lights; export the " + what + " again.";
                }

                if (!ColorUtility.TryParseHtmlString(record.color, out var color))
                {
                    return "The light " + record.name + " has no valid color.";
                }

                var light = transform.GetComponent<Light>();
                if (light == null)
                {
                    light = transform.gameObject.AddComponent<Light>();
                }

                light.type = LightType.Point;
                light.useColorTemperature = false;
                light.color = color;
                light.intensity = record.intensity;
                light.range = record.range;
                light.shadows = LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Realtime;
                light.renderMode = LightRenderMode.Auto;
                placed.Add(transform.name);
            }

            var missing = records.Keys.Where(name => !placed.Contains(name)).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            return missing.Length == 0
                ? string.Empty
                : "The export's lights " + string.Join(", ", missing) + " have no object in the model.";
        }

        // The world direction of a wall's Blender +Y, which the baked axis conversion makes its
        // local +Z; BuildingModelImportTests holds it to walls whose direction is known.
        public static Vector3 PlusYOf(Transform wall)
        {
            return wall.forward;
        }

        public static Mesh MeshOf(Transform transform)
        {
            var filter = transform.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
            {
                throw new InvalidOperationException(transform.name + " has no mesh.");
            }

            return filter.sharedMesh;
        }

        private static void RemoveDrawing(Transform transform)
        {
            UnityEngine.Object.DestroyImmediate(transform.GetComponent<MeshRenderer>());
            UnityEngine.Object.DestroyImmediate(transform.GetComponent<MeshFilter>());
        }
    }
}
