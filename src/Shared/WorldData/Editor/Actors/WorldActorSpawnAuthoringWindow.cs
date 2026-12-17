using System;
using System.IO;
using System.Linq;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor.ContentTools;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.WorldData.Editor.Actors
{
    // Hosts the Spawn Authoring tool and draws its scene handles. The undo state is serialized
    // with the window, so unsaved edits and their undo history survive script reloads;
    // closing the window asks to save.
    public sealed class WorldActorSpawnAuthoringWindow : EditorWindow
    {
        public const string MenuPath = "MMORPG/Tools/Content/Spawn Authoring";

        [SerializeField]
        private ContentUndoState undoState;

        [SerializeField] private string worldId = WorldActorEditorPaths.DefaultWorldId;
        [SerializeField] private string sceneName;
        private WorldActorSpawnAuthoringView view;

        [MenuItem(MenuPath)]
        public static void Open()
        {
            var root = RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot());
            var active = SceneManager.GetActiveScene().name;
            var worlds = ContentLayout.ListWorldIds(ContentLayout.WorldsDirectory(root))
                .Select(id => JsonUtility.FromJson<WorldManifestDocument>(File.ReadAllText(
                    Path.Combine(ContentLayout.WorldDirectory(root, id), WorldManifestFormat.FileName)))).ToList();
            var matching = worlds.Where(world => world.clientSceneName == active).ToList();
            if (matching.Count > 1)
            {
                EditorUtility.DisplayDialog("Spawn Authoring", "Several Worlds use this scene. Open Spawns through World Builder to use the scene's authored World.", "OK");
                return;
            }

            var target = matching.SingleOrDefault() ?? worlds.Single(world => world.worldId == WorldActorEditorPaths.DefaultWorldId);
            OpenFor(target.worldId, target.clientSceneName);
        }

        // Keep each World's pending edits and undo history in its own window.
        public static WorldActorSpawnAuthoringWindow OpenFor(string worldId, string sceneName, bool focus = true)
        {
            var window = Resources.FindObjectsOfTypeAll<WorldActorSpawnAuthoringWindow>()
                .FirstOrDefault(candidate => candidate.worldId == worldId);
            if (window == null)
            {
                window = CreateInstance<WorldActorSpawnAuthoringWindow>();
                window.worldId = worldId;
            }

            if (!string.IsNullOrEmpty(sceneName))
            {
                window.sceneName = sceneName;
            }

            window.titleContent = new GUIContent("Spawns | " + worldId);
            window.minSize = new Vector2(900f, 600f);
            if (!window.hasFocus && (focus || window.view == null))
            {
                window.Show();
                window.Focus();
            }

            return window;
        }

        public void Place(WorldActorSpawnEntryKind kind, Vector3 position, string actorId, float yaw)
        {
            if (view == null || !MatchesScene() || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Open the matching World scene and Spawn Authoring in Edit Mode.");
            }

            if (view.Workspace == null)
            {
                view.Load(true);
            }

            if (view.Workspace == null)
            {
                throw new InvalidOperationException(view.StatusText);
            }

            view.AddEntry(kind, position, actorId, yaw);
        }

        public override void SaveChanges()
        {
            if (view != null && view.Save())
            {
                base.SaveChanges();
            }
        }

        private void CreateGUI()
        {
            if (!undoState)
            {
                undoState = ContentUndoState.Create("Spawn Authoring Edits");
            }

            saveChangesMessage = "Spawn Authoring has unsaved changes. Save and compile them before closing?";
            view = new WorldActorSpawnAuthoringView(
                new WorldActorEditorService(WorldActorEditorPaths.CreateDefault(worldId)),
                undoState, matchesScene: MatchesScene);
            view.UnsavedChangesChanged += () => hasUnsavedChanges = view != null && view.HasUnsavedChanges;
            rootVisualElement.Add(view);

            // The window paints before the content loads.
            rootVisualElement.schedule.Execute(() =>
            {
                if (view != null && view.Workspace == null)
                {
                    view.Load(true);
                }
            });
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGui;
            view?.Dispose();
            view = null;
            SceneView.RepaintAll();
        }

        private void OnDestroy()
        {
            if (undoState)
            {
                Undo.ClearUndo(undoState);
                DestroyImmediate(undoState);
            }
        }

        private void OnSceneGui(SceneView sceneView)
        {
            if (MatchesScene() && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                view?.DrawSceneGui();
            }
        }

        private bool MatchesScene()
        {
            return string.IsNullOrEmpty(sceneName) || SceneManager.GetActiveScene().name == sceneName;
        }
    }
}
