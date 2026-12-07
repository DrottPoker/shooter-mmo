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
    // after the model imported. The colliders and lights are StaticModelParts', which an
    // underground room's import shares.
    public static class BuildingModelImport
    {
        public const string BoxPrefix = StaticModelParts.BoxPrefix;
        public const string MeshPrefix = StaticModelParts.MeshPrefix;
        public const string LightPrefix = StaticModelParts.LightPrefix;
        public const string UpperSuffix = "_Upper";

        private static readonly Regex StoreyPattern = new Regex(@"^Storey_(0|[1-9][0-9]*)_", RegexOptions.CultureInvariant);
        private static readonly Regex FootprintPattern = new Regex(@"^Footprint_(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant);
        private static readonly Regex WallPattern = new Regex(@"^(Wall|Partition)_(0|[1-9][0-9]*)_", RegexOptions.CultureInvariant);

        // Turns the imported hierarchy below the model root into a building that collides, shines,
        // and opens. Returns an empty string, or what keeps it from being one.
        public static string Apply(GameObject modelRoot, IReadOnlyList<ArtLightRecord> lights)
        {
            var model = modelRoot.transform;
            var lightError = StaticModelParts.AddLights(model, lights, "building");
            if (lightError.Length > 0)
            {
                return lightError;
            }

            StaticModelParts.AddColliders(model);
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
                    var mesh = StaticModelParts.MeshOf(child);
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

        // The world direction of an outer wall's Blender +Y, out of the building.
        public static Vector3 OutwardOf(Transform wall)
        {
            return StaticModelParts.PlusYOf(wall);
        }
    }
}
