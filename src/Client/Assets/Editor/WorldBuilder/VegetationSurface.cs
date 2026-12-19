using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // Read the same linear paint mask as Painted Ground, without enabling runtime Read/Write.
    internal sealed class VegetationSurface : IDisposable
    {
        private readonly WorldBuilderPlacement.SurfaceProjection projection;
        private readonly WaterSurfaces water;
        private readonly List<MeshRenderer> roads = new List<MeshRenderer>();
        private readonly Dictionary<Texture2D, Texture2D> masks = new Dictionary<Texture2D, Texture2D>();
        private readonly VegetationBrush brush;

        public VegetationSurface(Scene scene, VegetationBrush brush, Bounds area)
        {
            this.brush = brush;
            projection = new WorldBuilderPlacement.SurfaceProjection(scene, 0f);
            if (brush.avoidWater)
            {
                water = new WaterSurfaces(WorldBuilder.WaterBodies(scene).Where(body =>
                    !body.TryGetComponent<MeshRenderer>(out var renderer) || renderer.bounds.Intersects(area)), includeStill: true);
            }

            if (brush.avoidRoads || brush.followGround)
            {
                foreach (var renderer in WorldBuilder.Shapes<MeshRenderer>(scene))
                {
                    if (!renderer.enabled || !renderer.bounds.Intersects(area))
                    {
                        continue;
                    }

                    var material = renderer.sharedMaterial;
                    if ((material != null && material.shader.name == "Mmorpg/Painted Ground")
                        || (renderer.transform.parent != null && renderer.transform.parent.name == "Roads"))
                    {
                        roads.Add(renderer);
                    }
                }
            }
        }

        public bool Project(Vector3 sample, out Vector3 point, out Color tint, out bool onTerrain)
        {
            tint = Color.white;
            if (!projection.TryProject(sample, out point, out onTerrain) || Mathf.Abs(point.y - sample.y) > brush.radius + 1f
                || (water != null && water.Covers(point)))
            {
                return false;
            }

            foreach (var road in roads)
            {
                var bounds = road.bounds;
                if (Mathf.Abs(bounds.max.y - point.y) > 0.1f)
                {
                    continue;
                }

                var local = road.transform.InverseTransformPoint(point);
                if (Mathf.Abs(local.x) > 0.5f || Mathf.Abs(local.z) > 0.5f)
                {
                    continue;
                }

                var material = road.sharedMaterial;
                if (material == null || material.shader.name != "Mmorpg/Painted Ground")
                {
                    return !brush.avoidRoads;
                }

                var paint = Mask(material).GetPixelBilinear(0.5f - local.x, 0.5f - local.z);
                if (brush.avoidRoads && paint.a > 0.2f && Mathf.Max(paint.r, paint.b) > 0.36f)
                {
                    return false;
                }

                tint = Color.Lerp(Color.white, material.GetColor("_GrassTint"), paint.a);
            }

            return true;
        }

        // Follow sculpting after the terrain carver has finished. Leave plants on bridges alone.
        public static bool FollowTerrain(Scene scene)
        {
            var changed = false;
            var patches = WorldBuilder.Shapes<VegetationPatch>(scene);
            if (patches.Count == 0)
            {
                return false;
            }

            foreach (var terrain in WorldBuilderAssets.TerrainsOf(scene).Where(tile => tile.isActiveAndEnabled))
            {
                var origin = terrain.GetPosition();
                var size = terrain.terrainData.size;
                var area = new Rect(origin.x, origin.z, size.x, size.z);
                foreach (var patch in patches)
                {
                    const int side = VegetationPatch.Size;
                    var key = patch.Tile;
                    if (!area.Overlaps(new Rect(key.x * side, key.y * side, side, side)))
                    {
                        continue;
                    }

                    var plants = patch.Plants;
                    var moved = false;
                    for (var i = 0; i < plants.Length; i++)
                    {
                        var point = plants[i].root;
                        if (!plants[i].onTerrain || !area.Contains(WorldBuilderGeometry.Planar(point)))
                        {
                            continue;
                        }

                        var y = terrain.SampleHeight(point) + origin.y;
                        if (Mathf.Abs(y - point.y) > 0.001f)
                        {
                            plants[i].root.y = y;
                            moved = true;
                        }
                    }

                    if (moved)
                    {
                        patch.SetPlants(plants);
                        EditorUtility.SetDirty(patch);
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private Texture2D Mask(Material material)
        {
            var control = material.GetTexture("_Control") as Texture2D;
            if (control == null)
            {
                throw new InvalidOperationException("Painted ground needs a control texture.");
            }

            if (control.isReadable)
            {
                return control;
            }

            if (!masks.TryGetValue(control, out var copy))
            {
                var bytes = File.ReadAllBytes(AssetDatabase.GetAssetPath(control));
                copy = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
                masks.Add(control, copy);
                if (!copy.LoadImage(bytes))
                {
                    throw new InvalidOperationException("Cannot read the painted ground control texture.");
                }
            }

            return copy;
        }

        public void Dispose()
        {
            foreach (var mask in masks.Values)
            {
                Object.DestroyImmediate(mask);
            }
        }
    }
}
