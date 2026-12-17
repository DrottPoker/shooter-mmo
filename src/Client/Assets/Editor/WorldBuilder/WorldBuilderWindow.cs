using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Editor.ContentTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Editor
{
    // The active scene's palette, searchable objects and bake problems.
    public sealed class WorldBuilderWindow : EditorWindow
    {
        public const string MenuPath = "MMORPG/Tools/World Builder";

        private readonly List<Component> shapes = new List<Component>();
        private readonly List<WorldBuilderIssue> issues = new List<WorldBuilderIssue>();
        private Label sceneLabel;
        private WorldBuilderPlacement placement;
        [SerializeField] private WorldBuilderCaves caves = new WorldBuilderCaves();
        private ToolbarSearchField search;
        private Label count;
        private Button bakeButton;
        private Button removeUnusedButton;
        private ListView shapeList;
        private ListView issueList;
        private Label issueSummary;
        private bool refreshScheduled;

        [MenuItem(MenuPath)]
        public static void Open()
        {
            var window = GetWindow<WorldBuilderWindow>();
            window.titleContent = new GUIContent("World Builder");
            window.minSize = new Vector2(360f, 480f);
            window.Show();
        }

        private void OnEnable()
        {
            caves.Bind(dirty =>
            {
                hasUnsavedChanges = dirty;
                saveChangesMessage = "Apply the edited cave to its World before closing?";
            });
            Undo.undoRedoPerformed += caves.OnUndo;
            EditorApplication.hierarchyChanged += ScheduleRefresh;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            Selection.selectionChanged += UpdateButtons;
            WorldBuilderShape.Changed += OnShapeChanged;
            Undo.undoRedoPerformed += ScheduleRefresh;
            SceneView.duringSceneGui += DrawScene;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= caves.OnUndo;
            caves.Hide();
            EditorApplication.hierarchyChanged -= ScheduleRefresh;
            EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
            Selection.selectionChanged -= UpdateButtons;
            WorldBuilderShape.Changed -= OnShapeChanged;
            Undo.undoRedoPerformed -= ScheduleRefresh;
            SceneView.duringSceneGui -= DrawScene;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            placement?.Stop();
        }

        private void DrawScene(SceneView view)
        {
            if (caves.Visible)
            {
                caves.DrawScene(view);
            }
            else
            {
                placement?.DrawScene(view);
            }
        }

        public override void SaveChanges()
        {
            caves.Apply(false);
            base.SaveChanges();
        }

        public override void DiscardChanges()
        {
            caves.Discard();
            base.DiscardChanges();
        }

        private void OnDestroy()
        {
            caves.Discard();
        }

        private void OnBecameInvisible()
        {
            caves.Stop();
            placement?.Stop();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                caves.SceneChanged();
            }
            else
            {
                caves.Stop();
            }

            placement?.Stop();
            ScheduleRefresh();
        }

        private void CreateGUI()
        {
            var root = rootVisualElement;
            ContentToolStyles.Apply(root);
            var scroll = new ScrollView();
            scroll.style.flexGrow = 1f;
            root.Add(scroll);

            var heading = new Label("World Builder");
            heading.AddToClassList(ContentToolStyles.Heading);
            scroll.Add(heading);
            sceneLabel = ContentToolStyles.CreateHint(string.Empty);
            scroll.Add(sceneLabel);
            placement = new WorldBuilderPlacement(scroll, ScheduleRefresh, AddWaterfall, ShapeSelectedTerrain, caves);

            var browser = ContentToolStyles.CreateSection("Find shapes and props");
            var filter = Row();
            search = new ToolbarSearchField();
            search.style.flexGrow = 1f;
            search.style.width = 100f;
            search.RegisterValueChangedCallback(_ => RefreshList(SceneManager.GetActiveScene()));
            filter.Add(search);
            count = ContentToolStyles.CreateHint(string.Empty);
            filter.Add(count);
            browser.Add(filter);
            shapeList = new ListView
            {
                selectionType = SelectionType.Single,
                makeItem = () => new Label(),
                bindItem = (element, index) => ((Label)element).text = element.tooltip = Describe(shapes[index]),
                itemsSource = shapes,
                fixedItemHeight = 20f
            };
            shapeList.style.height = 120f;
            shapeList.selectionChanged += selected => Select(selected.OfType<Component>().FirstOrDefault());
            browser.Add(shapeList);
            scroll.Add(browser);

            var problems = ContentToolStyles.CreateSection("Problems");
            issueSummary = new Label();
            issueSummary.style.whiteSpace = WhiteSpace.Normal;
            problems.Add(issueSummary);
            issueList = new ListView
            {
                selectionType = SelectionType.Single,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                makeItem = () =>
                {
                    var label = new Label();
                    label.style.whiteSpace = WhiteSpace.Normal;
                    return label;
                },
                bindItem = (element, index) =>
                {
                    var issue = issues[index];
                    var label = (Label)element;
                    label.text = (issue.Severity == WorldBuilderIssueSeverity.Error ? "Error: " : "Warning: ") + issue;
                    label.EnableInClassList(ContentToolStyles.FieldError, issue.Severity == WorldBuilderIssueSeverity.Error);
                    label.EnableInClassList(ContentToolStyles.FieldWarning, issue.Severity == WorldBuilderIssueSeverity.Warning);
                },
                itemsSource = issues
            };
            issueList.selectionChanged += selected =>
            {
                if (selected.OfType<WorldBuilderIssue>().FirstOrDefault() is WorldBuilderIssue issue && issue.Target != null)
                {
                    Select(issue.Target);
                }
            };
            problems.Add(issueList);
            removeUnusedButton = new Button(RemoveUnusedMeshes) { text = "Remove Unused Meshes" };
            problems.Add(removeUnusedButton);
            scroll.Add(problems);

            var actions = Row();
            actions.Add(new Button(Rebuild) { text = "Rebuild" });
            actions.Add(new Button(Refresh) { text = "Validate" });
            bakeButton = new Button(Bake) { text = "Bake Collision" };
            actions.Add(bakeButton);
            actions.AddToClassList("content-actions");
            root.Add(actions);
            Refresh();
        }

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList(ContentToolStyles.Row);
            row.style.flexDirection = FlexDirection.Row;
            return row;
        }

        private static string Describe(Component shape)
        {
            if (shape == null)
            {
                return string.Empty;
            }

            var kind = shape is LakeShape ? "Lake"
                : shape is RiverShape ? "River"
                : shape is SeaShape ? "Sea"
                : shape is WaterfallShape ? "Waterfall"
                : shape is WorldBuilderTerrain ? "Terrain"
                : shape is TerrainStroke ? "Brush"
                : shape is Transform ? "Prop"
                : shape.GetType().Name;
            return shape is WaterSurfaceShape surface
                ? shape.name + "  (" + kind + ", " + surface.Body.BodyId + ")"
                : shape.name + "  (" + kind + ")";
        }

        private void AddWaterfall()
        {
            if (Selection.activeGameObject != null && Selection.activeGameObject.TryGetComponent<RiverShape>(out var river))
            {
                WorldBuilderCreate.AddWaterfall(river);
                WorldBuilder.Rebuild(river.gameObject.scene);
                Refresh();
            }
        }

        private void ShapeSelectedTerrain()
        {
            var selected = Selection.activeGameObject;
            if (selected != null && selected.TryGetComponent<Terrain>(out var terrain) && !terrain.TryGetComponent<WorldBuilderTerrain>(out _))
            {
                Undo.AddComponent<WorldBuilderTerrain>(terrain.gameObject);
                WorldBuilder.Rebuild(terrain.gameObject.scene);
                Refresh();
            }
        }

        private void Rebuild()
        {
            WorldBuilder.Rebuild(SceneManager.GetActiveScene());
            Refresh();
        }

        private void Bake()
        {
            WorldCollisionBaker.BakeOpenScene();
            Refresh();
        }

        private void RemoveUnusedMeshes()
        {
            var count = issues.Count(issue => issue.Target is Mesh);
            if (EditorUtility.DisplayDialog(
                    "Remove Unused Meshes",
                    "Move the " + count + (count == 1 ? " mesh" : " meshes") + " that no shape uses any more to the trash? "
                    + "They can be restored from there.",
                    "Move To Trash",
                    "Cancel"))
            {
                WorldBuilder.RemoveUnusedMeshes(SceneManager.GetActiveScene());
                Refresh();
            }
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            caves.SceneChanged();
            placement?.SceneChanged();
            ScheduleRefresh();
        }

        private void OnShapeChanged(WorldBuilderShape shape)
        {
            ScheduleRefresh();
        }

        // Refreshes once after a burst of changes, such as while a handle is dragged.
        private void ScheduleRefresh()
        {
            if (refreshScheduled || rootVisualElement == null)
            {
                return;
            }

            refreshScheduled = true;
            rootVisualElement.schedule.Execute(() =>
            {
                refreshScheduled = false;
                Refresh();
            }).StartingIn(150);
        }

        private void Refresh()
        {
            if (shapeList == null)
            {
                return;
            }

            var scene = SceneManager.GetActiveScene();
            sceneLabel.text = "Scene: " + (string.IsNullOrEmpty(scene.path) ? scene.name + " (not saved)" : scene.path);
            rootVisualElement.SetEnabled(!EditorApplication.isPlayingOrWillChangePlaymode && PrefabStageUtility.GetCurrentPrefabStage() == null);
            RefreshList(scene);
            issues.Clear();
            issues.AddRange(WorldBuilder.Validate(scene).OrderBy(issue => issue.Severity));
            var errors = issues.Count(issue => issue.Severity == WorldBuilderIssueSeverity.Error);
            issueSummary.text = issues.Count == 0
                ? "No problems found."
                : errors + (errors == 1 ? " error" : " errors") + ", " + (issues.Count - errors)
                    + (issues.Count - errors == 1 ? " warning" : " warnings") + ". Choose one to select its object.";
            issueList.style.display = issues.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            issueList.RefreshItems();
            removeUnusedButton.style.display = issues.Any(issue => issue.Target is Mesh) ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateButtons();
        }

        private void RefreshList(Scene scene)
        {
            shapes.Clear();
            shapes.AddRange(WorldBuilder.Shapes<WorldBuilderShape>(scene));
            foreach (var group in WorldBuilder.Shapes<WorldBuilderGroup>(scene).Where(group => group.Category == WorldBuilderCreate.PropGroupName))
            {
                shapes.AddRange(group.transform.Cast<Transform>());
            }

            var total = shapes.Count;
            if (!string.IsNullOrWhiteSpace(search.value))
            {
                shapes.RemoveAll(shape => Describe(shape).IndexOf(search.value.Trim(), System.StringComparison.OrdinalIgnoreCase) < 0);
            }

            count.text = shapes.Count + " / " + total;
            shapeList.ClearSelection();
            shapeList.RefreshItems();
            shapeList.style.display = shapes.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void UpdateButtons()
        {
            placement?.UpdateSelection();
            if (bakeButton != null)
            {
                var authors = Object.FindObjectsByType<WorldCollisionAuthoring>(FindObjectsInactive.Include);
                bakeButton.SetEnabled(authors.Length == 1 && authors[0].gameObject.scene == SceneManager.GetActiveScene()
                    && issues.All(issue => issue.Severity != WorldBuilderIssueSeverity.Error));
            }
        }

        private void Select(Object target)
        {
            if (target == null)
            {
                return;
            }

            placement.Stop();
            Selection.activeObject = target is Component component ? component.gameObject : target;
            EditorGUIUtility.PingObject(Selection.activeObject);
            if (SceneView.lastActiveSceneView != null && Selection.activeGameObject != null)
            {
                SceneView.lastActiveSceneView.FrameSelected();
            }
        }
    }
}
