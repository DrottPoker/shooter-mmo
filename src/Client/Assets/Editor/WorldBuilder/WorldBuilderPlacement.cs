using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Editor.Actors;
using Mmorpg.WorldData.Editor.ContentTools;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Editor
{
    // The palette and the Scene view share one active tool. Arming it never changes the scene.
    internal sealed partial class WorldBuilderPlacement
    {
        private enum Tool
        {
            Raise, Lower, Level, Tile,
            Grass, Flowers, Mixed,
            Lake, River, Sea,
            Tree, Rock, Crate, Prefab,
            Node, Npc, Mob, Patrol, Player
        }

        private readonly VisualElement options = new VisualElement();
        private readonly VisualElement modes = Row();
        private readonly VisualElement waterActions = new VisualElement();
        private readonly Button arm;
        private readonly Button exact;
        private readonly Button waterfall;
        private readonly Button shapeTerrain;
        private readonly Vector3Field coordinates = new Vector3Field();
        private readonly HelpBox status = new HelpBox();
        private readonly Action refresh;
        private readonly List<Vector3> stroke = new List<Vector3>();
        private GameObject lastPlaced;
        private Tool tool;
        private bool armed;
        private bool available;
        private bool repeat = true;
        private float radius = 6f;
        private float height = 1f;
        private float hardness = 0.25f;
        private float yaw;
        private float scale = 1f;
        private float spacing = 5f;
        private float offset;
        private float grid;
        private float plane;
        private GameObject prefab;
        private string actorId;
        private WorldActorSpawnEntryKind entryKind;
        private string worldId;

        private readonly WorldBuilderCaves caves;
        private readonly VisualElement palette;

        public WorldBuilderPlacement(VisualElement parent, Action refresh, Action addWaterfall, Action enableTerrain, WorldBuilderCaves caves)
        {
            this.caves = caves;
            this.refresh = refresh;
            var tabs = Row();
            parent.Add(tabs);
            var terrain = AddTab(tabs, "Terrain", Tool.Raise, Tool.Lower, Tool.Level, Tool.Tile);
            AddTab(tabs, "Water", Tool.Lake, Tool.River, Tool.Sea);
            AddTab(tabs, "Vegetation", Tool.Mixed, Tool.Grass, Tool.Flowers);
            AddTab(tabs, "Props", Tool.Tree, Tool.Rock, Tool.Crate, Tool.Prefab);
            AddTab(tabs, "Spawns", Tool.Node, Tool.Npc, Tool.Mob, Tool.Patrol, Tool.Player);

            palette = ContentToolStyles.CreateSection("Placement");
            palette.Add(modes);
            palette.Add(options);
            var actions = Row();
            arm = new Button(() =>
            {
                if (armed)
                {
                    Stop();
                }
                else
                {
                    SetArmed(true);
                }
            }) { name = "place-in-scene" };
            actions.Add(arm);
            var keep = new Toggle("Repeat") { value = repeat, tooltip = "Keep placing after each click or brush stroke." };
            keep.RegisterValueChangedCallback(change => repeat = change.newValue);
            actions.Add(keep);
            palette.Add(actions);
            palette.Add(status);

            var details = new Foldout { text = "Exact position", value = false };
            details.Add(coordinates);
            var buttons = Row();
            buttons.Add(new Button(() =>
            {
                if (SceneView.lastActiveSceneView != null)
                {
                    coordinates.value = SceneView.lastActiveSceneView.pivot;
                }
            }) { text = "Use Scene pivot" });
            exact = new Button(() => Apply(new[] { coordinates.value })) { text = "Place at XYZ", name = "place-exact" };
            buttons.Add(exact);
            details.Add(buttons);
            details.Add(ContentToolStyles.CreateHint("World coordinates in meters. Bypasses surface picking, grid and offset."));
            palette.Add(details);

            waterfall = new Button(addWaterfall) { text = "Waterfall from the selected river" };
            shapeTerrain = new Button(enableTerrain) { text = "Let water shape the selected terrain" };
            waterActions.Add(waterfall);
            waterActions.Add(shapeTerrain);
            palette.Add(waterActions);
            parent.Add(palette);
            var underground = new Button { text = "Underground", name = "tab-Underground" };
            tabs.style.flexWrap = Wrap.Wrap;
            tabs.Add(underground);
            var rooms = ContentToolStyles.CreateSection("Underground");
            rooms.style.display = DisplayStyle.None;
            parent.Add(rooms);
            underground.clicked += () =>
            {
                Stop();
                Highlight(tabs, underground);
                palette.style.display = DisplayStyle.None;
                caves.Show(rooms);
            };
            terrain.Choose();
        }

        private bool IsBrush => tool == Tool.Raise || tool == Tool.Lower || tool == Tool.Level;
        private bool IsVegetation => tool == Tool.Mixed || tool == Tool.Grass || tool == Tool.Flowers;
        private bool IsWater => tool == Tool.Lake || tool == Tool.River || tool == Tool.Sea;
        private bool IsProp => tool >= Tool.Tree && tool <= Tool.Prefab;
        private bool IsActor => tool >= Tool.Node && tool <= Tool.Patrol;

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList(ContentToolStyles.Row);
            return row;
        }

        // Initial selection and clicks use the same command, even before a panel is attached.
        internal sealed class ChoiceButton : Button
        {
            public Action Choose { get; }

            public ChoiceButton(Action<ChoiceButton> choose)
            {
                style.flexGrow = 1f;
                Choose = () => choose(this);
                clicked += Choose;
            }
        }

        private ChoiceButton AddTab(VisualElement tabs, string title, params Tool[] choices)
        {
            var tab = new ChoiceButton(button => SelectTab(tabs, button, choices)) { text = title, name = "tab-" + title };
            tabs.Add(tab);
            return tab;
        }

        private void SelectTab(VisualElement tabs, VisualElement tab, Tool[] choices)
        {
            caves.Hide();
            palette.style.display = DisplayStyle.Flex;
            Highlight(tabs, tab);
            modes.Clear();
            foreach (var choice in choices)
            {
                modes.Add(new ChoiceButton(button => SelectMode(choice, button))
                {
                    text = choice == Tool.Npc ? "NPC" : choice.ToString(),
                    name = "tool-" + choice
                });
            }

            ((ChoiceButton)modes[0]).Choose();
        }

        private static void Highlight(VisualElement row, VisualElement selected)
        {
            foreach (var item in row.Children())
            {
                item.EnableInClassList("content-chain-node--selected", item == selected);
            }
        }

        private void SelectMode(Tool choice, VisualElement button)
        {
            Stop();
            tool = choice;
            Highlight(modes, button);
            options.Clear();
            available = true;
            waterActions.style.display = IsWater ? DisplayStyle.Flex : DisplayStyle.None;
            status.style.display = DisplayStyle.None;
            if (IsVegetation)
            {
                VegetationOptions();
            }
            else if (IsBrush)
            {
                Hint("Drag on a Terrain. Release to apply one editable stroke. Level uses the first point's Y.");
                Slider("Radius (m)", 0.5f, 64f, radius, value => radius = value);
                if (tool != Tool.Level)
                {
                    Slider("Height (m)", 0.1f, 24f, height, value => height = value);
                }

                Slider("Hardness", 0f, 1f, hardness, value => hardness = value);
            }
            else if (tool == Tool.Tile)
            {
                Hint("Add a flat 128 m tile on an empty grid square. Save the scene first. Undo removes the object and keeps its terrain asset.");
                Number("Ground Y (m)", plane, value => plane = value);
            }
            else if (IsWater)
            {
                Hint("Pick the shore height. Edit points in the Scene view after placement. A terrain needs World Builder Terrain for beds and banks.");
            }
            else if (IsProp)
            {
                if (tool == Tool.Prefab)
                {
                    var field = new ObjectField("Prefab or model") { objectType = typeof(GameObject), allowSceneObjects = false, value = prefab };
                    field.style.flexDirection = FlexDirection.Column;
                    field.RegisterValueChangedCallback(change =>
                    {
                        prefab = change.newValue as GameObject;
                        UpdateSelection();
                    });
                    options.Add(field);
                }

                Hint("Click for one prop or drag a row. For gatherable objects use Spawns > Node.");
                Slider("Scale", 0.1f, 3f, scale, value => scale = value);
                Slider("Spacing (m)", 0.5f, 32f, spacing, value => spacing = value);
            }
            else
            {
                SpawnOptions();
            }

            if (IsProp || (IsActor && tool != Tool.Patrol) || tool == Tool.Player)
            {
                Slider("Yaw (deg)", 0f, 360f, yaw, value => yaw = value);
            }

            if (IsProp || IsWater)
            {
                Number("Surface offset (m)", offset, value => offset = value);
            }

            if (tool != Tool.Tile && !IsBrush && !IsVegetation)
            {
                Number("Grid (m, 0 = off)", grid, value => grid = Mathf.Max(0f, value));
            }

            UpdateSelection();
        }

        private void SpawnOptions()
        {
            try
            {
                worldId = WorldBuilderSpawns.WorldId(SceneManager.GetActiveScene());
                if (tool == Tool.Player)
                {
                    Hint("Set the player start for " + worldId + ". Review the file change before confirming.");
                    return;
                }

                if (tool != Tool.Patrol)
                {
                    var kind = tool == Tool.Node ? WorldActorKindIds.ResourceNode
                        : tool == Tool.Mob ? WorldActorKindIds.Mob : WorldActorKindIds.Npc;
                    var actors = WorldActorEditorContent.Load(WorldActorEditorPaths.CreateDefault(worldId).ActorsDirectory)
                        .actors.Where(actor => actor.kind == kind).OrderBy(actor => actor.displayName).ToList();
                    if (actors.Count == 0)
                    {
                        throw new InvalidOperationException("No actor of this kind exists. Add one in Actor Studio.");
                    }

                    var ids = actors.Select(actor => actor.id).ToList();
                    var names = actors.ToDictionary(actor => actor.id, actor => actor.displayName);
                    actorId = ids.Contains(actorId) ? actorId : ids[0];
                    var actorField = new DropdownField("Actor", ids, actorId, id => names[id], id => names[id] + "  (" + id + ")");
                    actorField.style.flexDirection = FlexDirection.Column;
                    actorField.RegisterValueChangedCallback(change => actorId = change.newValue);
                    options.Add(actorField);
                    var kinds = new List<string> { "Point", "Group", "Area" };
                    var field = new DropdownField("Placement", kinds, (int)entryKind);
                    field.labelElement.style.minWidth = 0f;
                    field.labelElement.style.width = 70f;
                    field.RegisterValueChangedCallback(change => entryKind = (WorldActorSpawnEntryKind)field.index);
                    options.Add(field);
                }

                options.Add(new Button(() => WorldBuilderSpawns.OpenActors(SceneManager.GetActiveScene())) { text = "Open Spawn Authoring" });
                Hint("Placements go to Spawn Authoring for " + worldId + ". Edit markers there, then choose Save + Compile.");
            }
            catch (Exception exception)
            {
                available = false;
                Feedback(exception.Message, HelpBoxMessageType.Warning);
            }
        }

        public void SceneChanged()
        {
            lastPlaced = null;
            Stop();
            if (IsActor || tool == Tool.Player)
            {
                SelectMode(tool, modes.Q<Button>("tool-" + tool));
            }
        }

        public void UpdateSelection()
        {
            var selected = Selection.activeGameObject;
            var local = selected != null && selected.scene == SceneManager.GetActiveScene();
            waterfall.SetEnabled(local && selected.TryGetComponent<RiverShape>(out _));
            shapeTerrain.SetEnabled(local && selected.TryGetComponent<Terrain>(out _) && !selected.TryGetComponent<WorldBuilderTerrain>(out _));
            var enabled = available && (tool != Tool.Prefab || prefab != null);
            arm.SetEnabled(enabled || armed);
            exact.SetEnabled(enabled);
            arm.text = armed ? "Stop placing (Esc)" : IsBrush || IsVegetation ? "Paint in Scene" : "Place in Scene";
        }

        private void SetArmed(bool value)
        {
            armed = value;
            stroke.Clear();
            if (armed)
            {
                Feedback((IsVegetation ? "Drag on the ground. Shift erases." : IsBrush ? "Click or drag on terrain." : "Click to place " + tool + ".")
                    + " Alt navigates. Esc stops.", HelpBoxMessageType.Info);
                lastPlaced = null;
                Selection.activeGameObject = null;
                SceneView.lastActiveSceneView?.Focus();
            }
            else
            {
                status.style.display = DisplayStyle.None;
            }

            UpdateSelection();
            SceneView.RepaintAll();
        }

        private void Slider(string label, float min, float max, float current, Action<float> changed)
        {
            var field = new Slider(label, min, max) { showInputField = true, value = current };
            field.labelElement.style.minWidth = 0f;
            field.labelElement.style.width = 82f;
            field.RegisterValueChangedCallback(change => changed(change.newValue));
            options.Add(field);
        }

        private void Number(string label, float current, Action<float> changed)
        {
            var field = new FloatField(label) { value = current };
            field.labelElement.style.minWidth = 0f;
            field.labelElement.style.width = 110f;
            field.RegisterValueChangedCallback(change => changed(change.newValue));
            options.Add(field);
        }

        private void Hint(string text)
        {
            options.Add(ContentToolStyles.CreateHint(text));
        }

        private void Feedback(string text, HelpBoxMessageType type)
        {
            status.text = text;
            status.messageType = type;
            status.style.display = DisplayStyle.Flex;
        }
    }
}
