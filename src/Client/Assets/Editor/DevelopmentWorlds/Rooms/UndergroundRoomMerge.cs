using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // Draws what the cut of a finished room never hides, such as the bases of its walls, the dark
    // behind them, its banks and its props, with few renderers. Their meshes become one per square
    // of the room and shadow mode, and their objects stay only where they hold a collider or a
    // light. A square that more lights reach than the light rule allows is halved until the rule
    // holds, so everything is lit as before. A piece that the cut hides fades by itself and stays
    // apart.
    internal static class UndergroundRoomMerge
    {
        public const string Part = "Merged_";

        // Holds many pieces and still leaves most of a cave outside the view.
        private const float SquareSize = 16f;

        public static void Merge(Transform group, string meshPath)
        {
            var cuts = new HashSet<Transform>(group.GetComponent<RoomCutaway>().Pieces.Select(piece => piece.CutRoot));
            var lights = group.GetComponentsInChildren<Light>(true);
            var numbers = new Dictionary<(int X, int Z), int>();
            var renderers = group.GetComponentsInChildren<MeshRenderer>(true).Where(renderer => Stands(renderer, group, cuts)).ToArray();
            foreach (var parts in renderers
                .GroupBy(renderer => (Square: Square(group.InverseTransformPoint(renderer.bounds.center)),
                    renderer.shadowCastingMode, renderer.receiveShadows, Unlit: UndergroundRoomBuilder.IsUnlit(renderer)))
                .SelectMany(alike => Split(alike.ToList(), alike.Key.Unlit ? Array.Empty<Light>() : lights)
                    .Select(list => (alike.Key.Square, List: list)))
                .ToArray())
            {
                numbers.TryGetValue(parts.Square, out var number);
                numbers[parts.Square] = number + 1;
                var name = Part + string.Join("_", new[] { parts.Square.X, parts.Square.Z, number }
                    .Select(value => value.ToString(CultureInfo.InvariantCulture)));
                Draw(group, group.name + name, meshPath + name + ".asset", parts.List);
            }
        }

        // Only plain drawn objects merge. Water has shaders of its own, and an object with a
        // script, an animation or a light may move or be looked up.
        private static bool Stands(MeshRenderer renderer, Transform group, HashSet<Transform> cuts)
        {
            if (!renderer.enabled || (UndergroundRoomBuilder.TakesNoRoomLight(renderer) && !UndergroundRoomBuilder.IsUnlit(renderer)))
            {
                return false;
            }

            for (var current = renderer.transform; current != group; current = current.parent)
            {
                if (cuts.Contains(current) || current.GetComponents<Component>().Any(component => !IsPlain(component)))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsPlain(Component component)
        {
            return component is Transform || component is MeshFilter || component is MeshRenderer || component is Collider;
        }

        private static (int X, int Z) Square(Vector3 center)
        {
            return (Mathf.FloorToInt(center.x / SquareSize), Mathf.FloorToInt(center.z / SquareSize));
        }

        private static IEnumerable<List<MeshRenderer>> Split(List<MeshRenderer> parts, Light[] lights)
        {
            var bounds = parts[0].bounds;
            foreach (var part in parts)
            {
                bounds.Encapsulate(part.bounds);
            }

            if (parts.Count == 1 || lights.Count(light => UndergroundRoomBuilder.Reaches(light, bounds)) <= DevelopmentWorld2Builder.MaximumLightsPerPiece)
            {
                return new[] { parts };
            }

            var axis = bounds.size.x > bounds.size.z ? 0 : 2;
            var ordered = parts.OrderBy(part => part.bounds.center[axis]).ToList();
            var half = ordered.Count / 2;
            return Split(ordered.GetRange(0, half), lights).Concat(Split(ordered.GetRange(half, ordered.Count - half), lights));
        }

        private static void Draw(Transform group, string name, string path, List<MeshRenderer> parts)
        {
            var materials = parts.SelectMany(part => part.sharedMaterials).Distinct()
                .OrderBy(AssetDatabase.GetAssetPath, StringComparer.Ordinal).ToArray();
            var merged = new MergedMesh(materials.Length);
            foreach (var part in parts)
            {
                var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                merged.Add(mesh, group.worldToLocalMatrix * part.transform.localToWorldMatrix,
                    part.sharedMaterials.Select(material => Array.IndexOf(materials, material)).ToArray());

                // Made for the merge only, such as the floor's.
                if (!AssetDatabase.Contains(mesh))
                {
                    Object.DestroyImmediate(mesh);
                }
            }

            var renderer = BuiltMeshes.AddFloorObject(group, name, Vector3.zero, merged.CreateOrUpdate(path), materials);
            renderer.shadowCastingMode = parts[0].shadowCastingMode;
            renderer.receiveShadows = parts[0].receiveShadows;
            foreach (var part in parts)
            {
                Strip(part, group);
            }
        }

        // Removes the drawing, and then every object that nothing is left of.
        private static void Strip(MeshRenderer renderer, Transform group)
        {
            var current = renderer.transform;
            Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(current.GetComponent<MeshFilter>());
            while (current != group && current.childCount == 0 && current.GetComponents<Component>().Length == 1)
            {
                var empty = current.gameObject;
                current = current.parent;
                Object.DestroyImmediate(empty);
            }
        }
    }
}
