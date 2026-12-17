using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    public enum WorldProp
    {
        Tree,
        Rock,
        Crate,
        Prefab
    }

    // These are also the entry points for building by script. Each addition joins the caller's undo group.
    public static partial class WorldBuilderCreate
    {
        public const int TileSize = 128;
        public const string PropGroupName = "Props";
        private const string LandGroupName = "Landscape";
        private const string LayerFolder = "Assets/Art/Terrain/DevelopmentWorld2/TL_DevelopmentWorld2_";

        public static TerrainStroke AddStroke(Scene scene, IReadOnlyList<Vector3> path, float radius,
            float height, float hardness = 0.25f, bool level = false)
        {
            if (path == null || path.Count == 0 || !float.IsFinite(radius) || radius < 0.5f
                || !float.IsFinite(height) || !(hardness >= 0f && hardness <= 1f)
                || path.Any(point => !Finite(point)))
            {
                throw new ArgumentException("Supply a finite stroke with at least one point, radius >= 0.5 and hardness from 0 to 1.");
            }

            var parent = Group(scene, LandGroupName);
            var name = level ? "Level" : height < 0f ? "Lower" : "Raise";
            var owner = new GameObject(GameObjectUtility.GetUniqueNameForSibling(parent, name));
            owner.transform.SetParent(parent, false);
            owner.transform.position = path[0];
            var stroke = owner.AddComponent<TerrainStroke>();
            var serialized = new SerializedObject(stroke);
            serialized.FindProperty("radius").floatValue = radius;
            serialized.FindProperty("height").floatValue = height;
            serialized.FindProperty("hardness").floatValue = hardness;
            serialized.FindProperty("level").boolValue = level;
            var points = serialized.FindProperty("points");
            points.arraySize = path.Count;
            for (var index = 0; index < path.Count; index++)
            {
                points.GetArrayElementAtIndex(index).vector2Value =
                    WorldBuilderGeometry.Planar(owner.transform.InverseTransformPoint(path[index]));
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            Undo.RegisterCreatedObjectUndo(owner, name + " Terrain");
            Selection.activeGameObject = owner;
            WorldBuilder.Rebuild(scene);
            return stroke;
        }

        public static Vector3 TileCenter(Vector3 point)
        {
            return new Vector3(Mathf.Floor((point.x / TileSize) + 0.5f) * TileSize, point.y,
                Mathf.Floor((point.z / TileSize) + 0.5f) * TileSize);
        }

        public static Terrain AddTile(Scene scene, Vector3 point)
        {
            if (string.IsNullOrEmpty(scene.path) || !Finite(point))
            {
                throw new InvalidOperationException("Save the scene and choose a finite tile position first.");
            }

            var center = TileCenter(point);
            var origin = center - new Vector3(TileSize / 2f, 16f, TileSize / 2f);
            var area = new Rect(origin.x, origin.z, TileSize, TileSize);
            foreach (var other in WorldBuilderAssets.TerrainsOf(scene))
            {
                var size = other.terrainData.size;
                var position = other.GetPosition();
                if (area.Overlaps(new Rect(position.x, position.z, size.x, size.z)))
                {
                    throw new InvalidOperationException("This tile overlaps " + other.name + ". Choose an empty tile.");
                }
            }

            var name = "Tile " + (int)(center.x / TileSize) + " " + (int)(center.z / TileSize);
            var folder = WorldBuilderAssets.DefaultDirectory(scene);
            WorldBuilderAssets.EnsureFolder(folder);
            // Let Unity create the alpha textures as subassets of the saved terrain.
            var data = new TerrainData();
            AssetDatabase.CreateAsset(data, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + ".asset"));
            data.heightmapResolution = TileSize + 1;
            data.alphamapResolution = TileSize;
            data.size = new Vector3(TileSize, 64f, TileSize);
            data.terrainLayers = new[] { Layer("Grass"), Layer("Sand") };
            var heights = new float[TileSize + 1, TileSize + 1];
            for (var z = 0; z <= TileSize; z++)
            {
                for (var x = 0; x <= TileSize; x++)
                {
                    heights[z, x] = 0.25f;
                }
            }

            data.SetHeights(0, 0, heights);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            var owner = Terrain.CreateTerrainGameObject(data);
            owner.transform.SetParent(Group(scene, LandGroupName), false);
            owner.name = GameObjectUtility.GetUniqueNameForSibling(owner.transform.parent, name);
            owner.transform.position = origin;
            var terrain = owner.GetComponent<Terrain>();
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                terrain.materialTemplate = GraphicsSettings.currentRenderPipeline.defaultTerrainMaterial;
            }

            var shaped = new SerializedObject(owner.AddComponent<WorldBuilderTerrain>());
            shaped.FindProperty("bedLayer").objectReferenceValue = Layer("Sand");
            shaped.ApplyModifiedPropertiesWithoutUndo();
            Undo.RegisterCreatedObjectUndo(owner, "Add Terrain Tile");
            Selection.activeGameObject = owner;
            WorldBuilder.Rebuild(scene);
            return terrain;
        }

        public static GameObject AddProp(Scene scene, WorldProp kind, Vector3 point, float yaw = 0f,
            float scale = 1f, GameObject prefab = null)
        {
            if (!Finite(point) || !float.IsFinite(yaw) || !float.IsFinite(scale) || scale <= 0f
                || !Enum.IsDefined(typeof(WorldProp), kind))
            {
                throw new ArgumentException("Choose a prop, a finite position and rotation, and a positive scale.");
            }

            if (kind == WorldProp.Prefab && (prefab == null || !PrefabUtility.IsPartOfPrefabAsset(prefab)
                || prefab.transform.parent != null))
            {
                throw new ArgumentException("Choose a prefab or model root from the Project window.");
            }

            var parent = Group(scene, PropGroupName);
            var name = GameObjectUtility.GetUniqueNameForSibling(parent, kind == WorldProp.Prefab ? prefab.name : kind.ToString());
            var owner = kind == WorldProp.Prefab ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent) : new GameObject(name);
            if (kind != WorldProp.Prefab)
            {
                owner.transform.SetParent(parent, false);
                owner.isStatic = true;
                switch (kind)
                {
                    case WorldProp.Tree:
                        Box(owner, "Trunk", 2.5f, new Vector3(0.8f, 5f, 0.8f), "Trunk");
                        Box(owner, "Crown", 6f, new Vector3(4f, 3f, 4f), "Foliage", false);
                        break;
                    case WorldProp.Rock:
                        Box(owner, "Boulder", 0.8f, new Vector3(2f, 1.6f, 1.6f), "Rock");
                        break;
                    case WorldProp.Crate:
                        Box(owner, "Box", 0.5f, Vector3.one, "Traversal");
                        break;
                }

                var box = owner.GetComponentInChildren<BoxCollider>();
                var size = Vector3.Scale(box.size, box.transform.lossyScale) * scale;
                if (Mathf.Max(size.x, size.z) <= 6f)
                {
                    owner.AddComponent<CameraPassable>();
                }
            }

            owner.name = name;
            owner.transform.position = point;
            owner.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * owner.transform.localRotation;
            owner.transform.localScale *= scale;
            if (kind == WorldProp.Prefab)
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
                PrefabUtility.RecordPrefabInstancePropertyModifications(owner.transform);
            }

            Undo.RegisterCreatedObjectUndo(owner, "Place " + name);
            Selection.activeGameObject = owner;
            return owner;
        }

        private static bool Finite(Vector3 point)
        {
            return float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z);
        }

        private static TerrainLayer Layer(string name)
        {
            return AssetDatabase.LoadAssetAtPath<TerrainLayer>(LayerFolder + name + ".terrainlayer");
        }

        private static void Box(GameObject owner, string name, float y, Vector3 size, string material, bool solid = true)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.isStatic = true;
            box.transform.SetParent(owner.transform, false);
            box.transform.localPosition = Vector3.up * y;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                DevelopmentWorldPalette.MaterialDirectory + "/M_DevelopmentWorld_" + material + ".mat");
            if (!solid)
            {
                Object.DestroyImmediate(box.GetComponent<BoxCollider>());
            }
        }
    }
}
