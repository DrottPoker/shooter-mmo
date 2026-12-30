using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.WorldData.Editor.ContentTools;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    [Serializable]
    internal sealed partial class WorldBuilderCaves
    {
        private enum Tool { None, Carve, Fill, Height, Water, Chasm, Preview, PickWall, PlaceNew, PlaceExtra, Move }
        private enum Entrance { Mouth, Hatch }
        private static readonly Tool[] Modes = { Tool.Carve, Tool.Fill, Tool.Height, Tool.Water, Tool.Chasm, Tool.Preview };
        private static readonly CaveBrush[] Heights = { CaveBrush.Raise, CaveBrush.Lower, CaveBrush.Level, CaveBrush.Ramp };
        private static readonly CaveBrush[] Water = { CaveBrush.Water, CaveBrush.Drain };
        private static readonly CaveBrush[] Chasms = { CaveBrush.Chasm, CaveBrush.Restore };

        [Serializable]
        private sealed class MapHeader
        {
            public string kit = string.Empty;
        }

        [SerializeField] private CaveDraft draft;
        [SerializeField] private string draftWorld;
        [SerializeField] private string id;
        [SerializeField] private string saved;
        [SerializeField] private bool isNew;
        [SerializeField] private int radius = 1;
        [SerializeField] private bool gridLines = true;
        private VisualElement panel;
        private VisualElement body;
        private VisualElement brushOptions;
        private Label heading;
        private Label hint;
        private Button applyButton;
        private Button bakeButton;
        private CaveBrush brushMode;
        private Label status;
        private Action<bool> dirtyChanged;
        private WorldManifestDocument world;
        private readonly List<string> maps = new List<string>();
        private bool expanded;
        private CaveMapEdit edit;
        private string error;
        private Tool tool;
        private Entrance entrance;
        private UndergroundRoomDirection facing;
        private int columns = 32;
        private int rows = 32;
        private string newId;
        private string moving;
        private Vector2Int wall;

        public bool Visible => panel != null;
        private bool Dirty => draft != null && (isNew || draft.Text != saved);
        private static Scene Scene => SceneManager.GetActiveScene();

        public void Bind(Action<bool> changed)
        {
            dirtyChanged = changed;
            dirtyChanged(Dirty);
        }

        public void Show(VisualElement container)
        {
            Hide();
            panel = container;
            panel.style.display = DisplayStyle.Flex;
            panel.Clear();
            body = new VisualElement();
            panel.Add(body);
            status = new Label();
            status.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(status);
            LoadWorld();
        }

        public void Hide()
        {
            Stop();
            if (panel != null)
            {
                panel.style.display = DisplayStyle.None;
                panel = null;
                body = null;
                brushOptions = null;
                hint = null;
                status = null;
            }
        }

        public void SceneChanged()
        {
            Stop();
            if (Visible)
            {
                LoadWorld();
            }
        }

        private void LoadWorld()
        {
            body.Clear();
            Feedback(string.Empty);
            world = null;
            Run(() =>
            {
                RequireEditMode();
                var worldId = WorldBuilderSpawns.WorldId(Scene);
                if (draft != null && draftWorld != worldId)
                {
                    if (Dirty)
                    {
                        Feedback("Reopen " + draftWorld + " to finish editing " + id + ".", true);
                        Button(body, "Discard draft", () => { if (CanReplace()) { Discard(); LoadWorld(); } });
                        return;
                    }

                    Discard();
                }

                world = DevelopmentWorldBuilder.LoadManifest(worldId);
                columns = Mathf.Min(columns, MaximumWidth);
                maps.Clear();
                foreach (var room in UndergroundRoomBuilder.MappedPlaceIds(worldId))
                {
                    var path = Path.Combine(UndergroundRoomBuilder.MapDirectory(worldId), room + ".json");
                    if (JsonUtility.FromJson<MapHeader>(File.ReadAllText(path))?.kit == "Cave")
                    {
                        maps.Add(room);
                    }
                }

                if (draft != null)
                {
                    RefreshEdit();
                    BuildPanel();
                    Activate(Tool.Carve);
                }
                else
                {
                    BuildPanel();
                }
            });
        }

        private void BuildPanel()
        {
            body.Clear();
            var list = Row();
            if (maps.Count > 0)
            {
                var options = new List<string>(maps);
                if (draft != null && isNew)
                {
                    options.Insert(0, id);
                }

                var choice = new PopupField<string>(options, Mathf.Max(0, options.IndexOf(id))) { name = "cave-map" };
                choice.style.flexGrow = 1;
                list.Add(choice);
                var open = Button(list, "Open", () => Open(choice.value));
                open.SetEnabled(maps.Contains(choice.value));
                choice.RegisterValueChangedCallback(_ => open.SetEnabled(maps.Contains(choice.value)));
            }

            Button(list, "New cave", () => { if (CanReplace()) { Discard(); BuildPanel(); } });
            body.Add(list);
            if (draft == null)
            {
                var number = 1;
                do
                {
                    newId = "cave-" + (number++).ToString("00");
                }
                while (CaveRoomBuild.IsTaken(world, newId));

                var name = new TextField("Room ID") { value = newId, name = "cave-id" };
                name.RegisterValueChangedCallback(e => newId = e.newValue.Trim());
                body.Add(name);
                SizeField("Width", columns, value => columns = value, MaximumWidth);
                SizeField("Depth", rows, value => rows = value);
                EntranceFields(body);
                Button(body, "Place entrance in Scene", () =>
                {
                    CaveRoomBuild.CheckNewId(world, newId);
                    CaveRoomBuild.CheckSceneName(CaveRoomBuild.Environment(Scene), newId);
                    CaveMapEdit.FindOrigin(world, columns * UndergroundRoomMap.CellSize, rows * UndergroundRoomMap.CellSize);
                    Activate(Tool.PlaceNew);
                });
                body.Add(ContentToolStyles.CreateHint("Click flat ground on the surface. The arrow points out of the entrance. A starter chamber opens automatically."));
                return;
            }

            heading = new Label();
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            body.Add(heading);
            var modes = Row();
            foreach (var mode in Modes)
            {
                Button(modes, mode.ToString(), () => Activate(mode));
            }

            Button(modes, "Surface", Stop);
            body.Add(modes);
            brushOptions = Row();
            body.Add(brushOptions);
            var brush = new SliderInt("Brush (cells)", 0, 5) { value = radius, name = "cave-brush" };
            void BrushLabel() => brush.label = "Diameter " + (2 * radius + 1) * UndergroundRoomMap.CellSize + " m";
            BrushLabel();
            brush.RegisterValueChangedCallback(e => { radius = e.newValue; BrushLabel(); });
            body.Add(brush);
            var toggles = Row();
            var rounding = new Toggle("Organic corners") { value = edit.RoundCorners };
            rounding.RegisterValueChangedCallback(e => Run(() => Change(edit.Round(e.newValue), "Round cave corners")));
            toggles.Add(rounding);
            var grid = new Toggle("Grid") { value = gridLines };
            grid.RegisterValueChangedCallback(e => { gridLines = e.newValue; SceneView.RepaintAll(); });
            toggles.Add(grid);
            body.Add(toggles);
            hint = ContentToolStyles.CreateHint(string.Empty);
            body.Add(hint);
            var ways = new Foldout { text = "Surface entrances", value = expanded };
            ways.RegisterValueChangedCallback(e => expanded = e.newValue);
            foreach (var opening in edit.Map.Openings)
            {
                var surface = opening.surface;
                if (surface == null || (surface.entrance != "Hatch" && surface.entrance != "Mouth"))
                {
                    continue;
                }

                var line = Row();
                line.Add(new Label(opening.mark + "  " + surface.entrance + "  (" + surface.x + ", " + surface.z + ")"));
                Button(line, "Locate", () => Locate(surface));
                Button(line, "Move", () =>
                {
                    moving = opening.transition;
                    UndergroundRoomDirections.TryParse(surface.facing, out facing);
                    BuildPanel();
                    Activate(Tool.Move);
                });
                ways.Add(line);
            }

            EntranceFields(ways);
            Button(ways, "Add entrance", () => Activate(Tool.PickWall));
            ways.Add(ContentToolStyles.CreateHint("Pick a wall then the surface to add an entrance. Move keeps its direction unless you change Surface facing after choosing Move."));
            body.Add(ways);
            var actions = Row();
            applyButton = Button(actions, "Apply room", () => Apply(false));
            bakeButton = Button(actions, "Apply + Bake", () => Apply(true));
            Button(actions, "Discard", () => { if (CanReplace()) { Discard(); BuildPanel(); } });
            body.Add(actions);
            body.Add(ContentToolStyles.CreateHint("Apply saves the room and any changed entrances. Bake Collision once after your last edit, before playing."));
            UpdateDraftStatus();
            Highlight();
        }

        private void UpdateDraftStatus()
        {
            var state = Dirty ? "    (edited)" : CaveRoomBuild.IsBuilt(Scene, id, draft.Text) ? "" : "    (map changed since the room was built)";
            heading.text = id + "    " + edit.Map.Size.x + " x " + edit.Map.Size.y + " m" + state;
            applyButton.SetEnabled(error == null);
            bakeButton.SetEnabled(error == null);
            Feedback(error ?? string.Empty, error != null);
        }

        private int MaximumWidth => Mathf.Clamp(
            Mathf.FloorToInt((world.bounds.maximumX - Mathf.Ceil(world.bounds.minimumX)) / UndergroundRoomMap.CellSize),
            CaveMapEdit.MinimumSize, CaveMapEdit.MaximumSize);

        private void SizeField(string label, int value, Action<int> set, int maximum = CaveMapEdit.MaximumSize)
        {
            var field = new SliderInt(label, CaveMapEdit.MinimumSize, maximum) { value = value, showInputField = true };
            void Set(int n)
            {
                set(n);
                field.label = label + " " + n * UndergroundRoomMap.CellSize + " m";
            }

            Set(value);
            field.RegisterValueChangedCallback(e => Set(e.newValue));
            body.Add(field);
        }

        private void EntranceFields(VisualElement parent)
        {
            var kind = new EnumField("New entrance", entrance);
            kind.RegisterValueChangedCallback(e => entrance = (Entrance)e.newValue);
            parent.Add(kind);
            var direction = new EnumField("Surface facing", facing);
            direction.RegisterValueChangedCallback(e => facing = (UndergroundRoomDirection)e.newValue);
            parent.Add(direction);
        }

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList(ContentToolStyles.Row);
            row.style.flexWrap = Wrap.Wrap;
            return row;
        }

        private Button Button(VisualElement parent, string label, Action click)
        {
            var button = new Button(() => Run(click)) { text = label, name = "cave-" + label };
            parent.Add(button);
            return button;
        }

        private void Highlight()
        {
            if (brushOptions == null || hint == null)
            {
                return;
            }

            foreach (var mode in Modes)
            {
                body?.Q<Button>("cave-" + mode)?.EnableInClassList("content-chain-node--selected", mode == tool);
            }

            var choices = tool == Tool.Height ? Heights : tool == Tool.Water ? Water : tool == Tool.Chasm ? Chasms : null;
            brushOptions.Clear();
            brushOptions.style.display = choices == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (choices != null)
            {
                foreach (var option in choices)
                {
                    var label = option == CaveBrush.Water ? "Paint pond" : option == CaveBrush.Chasm ? "Cut" : option.ToString();
                    var button = Button(brushOptions, label, () =>
                    {
                        brushMode = option;
                        Highlight();
                        Feedback(error ?? string.Empty, error != null);
                        SceneView.RepaintAll();
                    });
                    button.EnableInClassList("content-chain-node--selected", brushMode == option);
                }
            }

            hint.text = tool switch
            {
                Tool.Height => "Raise or lower by 0.5 m per stroke. Level copies the starting floor and flattens ramps. Paint Ramp along the lower edge of a 0.5 or 1 m step.",
                Tool.Water => "Paint on level floor to dig a wading pond with a way out. Drag from a pond to extend it. Drain restores the bank height. Rivers and custom water are protected.",
                Tool.Chasm => "Cut an opening on level ground. Restore puts the floor back at its original height. Keep a path between entrances.",
                Tool.Preview => "Alt orbits the layout. Choose a brush to return to the map.",
                _ => "Drag in Scene. Start on a floor to carry its height. Gold marks entrances. Purple marks protected details. Esc returns to the surface."
            };
        }

        private static void RequireEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                throw new InvalidOperationException("Open a World scene in Edit Mode.");
            }
        }

        private void Run(Action operation)
        {
            try
            {
                RequireEditMode();
                operation();
            }
            catch (Exception exception)
            {
                Feedback(exception.Message, true);
            }
        }

        private void Feedback(string message, bool problem = false)
        {
            if (status != null)
            {
                status.text = message;
                status.EnableInClassList(ContentToolStyles.FieldError, problem);
            }
        }

        private bool CanReplace()
        {
            return !Dirty || EditorUtility.DisplayDialog("Discard cave draft?", "Discard unsaved edits to " + id + "?", "Discard", "Keep editing");
        }

        public void Discard()
        {
            Stop();
            if (draft != null)
            {
                Undo.ClearUndo(draft);
                Object.DestroyImmediate(draft);
            }

            draft = null;
            edit = null;
            saved = null;
            error = null;
            dirtyChanged?.Invoke(false);
            Feedback(string.Empty);
        }

        internal void Open(string roomId)
        {
            var path = CaveRoomBuild.MapPath(world.worldId, roomId);
            var json = File.ReadAllText(path);
            var map = UndergroundRoomMap.Parse(path, json);
            if (map.Kit != "Cave")
            {
                throw new InvalidOperationException("This is a masonry room. Select a Cave room to paint.");
            }

            var errors = map.Validate();
            if (errors.Count != 0)
            {
                throw new InvalidDataException(errors[0]);
            }

            if (CanReplace())
            {
                StartDraft(roomId, json, false);
            }
        }

        internal void StartDraft(string roomId, string json, bool create)
        {
            Discard();
            draftWorld = world.worldId;
            id = roomId;
            isNew = create;
            saved = create ? null : json;
            draft = CaveDraft.Create(json);
            RefreshEdit();
            BuildPanel();
            Activate(Tool.Carve);
        }

        private void RefreshEdit()
        {
            edit = new CaveMapEdit(CaveRoomBuild.MapPath(draftWorld, id), draft.Text);
            error = edit.Map.ValidateGrid(edit.Grid).FirstOrDefault();
            dirtyChanged?.Invoke(Dirty);
            UpdatePreview();
        }

        internal void Change(string text, string label)
        {
            if (text == draft.Text)
            {
                return;
            }

            draft.Change(text, label);
            RefreshEdit();
            BuildPanel();
        }

        public void OnUndo()
        {
            if (draft != null && edit?.Text != draft.Text)
            {
                RefreshEdit();
                if (Visible && world?.worldId == draftWorld)
                {
                    BuildPanel();
                    KeepPlacing();
                }
            }
        }

        public void Apply(bool bake)
        {
            RequireEditMode();
            if (draft == null)
            {
                return;
            }

            // Also without an edit: the map may have changed outside the tool since the room was built.
            var built = CaveRoomBuild.Apply(Scene, draftWorld, id, isNew ? null : saved, draft.Text);
            if (Dirty)
            {
                Undo.ClearUndo(draft);
                if (isNew)
                {
                    maps.Add(id);
                    maps.Sort(StringComparer.Ordinal);
                }

                saved = draft.Text;
                isNew = false;
                dirtyChanged(false);
                world = DevelopmentWorldBuilder.LoadManifest(draftWorld);
                if (Visible)
                {
                    BuildPanel();
                }
            }

            if (bake)
            {
                WorldCollisionBaker.BakeActiveScene();
            }

            Feedback(built
                ? bake ? "Room saved and collision baked." : "Room saved. Bake Collision before playing."
                : bake ? "The room was up to date. Collision baked." : "The room is up to date.");
        }
    }
}
