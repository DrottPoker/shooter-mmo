using System;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Editor.Actors;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Editor
{
    // Actor spawns belong to Spawn Authoring. Only the player's start belongs to world.json.
    public static class WorldBuilderSpawns
    {
        public static string WorldId(Scene scene)
        {
            var authors = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<WorldCollisionAuthoring>(true)).ToArray();
            if (authors.Length != 1 || string.IsNullOrEmpty(scene.path) || !authors[0].isActiveAndEnabled)
            {
                throw new InvalidOperationException("Open a saved World scene with one active World Collision Authoring component.");
            }

            var id = authors[0].WorldId;
            var group = AddressableAssetSettingsDefaultObject.Settings?.FindGroup(ClientAddressablesLayout.WorldScenesGroup);
            if (group == null || !group.entries.Any(entry => entry.AssetPath == scene.path)
                || DevelopmentWorldBuilder.LoadManifest(id).clientSceneName != scene.name)
            {
                throw new InvalidOperationException("The active scene must be the registered World scene for " + id + ".");
            }

            return id;
        }

        public static WorldActorSpawnAuthoringWindow OpenActors(Scene scene)
        {
            RequireActive(scene);
            return WorldActorSpawnAuthoringWindow.OpenFor(WorldId(scene), scene.name);
        }

        public static void PlaceActor(Scene scene, WorldActorSpawnEntryKind kind, string actorId, Vector3 position, float yaw)
        {
            RequireActive(scene);
            WorldActorSpawnAuthoringWindow.OpenFor(WorldId(scene), scene.name, false).Place(kind, position, actorId, yaw);
        }

        public static bool SetPlayerStart(Scene scene, Vector3 position, float yaw, Func<string, bool> confirm)
        {
            RequireActive(scene);
            var id = WorldId(scene);
            var marker = scene.GetRootGameObjects().SingleOrDefault(root => root.name == "Gameplay")?.transform.Find("PlayerSpawn");
            if (marker == null)
            {
                throw new InvalidOperationException("This World has no Gameplay/PlayerSpawn marker.");
            }

            var path = Path.Combine(ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), id),
                WorldManifestFormat.FileName);
            var original = File.ReadAllText(path);
            var text = WithPlayerStart(original, position, yaw);
            var target = JsonUtility.FromJson<WorldManifestDocument>(text).spawn;
            if (!confirm("Move the player start of " + id + " to " + new Vector3(target.x, target.y, target.z).ToString("F3")
                + " at " + target.yawDegrees + " degrees? This writes world.json immediately and moves the scene marker. "
                + "Unity Undo cannot undo the file change. Save the scene afterwards."))
            {
                return false;
            }

            RequireActive(scene);
            if (File.ReadAllText(path) != original)
            {
                throw new InvalidOperationException("world.json changed during the preview. Check it and place again.");
            }

            if (text != original)
            {
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, text, new UTF8Encoding(false));
                    File.Replace(temporary, path, null);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }

            marker.SetPositionAndRotation(new Vector3(target.x, target.y, target.z), Quaternion.Euler(0f, target.yawDegrees, 0f));
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = marker.gameObject;
            return true;
        }

        internal static string WithPlayerStart(string original, Vector3 position, float yaw)
        {
            var tree = UndergroundRoomJson.Parse(original);
            var spawn = tree.Get("spawn") ?? throw new InvalidDataException("Missing spawn in world.json.");
            spawn.Set("x", UndergroundRoomJson.Number(position.x));
            spawn.Set("y", UndergroundRoomJson.Number(position.y));
            spawn.Set("z", UndergroundRoomJson.Number(position.z));
            spawn.Set("yawDegrees", UndergroundRoomJson.Number(yaw));
            var text = tree.Write();
            if (original.Contains("\r\n"))
            {
                text = text.Replace("\n", "\r\n");
            }

            WorldManifestValidator.Validate(JsonUtility.FromJson<WorldManifestDocument>(text));
            return text + original.Substring(original.TrimEnd().Length);
        }

        private static void RequireActive(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene != SceneManager.GetActiveScene())
            {
                throw new InvalidOperationException("Work in the active World in Edit Mode.");
            }
        }
    }
}
