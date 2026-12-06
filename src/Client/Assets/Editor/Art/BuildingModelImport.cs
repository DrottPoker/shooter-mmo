using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The import step of a building, a static model below Assets/Art/Models/Buildings that follows
    // the building rules of docs/ART_PIPELINE.md: its collider proxies become colliders without a
    // renderer, its Light_<Name> objects get the point lights of its export record, its footprints
    // are read and removed, and the model root gets a BuildingCutaway configured from its storeys,
    // their walls, and the triangles of their own mesh colliders. ArtModelImportRules runs it
    // after the model imported.
    public static class BuildingModelImport
    {
        public const string BoxPrefix = "Col_Box_";
        public const string MeshPrefix = "Col_Mesh_";
        public const string LightPrefix = "Light_";
        public const string UpperSuffix = "_Upper";

        private static readonly Regex StoreyPattern = new Regex(@"^Storey_(0|[1-9][0-9]*)_", RegexOptions.CultureInvariant);
        private static readonly Regex FootprintPattern = new Regex(@"^Footprint_(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant);
        private static readonly Regex WallPattern = new Regex(@"^(Wall|Partition)_(0|[1-9][0-9]*)_", RegexOptions.CultureInvariant);

        // Turns the imported hierarchy below the model root into a building that collides, shines,
        // and opens. Returns an empty string, or what keeps it from being one.
        public static string Apply(GameObject modelRoot, IReadOnlyList<ArtLightRecord> lights)
        {
            var model = modelRoot.transform;
            var lightError = AddLights(model, lights);
            if (lightError.Length > 0)
            {
                return lightError;
            }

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

            var root = model.childCount == 1 ? model.GetChild(0) : null;
            if (root == null)
            {
                return "A building has one root object, the empty at its origin.";
            }

            var storeys = new List<(int Number, Transform Root)>();
            foreach (Transform child in root)
            {
                var match = StoreyPattern.Match(child.name);
                if (match.Success)
                {
                    storeys.Add((int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), child));
                }
            }

            var configured = storeys
                .OrderBy(storey => storey.Number)
                .Select(storey => Storey(model, storey.Number, storey.Root))
                .ToArray();
            var cutaway = modelRoot.AddComponent<BuildingCutaway>();
            cutaway.Configure(configured);
            return cutaway.TryValidate(out var error) ? string.Empty : error;
        }

        // A storey from its floor height, its footprint, which is then removed, and its walls, all
        // in the model root's space.
        private static BuildingCutawayStorey Storey(Transform model, int number, Transform storey)
        {
            var footprint = new List<Vector2>();
            var walls = new List<BuildingCutawayWall>();
            foreach (var child in storey.Cast<Transform>().ToArray())
            {
                var footprintMatch = FootprintPattern.Match(child.name);
                if (footprintMatch.Success && footprintMatch.Groups[1].Value == number.ToString(System.Globalization.CultureInfo.InvariantCulture))
                {
                    var mesh = MeshOf(child);
                    var vertices = mesh.vertices;
                    foreach (var index in mesh.triangles)
                    {
                        var point = model.InverseTransformPoint(child.TransformPoint(vertices[index]));
                        footprint.Add(new Vector2(point.x, point.z));
                    }

                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                    continue;
                }

                var wallMatch = WallPattern.Match(child.name);
                var cutRoot = wallMatch.Success ? child.Find(child.name + UpperSuffix) : null;
                if (cutRoot == null)
                {
                    continue;
                }

                // An outer wall's origin lies on its outer face, and its Blender +Y points out.
                walls.Add(wallMatch.Groups[1].Value == "Wall"
                    ? new BuildingCutawayWall(cutRoot, model.InverseTransformPoint(child.position),
                        model.InverseTransformDirection(OutwardOf(child)).normalized)
                    : new BuildingCutawayWall(cutRoot));
            }

            return new BuildingCutawayStorey(
                storey,
                model.InverseTransformPoint(storey.position).y,
                footprint.ToArray(),
                walls.ToArray(),
                ColliderTriangles(model, storey, walls));
        }

        // The triangles of the storey's own mesh colliders, enabled, solid, and below no wall's
        // cut root, in the model root's space, in the order of the hierarchy and of each mesh.
        // The mesh is readable here, unlike at runtime.
        private static Vector3[] ColliderTriangles(Transform model, Transform storey, List<BuildingCutawayWall> walls)
        {
            var triangles = new List<Vector3>();
            foreach (var collider in storey.GetComponentsInChildren<MeshCollider>(true))
            {
                var transform = collider.transform;
                if (!collider.enabled
                    || collider.isTrigger
                    || collider.sharedMesh == null
                    || walls.Any(wall => transform.IsChildOf(wall.CutRoot)))
                {
                    continue;
                }

                var vertices = collider.sharedMesh.vertices;
                foreach (var index in collider.sharedMesh.triangles)
                {
                    triangles.Add(model.InverseTransformPoint(transform.TransformPoint(vertices[index])));
                }
            }

            return triangles.ToArray();
        }

        // Gives every Light_<Name> object the realtime point light of its record. The importer makes
        // the Light from the FBX, but Blender's light carries watts, which mean nothing to URP, so
        // every value is set from the record. Returns an empty string, or the object without a
        // record or the record without an object.
        private static string AddLights(Transform model, IReadOnlyList<ArtLightRecord> lights)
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
                    return transform.name + " has no record in the export's lights; export the building again.";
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
        public static Vector3 OutwardOf(Transform wall)
        {
            return wall.forward;
        }

        private static Mesh MeshOf(Transform transform)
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
