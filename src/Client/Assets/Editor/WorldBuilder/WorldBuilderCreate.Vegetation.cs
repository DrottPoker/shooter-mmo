using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Mmorpg.Client.Editor.WorldBuilderGeometry;

namespace Mmorpg.Client.Editor
{
    public static partial class WorldBuilderCreate
    {
        internal const string VegetationMaterial = "Assets/Art/Ground/M_Vegetation.mat";

        // The entire drag joins the caller's Undo group. Compute changes before touching the scene.
        public static int PaintVegetation(Scene scene, IReadOnlyList<Vector3> path, VegetationBrush brush, bool erase = false)
        {
            if (path == null || path.Count == 0 || path.Any(p => !Finite(p) || p.sqrMagnitude > 1e12f))
            {
                throw new ArgumentException("Choose a finite vegetation stroke inside the World.");
            }

            brush.Validate();
            var material = AssetDatabase.LoadAssetAtPath<Material>(VegetationMaterial);
            if (material == null)
            {
                throw new InvalidOperationException("Missing " + VegetationMaterial);
            }

            var area = new Bounds(path[0], Vector3.zero);
            foreach (var point in path)
            {
                area.Encapsulate(point);
            }

            area.Expand(brush.radius * 2f + 2f);
            var field = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<VegetationField>(true)).SingleOrDefault();
            var existing = new Dictionary<Vector2Int, VegetationPatch>();
            if (field != null)
            {
                if (!field.isActiveAndEnabled)
                {
                    throw new InvalidOperationException("Enable the Vegetation group before painting.");
                }

                foreach (var patch in field.GetComponentsInChildren<VegetationPatch>(true))
                {
                    existing.Add(patch.Tile, patch);
                }
            }

            var edits = new Dictionary<Vector2Int, Dictionary<int, VegetationPlant>>();
            // Patches are stored in slot order. Visit old fill even when thinning to zero.
            var includeFill = brush.shortFill > 0f || existing.Values.Any(p => p.Plants.Length > 0 && p.Plants[^1].IsShortFill);
            var visited = new HashSet<Vector3Int>();
            using (var surface = erase ? null : new VegetationSurface(scene, brush, area))
            {
                for (var i = 0; i < Mathf.Max(1, path.Count - 1); i++)
                {
                    var start = path[i];
                    var end = path[Mathf.Min(i + 1, path.Count - 1)];
                    var from = Planar(start);
                    var to = Planar(end);
                    var extent = Vector2.one * brush.radius;
                    var first = Vector2Int.FloorToInt((Vector2.Min(from, to) - extent) / VegetationBrush.Step);
                    var last = Vector2Int.FloorToInt((Vector2.Max(from, to) + extent) / VegetationBrush.Step);
                    if ((long)(last.x - first.x + 1) * (last.y - first.y + 1) > 1000000)
                    {
                        throw new ArgumentException("Split this vegetation stroke into shorter sections.");
                    }

                    for (var z = first.y; z <= last.y; z++)
                    {
                        for (var x = first.x; x <= last.x; x++)
                        {
                            if (brush.layer != VegetationLayer.Flowers)
                            {
                                Sample(x, z, 0);
                                if (includeFill)
                                {
                                    for (var sample = 2; sample < 6; sample++)
                                    {
                                        Sample(x, z, sample);
                                    }
                                }
                            }

                            if (brush.layer != VegetationLayer.Grass)
                            {
                                Sample(x, z, 1);
                            }
                        }
                    }

                    void Sample(int x, int z, int sample)
                    {
                        var id = new Vector3Int(x, sample, z);
                        if (visited.Contains(id))
                        {
                            return;
                        }

                        var candidate = VegetationBrush.Candidate(x, z, sample, out var random);
                        var distance = DistanceToSegment(from, to, Planar(candidate));
                        if (distance > brush.radius)
                        {
                            return;
                        }

                        var inner = brush.hardness * brush.radius;
                        var coverage = distance <= inner ? 1f : Smooth01((brush.radius - distance) / (brush.radius - inner));
                        if (random.NextFloat() >= coverage)
                        {
                            return;
                        }

                        visited.Add(id);
                        var tile = VegetationField.Tile(candidate);
                        const int count = VegetationPatch.Cells;
                        var cell = (z - tile.y * count) * count + x - tile.x * count;
                        var slot = sample < 2 ? cell * 2 + sample : VegetationPatch.FillStart + cell * 4 + sample - 2;
                        if (!edits.TryGetValue(tile, out var plants))
                        {
                            plants = existing.TryGetValue(tile, out var patch)
                                ? patch.Plants.ToDictionary(plant => plant.slot) : new Dictionary<int, VegetationPlant>();
                            edits.Add(tile, plants);
                        }

                        var occupied = plants.TryGetValue(slot, out var old);
                        if (occupied && !brush.Matches(old.kind))
                        {
                            return;
                        }

                        if (erase)
                        {
                            plants.Remove(slot);
                            return;
                        }

                        var flowers = sample == 1;
                        var density = flowers ? brush.flowerDensity : brush.density;
                        var keep = random.NextFloat() < (sample >= 2 ? density * brush.shortFill : density);
                        if (!keep && !occupied)
                        {
                            return;
                        }

                        var segment = to - from;
                        var along = Vector2.Dot(Planar(candidate) - from, segment) / Mathf.Max(0.0001f, segment.sqrMagnitude);
                        candidate.y = Mathf.Lerp(start.y, end.y, along);
                        if (surface.Project(candidate, out var root, out var tint, out var onTerrain))
                        {
                            if (!keep)
                            {
                                plants.Remove(slot);
                                return;
                            }

                            var plant = brush.Plant(root, slot, flowers, tint, random);
                            plant.onTerrain = onTerrain;
                            plants[slot] = plant;
                        }
                    }
                }
            }

            var changed = 0;
            foreach (var edit in edits)
            {
                var plants = edit.Value.Values.OrderBy(plant => plant.slot).ToArray();
                if (existing.TryGetValue(edit.Key, out var patch))
                {
                    if (plants.SequenceEqual(patch.Plants))
                    {
                        continue;
                    }

                    if (plants.Length == 0)
                    {
                        Undo.DestroyObjectImmediate(patch.gameObject);
                        changed++;
                        continue;
                    }

                    Undo.RecordObject(patch, "Paint vegetation");
                }
                else
                {
                    if (plants.Length == 0)
                    {
                        continue;
                    }

                    if (field == null)
                    {
                        var parent = Group(scene, "Vegetation");
                        parent.gameObject.isStatic = true;
                        field = Undo.AddComponent<VegetationField>(parent.gameObject);
                        Undo.RecordObject(field, "Set vegetation material");
                        field.Material = material;
                    }

                    var owner = new GameObject("Patch " + edit.Key.x + " " + edit.Key.y) { isStatic = true };
                    owner.transform.SetParent(field.transform, false);
                    owner.transform.position = new Vector3(edit.Key.x + 0.5f, 0f, edit.Key.y + 0.5f) * VegetationPatch.Size;
                    patch = owner.AddComponent<VegetationPatch>();
                    Undo.RegisterCreatedObjectUndo(owner, "Add vegetation patch");
                }

                patch.SetPlants(plants);
                EditorUtility.SetDirty(patch);
                changed++;
            }

            if (changed > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                Selection.activeGameObject = field.gameObject;
                SceneView.RepaintAll();
            }

            return changed;
        }
    }
}
