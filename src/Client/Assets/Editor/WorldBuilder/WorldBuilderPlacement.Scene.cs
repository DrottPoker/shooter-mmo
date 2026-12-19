using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Editor.Actors;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Editor
{
    internal sealed partial class WorldBuilderPlacement
    {
        private int strokeControl;
        private SceneView strokeView;

        public void Stop()
        {
            if (strokeControl != 0 && GUIUtility.hotControl == strokeControl)
            {
                GUIUtility.hotControl = 0;
            }

            strokeControl = 0;
            strokeView = null;
            SetArmed(false);
            if (lastPlaced != null && Selection.activeGameObject == null && lastPlaced.scene == SceneManager.GetActiveScene())
            {
                Selection.activeGameObject = lastPlaced;
            }

            lastPlaced = null;
        }

        public void DrawScene(SceneView view)
        {
            if (!armed || EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null
                || (strokeView != null && strokeView != view))
            {
                return;
            }

            var input = Event.current;
            if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
            {
                Stop();
                input.Use();
                return;
            }

            if (input.alt && strokeControl == 0)
            {
                return;
            }

            var control = GUIUtility.GetControlID(FocusType.Passive);
            if (input.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(control);
                return;
            }

            if (input.type == EventType.MouseMove || input.type == EventType.MouseDrag)
            {
                view.Repaint();
            }

            if (input.type == EventType.MouseUp && strokeControl != 0 && input.button == 0)
            {
                if (Pick(HandleUtility.GUIPointToWorldRay(input.mousePosition), out var end))
                {
                    ExtendStroke(end, true);
                }

                GUIUtility.hotControl = 0;
                strokeControl = 0;
                strokeView = null;
                input.Use();
                var path = stroke.ToArray();
                stroke.Clear();
                Apply(path, eraseStroke);
                return;
            }

            var click = input.type == EventType.MouseDown && input.button == 0
                && GUIUtility.hotControl == 0 && HandleUtility.nearestControl == control;
            if (!click && input.type != EventType.Repaint && input.type != EventType.MouseDrag)
            {
                return;
            }

            var ray = HandleUtility.GUIPointToWorldRay(input.mousePosition);
            if (!Pick(ray, out var point))
            {
                if (click)
                {
                    Feedback(IsBrush ? "Choose a Terrain surface. Add a tile on empty ground if needed."
                        : "Choose an upward-facing collider in this scene or use Exact position.", HelpBoxMessageType.Warning);
                    input.Use();
                }

                return;
            }

            if (input.type == EventType.Repaint)
            {
                DrawPreview(point);
                return;
            }

            if (click)
            {
                input.Use();
                if (!IsBrush && !IsProp && !IsVegetation)
                {
                    Apply(new[] { point });
                    return;
                }

                strokeControl = control;
                eraseStroke = IsVegetation && (eraseVegetation || input.shift);
                strokeView = view;
                GUIUtility.hotControl = control;
                stroke.Add(point);
            }
            else if (strokeControl != 0 && input.type == EventType.MouseDrag)
            {
                ExtendStroke(point, false);
                input.Use();
            }
        }

        private void ExtendStroke(Vector3 point, bool final)
        {
            if (IsProp)
            {
                ExtendRow(SceneManager.GetActiveScene(), stroke, point, spacing, grid, offset);
                return;
            }

            var distance = WorldBuilderGeometry.Planar(point - stroke[stroke.Count - 1]).magnitude;
            if (distance >= (final ? 0.01f : Mathf.Max(0.25f, (IsVegetation ? vegetation.radius : radius) * 0.15f)))
            {
                stroke.Add(point);
            }
        }

        // A fast drag can cross many intervals between mouse events. Project each one separately.
        internal static void ExtendRow(Scene scene, List<Vector3> samples, Vector3 end, float spacing, float grid, float offset)
        {
            var start = samples[samples.Count - 1];
            var distance = WorldBuilderGeometry.Planar(end - start).magnitude;
            var step = Mathf.Max(spacing, grid);
            if (!float.IsFinite(distance) || !(step > 0f))
            {
                return;
            }

            var count = Mathf.FloorToInt(distance / step);
            if (count == 0)
            {
                return;
            }

            var projection = new SurfaceProjection(scene, grid);
            for (var index = 1; index <= count; index++)
            {
                var sample = Vector3.Lerp(start, end, index * step / distance);
                sample.y -= offset;
                if (projection.TryProject(sample, out var hit)
                    && WorldBuilderGeometry.Planar(hit - samples[samples.Count - 1]).sqrMagnitude > 0.0001f)
                {
                    samples.Add(hit + Vector3.up * offset);
                }
            }
        }

        // A snapped point or an intermediate sample can be far uphill from the picked points.
        // Compute the ceiling once per mouse event, even for a long row across several tiles.
        internal readonly struct SurfaceProjection
        {
            private readonly Scene scene;
            private readonly float grid;
            private readonly float terrainTop;

            public SurfaceProjection(Scene scene, float grid)
            {
                this.scene = scene;
                this.grid = grid;
                terrainTop = float.NegativeInfinity;
                using (ListPool<Terrain>.Get(out var terrains))
                {
                    Terrain.GetActiveTerrains(terrains);
                    foreach (var terrain in terrains)
                    {
                        if (terrain.gameObject.scene == scene && terrain.terrainData != null)
                        {
                            terrainTop = Mathf.Max(terrainTop, terrain.GetPosition().y + terrain.terrainData.size.y);
                        }
                    }
                }
            }

            public bool TryProject(Vector3 point, out Vector3 hit)
            {
                return TryProject(point, out hit, out _);
            }

            public bool TryProject(Vector3 point, out Vector3 hit, out bool onTerrain)
            {
                if (grid > 0f)
                {
                    point.x = Mathf.Round(point.x / grid) * grid;
                    point.z = Mathf.Round(point.z / grid) * grid;
                }

                // Raising the ray for terrain must not snap a ground-level edit onto a roof.
                var otherCeiling = point.y + 1f;
                point.y = Mathf.Max(point.y, terrainTop) + 1f;
                return Surface(scene, new Ray(point, Vector3.down), false, out hit, out onTerrain, otherCeiling);
            }
        }

        private bool Pick(Ray ray, out Vector3 point)
        {
            if (tool == Tool.Tile)
            {
                var hit = new Plane(Vector3.up, Vector3.up * plane).Raycast(ray, out var distance);
                point = WorldBuilderCreate.TileCenter(ray.GetPoint(distance));
                return hit;
            }

            var scene = SceneManager.GetActiveScene();
            if (!Surface(scene, ray, IsBrush, out point))
            {
                return false;
            }

            if (grid > 0f && !IsBrush && !IsVegetation && !new SurfaceProjection(scene, grid).TryProject(point, out point))
            {
                return false;
            }

            point.y += IsProp || IsWater ? offset : 0f;
            return true;
        }

        internal static bool Surface(Scene scene, Ray ray, bool terrainOnly, out Vector3 point,
            float otherCeiling = float.PositiveInfinity)
        {
            return Surface(scene, ray, terrainOnly, out point, out _, otherCeiling);
        }

        private static bool Surface(Scene scene, Ray ray, bool terrainOnly, out Vector3 point,
            out bool onTerrain, float otherCeiling)
        {
            var nearest = float.PositiveInfinity;
            point = default;
            onTerrain = false;
            foreach (var hit in Physics.RaycastAll(ray, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= nearest || hit.collider.gameObject.scene != scene || hit.normal.y <= 0.01f
                    || (!(hit.collider is TerrainCollider) && (terrainOnly || hit.point.y > otherCeiling))
                    || SceneVisibilityManager.instance.IsHidden(hit.collider.gameObject))
                {
                    continue;
                }

                nearest = hit.distance;
                point = hit.point;
                onTerrain = hit.collider is TerrainCollider;
            }

            return !float.IsInfinity(nearest);
        }

        private void DrawPreview(Vector3 point)
        {
            using (new Handles.DrawingScope(WorldBuilderHandles.AddColor))
            {
                if (tool == Tool.Tile)
                {
                    Handles.DrawWireCube(point, new Vector3(WorldBuilderCreate.TileSize, 0f, WorldBuilderCreate.TileSize));
                }
                else if (IsVegetation)
                {
                    DrawVegetationPreview(point);
                }
                else if (IsBrush)
                {
                    Handles.DrawWireDisc(point, Vector3.up, radius);
                    Handles.DrawWireDisc(point, Vector3.up, radius * hardness);
                    if (stroke.Count > 0)
                    {
                        Handles.DrawAAPolyLine(3f, stroke.Append(point).ToArray());
                        foreach (var sample in stroke)
                        {
                            Handles.DrawWireDisc(sample, Vector3.up, radius);
                        }
                    }
                }
                else if (IsWater)
                {
                    Handles.DrawWireDisc(point, Vector3.up, 1f);
                }
                else
                {
                    var size = IsProp ? scale : 1f;
                    Handles.DrawWireDisc(point, Vector3.up, 0.5f * size);
                    Handles.ArrowHandleCap(0, point, Quaternion.Euler(0f, yaw, 0f), size, EventType.Repaint);
                    foreach (var sample in stroke)
                    {
                        Handles.DrawWireDisc(sample, Vector3.up, 0.5f * size);
                        Handles.DrawLine(sample, sample + Vector3.up * size, 2f);
                    }
                }

                Handles.Label(point, "  " + tool + "  " + point.ToString("F2"));
            }
        }

        private void Apply(IReadOnlyList<Vector3> path, bool erase = false)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                Feedback("Return to the scene in Edit Mode before placing.", HelpBoxMessageType.Warning);
                return;
            }

            var point = path[0];
            try
            {
                if (IsActor || tool == Tool.Player)
                {
                    if (WorldBuilderSpawns.WorldId(scene) != worldId)
                    {
                        throw new InvalidOperationException("The World changed. Choose a spawn tool again.");
                    }

                    if (tool == Tool.Player)
                    {
                        if (!WorldBuilderSpawns.SetPlayerStart(scene, point, yaw,
                            message => EditorUtility.DisplayDialog("Set Player Start", message, "Write Player Start", "Cancel")))
                        {
                            return;
                        }
                    }
                    else
                    {
                        WorldBuilderSpawns.PlaceActor(scene, tool == Tool.Patrol ? WorldActorSpawnEntryKind.PatrolPath : entryKind,
                            actorId, point, yaw);
                    }
                }
                else
                {
                    if (!PlaceInScene(scene, path, erase || eraseVegetation))
                    {
                        if (!repeat)
                        {
                            Stop();
                        }

                        Feedback("No vegetation changed. Check the layer, density and surface filters.", HelpBoxMessageType.Info);
                        return;
                    }

                    if (armed && repeat)
                    {
                        // The last object's handles must not capture the next brush click.
                        lastPlaced = Selection.activeGameObject;
                        Selection.activeGameObject = null;
                    }
                }

                coordinates.SetValueWithoutNotify(point);
                if (!repeat || tool == Tool.Player)
                {
                    Stop();
                }

                var label = IsProp && path.Count > 1 ? path.Count + " x " + tool : tool.ToString();
                if (IsVegetation)
                {
                    label = (erase || eraseVegetation ? "Erased " : "Painted ") + label;
                }

                Feedback(label + " at " + point.ToString("F2") + (IsActor ? ". Pending in Spawn Authoring." :
                    tool == Tool.Player ? ". Manifest updated. Save the scene." : ".") + (armed ? " Esc stops." : ""), HelpBoxMessageType.Info);
                refresh();
            }
            catch (Exception exception)
            {
                Feedback(exception.Message, HelpBoxMessageType.Error);
            }
        }

        private bool PlaceInScene(Scene scene, IReadOnlyList<Vector3> path, bool erase)
        {
            var point = path[0];
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("World Builder " + tool);
            try
            {
                if (IsVegetation)
                {
                    return WorldBuilderCreate.PaintVegetation(scene, path, vegetation, erase) > 0;
                }

                if (IsBrush)
                {
                    WorldBuilderCreate.AddStroke(scene, path, radius, tool == Tool.Lower ? -height : height, hardness, tool == Tool.Level);
                }
                else if (IsProp)
                {
                    var kind = tool == Tool.Tree ? WorldProp.Tree : tool == Tool.Rock ? WorldProp.Rock
                        : tool == Tool.Crate ? WorldProp.Crate : WorldProp.Prefab;
                    foreach (var sample in path)
                    {
                        WorldBuilderCreate.AddProp(scene, kind, sample, yaw, scale, prefab);
                    }
                }
                else if (tool == Tool.Tile)
                {
                    WorldBuilderCreate.AddTile(scene, point);
                }
                else if (tool == Tool.Lake)
                {
                    WorldBuilderCreate.AddLake(scene, point);
                }
                else if (tool == Tool.River)
                {
                    WorldBuilderCreate.AddRiver(scene, point);
                }
                else
                {
                    WorldBuilderCreate.AddSea(scene, point);
                }

                return true;
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
            }
        }
    }
}
