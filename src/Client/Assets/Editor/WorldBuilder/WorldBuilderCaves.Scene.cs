using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    internal sealed partial class WorldBuilderCaves
    {
        private readonly HashSet<Vector2Int> stroke = new HashSet<Vector2Int>();
        private CavePreview preview;
        private SceneView roomView;
        private Vector3 pivot;
        private Quaternion rotation;
        private float viewSize;
        private bool orthographic;
        private int control;
        private int floorLevel;
        private Vector2Int last;

        private bool InRoom => tool == Tool.Carve || tool == Tool.Fill || tool == Tool.Preview || tool == Tool.PickWall;
        private Vector3 Origin => new Vector3(edit.Map.Origin.x, world.groundHeight, edit.Map.Origin.y);

        public void Stop()
        {
            EndStroke();
            if (roomView != null)
            {
                roomView.LookAt(pivot, rotation, viewSize, orthographic, true);
            }

            roomView = null;
            preview?.Dispose();
            preview = null;
            tool = Tool.None;
            Highlight();
            Feedback(error ?? string.Empty, error != null);
            SceneView.RepaintAll();
        }

        private void EndStroke()
        {
            if (control != 0 && GUIUtility.hotControl == control)
            {
                GUIUtility.hotControl = 0;
            }

            control = 0;
            stroke.Clear();
        }

        private void Locate(UndergroundRoomSurfaceDocument surface)
        {
            Stop();
            SceneView.lastActiveSceneView?.LookAt(new Vector3(surface.x, world.groundHeight, surface.z),
                Quaternion.Euler(55f, 0f, 0f), 12f);
        }

        private void Activate(Tool next)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                Feedback("Open the Scene view to paint or place an entrance.", true);
                return;
            }

            var keep = InRoom && roomView == view && tool != Tool.Preview && (next == Tool.Carve || next == Tool.Fill || next == Tool.PickWall);
            if (!keep)
            {
                Stop();
            }

            tool = next;
            if (InRoom && !keep)
            {
                roomView = view;
                pivot = view.pivot;
                rotation = view.rotation;
                viewSize = view.size;
                orthographic = view.orthographic;
                var size = edit.Map.Size;
                var center = Origin + new Vector3(size.x, 0f, size.y) * 0.5f;
                var extent = Mathf.Max(size.y, size.x / view.camera.aspect);
                view.LookAt(center, Quaternion.Euler(tool == Tool.Preview ? 52f : 90f, 0f, 0f),
                    extent * 0.6f, true, true);
                preview = new CavePreview();
                UpdatePreview();
            }

            if (next == Tool.PickWall)
            {
                Feedback("Click a rock cell next to one straight floor edge.");
            }
            else if (!InRoom)
            {
                Feedback("Click flat ground for the entrance. Esc cancels.");
            }
            else if (tool == Tool.Preview && error == null)
            {
                Feedback("Layout preview. Alt orbits. Choose Carve or Fill to keep painting.");
            }

            Highlight();
            view.Focus();
            SceneView.RepaintAll();
        }

        private void UpdatePreview()
        {
            preview?.Rebuild(edit, tool == Tool.Preview, error == null);
            SceneView.RepaintAll();
        }

        public void DrawScene(SceneView view)
        {
            if (tool == Tool.None || world == null || EditorApplication.isPlayingOrWillChangePlaymode
                || PrefabStageUtility.GetCurrentPrefabStage() != null || (InRoom && view != roomView))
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

            if (InRoom && input.type == EventType.Repaint)
            {
                preview.Draw(Origin);
                if (gridLines && tool != Tool.Preview)
                {
                    DrawGrid();
                }

                foreach (var opening in edit.Grid.Openings)
                {
                    Handles.Label(Origin + CavePreview.Center(opening.First, edit.Grid.Rows), opening.Mark);
                }
            }

            if (tool == Tool.Preview || (input.alt && control == 0))
            {
                return;
            }

            var handle = GUIUtility.GetControlID(FocusType.Passive);
            if (input.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(handle);
                return;
            }

            if (input.type == EventType.MouseMove || input.type == EventType.MouseDrag)
            {
                view.Repaint();
            }

            var down = input.type == EventType.MouseDown && input.button == 0
                && GUIUtility.hotControl == 0 && HandleUtility.nearestControl == handle;
            var up = input.type == EventType.MouseUp && input.button == 0 && control != 0;
            if (!down && !up && input.type != EventType.Repaint && !(control != 0 && input.type == EventType.MouseDrag))
            {
                return;
            }

            var ray = HandleUtility.GUIPointToWorldRay(input.mousePosition);
            if (!InRoom)
            {
                DrawSurface(ray, down);
                return;
            }

            var hit = new Plane(Vector3.up, Origin).Raycast(ray, out var distance);
            var cell = hit ? CavePreview.Cell(ray.GetPoint(distance) - Origin, edit.Grid.Rows) : last;
            if (down && hit && edit.Grid.Contains(cell))
            {
                if (tool == Tool.PickWall)
                {
                    input.Use();
                    Run(() =>
                    {
                        var test = edit.AddEntrance(cell, entrance == Entrance.Hatch, Vector2.zero, facing);
                        var problem = UndergroundRoomMap.Parse(edit.Map.FilePath, test).Validate();
                        if (problem.Count > 0)
                        {
                            throw new InvalidOperationException(problem[0]);
                        }

                        wall = cell;
                        Activate(Tool.PlaceExtra);
                    });
                    return;
                }

                control = GUIUtility.hotControl = handle;
                last = cell;
                floorLevel = edit.FloorLevel(cell);
            }

            if (control != 0 && (down || up || input.type == EventType.MouseDrag))
            {
                var bounded = new Vector2Int(Mathf.Clamp(cell.x, 0, edit.Grid.Columns - 1), Mathf.Clamp(cell.y, 0, edit.Grid.Rows - 1));
                CaveDraft.Extend(stroke, last, bounded, radius);
                last = bounded;
                input.Use();
                if (up)
                {
                    var fill = tool == Tool.Fill;
                    var text = edit.Paint(stroke, fill, floorLevel);
                    EndStroke();
                    Run(() => Change(text, fill ? "Fill cave" : "Carve cave"));
                }
            }

            if (input.type == EventType.Repaint)
            {
                DrawBrush(cell);
            }
        }

        private void DrawGrid()
        {
            using var scope = new Handles.DrawingScope(new Color(0.55f, 0.68f, 0.78f, 0.3f));
            var corner = Origin + Vector3.up * 0.02f;
            var size = edit.Map.Size;
            for (var x = 0; x <= edit.Grid.Columns; x++)
            {
                var start = corner + Vector3.right * (x * UndergroundRoomMap.CellSize);
                Handles.DrawLine(start, start + Vector3.forward * size.y);
            }

            for (var y = 0; y <= edit.Grid.Rows; y++)
            {
                var start = corner + Vector3.forward * (y * UndergroundRoomMap.CellSize);
                Handles.DrawLine(start, start + Vector3.right * size.x);
            }
        }

        private void DrawBrush(Vector2Int cell)
        {
            var fill = tool == Tool.Fill;
            using var scope = new Handles.DrawingScope(fill ? new Color(1f, 0.38f, 0.22f, 0.85f) : new Color(0.35f, 1f, 0.7f, 0.85f));
            var lift = Origin + Vector3.up * 0.05f;
            foreach (var p in stroke)
            {
                if (edit.CanPaint(p, fill))
                {
                    Handles.DrawSolidDisc(lift + CavePreview.Center(p, edit.Grid.Rows), Vector3.up, 0.96f);
                }
            }

            if (edit.Grid.Contains(cell))
            {
                var center = lift + CavePreview.Center(cell, edit.Grid.Rows);
                Handles.DrawWireDisc(center, Vector3.up, tool == Tool.PickWall ? 1f : (radius + 0.5f) * UndergroundRoomMap.CellSize);
                Handles.Label(center, "  " + cell.x + ", " + cell.y);
            }
        }

        private void DrawSurface(Ray ray, bool click)
        {
            if (!WorldBuilderPlacement.Surface(Scene, ray, false, out var point))
            {
                if (click)
                {
                    Event.current.Use();
                    Feedback("Pick a visible surface in the active scene.", true);
                }

                return;
            }

            var hatch = tool == Tool.Move ? edit.Map.Openings[moving].surface.entrance == "Hatch" : entrance == Entrance.Hatch;
            var anchor = new Vector2(point.x, point.z);
            var plan = (hatch ? UndergroundRoomEntrance.Hatch : UndergroundRoomEntrance.Mouth).Plan(anchor, facing, world.groundHeight, false);
            var spawn = new Vector3(world.spawn.x, world.spawn.y, world.spawn.z);
            const float clearance = Mmorpg.WorldData.Worlds.WorldPlaceRules.MinimumArrivalClearance;
            var valid = Mathf.Abs(point.y - world.groundHeight) < 0.05f
                && (!plan.Volume.HasValue || plan.Volume.Value.SqrDistance(spawn) >= clearance * clearance)
                && UndergroundRoomPlanner.SurfacePlaceAt(world.places, anchor) != null
                && UndergroundRoomPlanner.SurfacePlaceAt(world.places, new Vector2(plan.Arrival.x, plan.Arrival.z)) != null
                && WorldBuilderPlacement.Surface(Scene, new Ray(plan.Arrival + Vector3.up * 2f, Vector3.down), false, out var ground)
                && Mathf.Abs(ground.y - world.groundHeight) < 0.05f
                && !Physics.CheckCapsule(plan.Arrival + Vector3.up * 0.4f, plan.Arrival + Vector3.up * 1.5f,
                    0.3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (!click)
            {
                using var scope = new Handles.DrawingScope(valid ? Color.green : Color.red);
                Handles.DrawWireCube(plan.Area.center, plan.Area.size);
                Handles.ArrowHandleCap(0, point, Quaternion.Euler(0, UndergroundRoomDirections.Yaw(facing), 0), 2f, EventType.Repaint);
                Handles.DrawWireDisc(plan.Arrival, Vector3.up, 0.45f);
                return;
            }

            Event.current.Use();
            if (!valid)
            {
                Feedback("Choose flat ground at Y " + world.groundHeight + " with space for the arrival on the surface.", true);
                return;
            }

            Run(() =>
            {
                if (tool == Tool.PlaceNew)
                {
                    StartDraft(newId, CaveMapEdit.Create(world, newId, columns, rows, hatch, anchor, facing), true);
                    return;
                }

                var next = tool == Tool.Move ? edit.MoveEntrance(moving, anchor, facing) : edit.AddEntrance(wall, hatch, anchor, facing);
                Change(next, "Place cave entrance");
                Activate(Tool.Carve);
            });
        }
    }
}
