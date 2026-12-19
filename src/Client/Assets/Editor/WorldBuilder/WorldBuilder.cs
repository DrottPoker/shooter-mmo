using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Editor
{
    // The window, the collision bake and the development layouts share one scene rebuild.
    // Terrain strokes and water shapes can affect each other where they meet.
    public static class WorldBuilder
    {
        // After every rebuild: the scene, and whether anything changed.
        public static event System.Action<Scene, bool> Rebuilt;

        // Rebuilds what the shapes of the scene make. Returns whether anything changed, and marks
        // the scene dirty when it did.
        public static bool Rebuild(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            var water = WaterScene.Collect(scene);
            var changed = WaterBuilder.Build(water);
            changed |= TerrainCarver.Build(scene, WaterBed.Collect(scene, water));
            changed |= VegetationSurface.FollowTerrain(scene);
            if (changed && !EditorApplication.isPlaying && !EditorSceneManager.IsPreviewScene(scene))
            {
                EditorSceneManager.MarkSceneDirty(scene);
            }

            Rebuilt?.Invoke(scene, changed);
            return changed;
        }

        // Errors stop the collision bake. Warnings are shown in the window.
        public static List<WorldBuilderIssue> Validate(Scene scene)
        {
            var issues = WaterValidation.Validate(WaterBodies(scene));

            // What a shape that makes nothing lacks, exactly as the build sees it.
            foreach (var incomplete in WaterScene.Collect(scene).Incomplete)
            {
                issues.Add(new WorldBuilderIssue(incomplete.Key, incomplete.Value));
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var disabled in root.GetComponentsInChildren<WorldBuilderShape>(false).Where(shape => !shape.enabled))
                {
                    issues.Add(new WorldBuilderIssue(
                        disabled,
                        disabled is TerrainStroke ? "This stroke is disabled and leaves the ground unchanged."
                            : "The shape is disabled, so the World Builder builds nothing from it and what it made stays as it was.",
                        WorldBuilderIssueSeverity.Warning));
                }
            }

            foreach (var shape in Shapes<WorldBuilderShape>(scene))
            {
                var transform = shape.transform;
                var tilt = Quaternion.Angle(transform.rotation, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
                if (tilt > 0.01f || (transform.lossyScale - Vector3.one).sqrMagnitude > 0.000001f)
                {
                    issues.Add(new WorldBuilderIssue(
                        shape,
                        "A shape may only turn around the vertical axis and keeps a scale of 1.",
                        WorldBuilderIssueSeverity.Warning));
                }
            }

            var shared = WorldBuilderAssets.SharedTerrainData(scene);
            var terrains = WorldBuilderAssets.TerrainsOf(scene).Where(terrain => terrain.gameObject.activeInHierarchy).ToList();
            foreach (var brush in TerrainBrush.Collect(scene, issues))
            {
                var reached = terrains.Where(brush.Reaches).ToList();
                if (reached.Count == 0)
                {
                    issues.Add(new WorldBuilderIssue(brush.Stroke, "No terrain is within reach of this stroke.", WorldBuilderIssueSeverity.Warning));
                }

                foreach (var terrain in reached)
                {
                    if (shared.Contains(terrain.terrainData))
                    {
                        issues.Add(new WorldBuilderIssue(brush.Stroke, terrain.name + " shares terrain data. Give it its own data before sculpting."));
                    }
                    else if (terrain.TryGetComponent<WorldBuilderTerrain>(out var target) && !target.enabled)
                    {
                        issues.Add(new WorldBuilderIssue(target, "Enable World Builder Terrain to apply strokes.", WorldBuilderIssueSeverity.Warning));
                    }
                }
            }

            foreach (var shaped in Shapes<WorldBuilderTerrain>(scene))
            {
                var data = shaped.GetComponent<Terrain>().terrainData;
                if (data != null && shared.Contains(data))
                {
                    issues.Add(new WorldBuilderIssue(
                        shaped,
                        "Another terrain uses the terrain data " + data.name + " too, so the water cannot shape this terrain: "
                        + "each terrain would carve it at its own place. Give this terrain terrain data of its own, such as a copy."));
                }
            }

            var collisionRoot = Shapes<WorldCollisionAuthoring>(scene).Select(authoring => authoring.CollisionRoot).FirstOrDefault();
            if (collisionRoot != null)
            {
                foreach (var body in WaterBodies(scene).Where(body => !body.transform.IsChildOf(collisionRoot)))
                {
                    issues.Add(new WorldBuilderIssue(
                        body,
                        "The water lies outside the collision root " + collisionRoot.name
                        + ", so the collision bake leaves it out and nothing wades or swims in it.",
                        WorldBuilderIssueSeverity.Warning));
                }
            }

            foreach (var mesh in WorldBuilderAssets.UnusedMeshes(scene))
            {
                issues.Add(new WorldBuilderIssue(
                    mesh,
                    "No shape uses this mesh any more. Remove Unused Meshes moves it to the trash.",
                    WorldBuilderIssueSeverity.Warning));
            }

            return issues;
        }

        // Moves the meshes that the World Builder made for the scene, and that nothing uses any
        // more, to the trash. Returns how many it moved.
        public static int RemoveUnusedMeshes(Scene scene)
        {
            return WorldBuilderAssets.RemoveUnusedMeshes(scene);
        }

        public static List<WaterBody> WaterBodies(Scene scene)
        {
            return Shapes<WaterBody>(scene);
        }

        public static List<T> Shapes<T>(Scene scene)
            where T : Component
        {
            var found = new List<T>();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return found;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                found.AddRange(root.GetComponentsInChildren<T>(false)
                    .Where(component => !(component is Behaviour behaviour) || behaviour.enabled));
            }

            return found;
        }
    }
}
