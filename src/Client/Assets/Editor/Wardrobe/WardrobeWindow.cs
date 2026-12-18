using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Cloth;
using Mmorpg.Client.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // MMORPG > Tools > Art Pipeline > Wardrobe: a body of the appearance catalogs dressed in the
    // garments ticked on the left, with the paint layers picked there, holding the attachments
    // ticked there on their sockets, playing Idle, Walk, Jog, or Death, or a cloth stress motion
    // over them, on a moving ground with the cloth solver running, with its springs or in its
    // target pose alone, for reviewing garments and attachments in motion before approving them,
    // in slow motion or frame by frame, with what ClothMotionMeter measures of the cloth. The cloth
    // profiles' springs can be tuned there, and Log profiles writes the tuned values to the
    // console. Drag in the view to turn the camera around the body, and scroll to come closer. The
    // window's layout is a temporary tool interface; WardrobePreview does the work.
    public sealed class WardrobeWindow : EditorWindow
    {
        public const string MenuPath = "MMORPG/Tools/Art Pipeline/Wardrobe";

        private const float SidebarWidth = 220f;

        // The vertices that come through the cloth are measured every this many frames.
        private const int MeshEvery = 5;

        private static readonly float[] TimeScales = { 1f, 0.5f, 0.25f, 0.1f };

        private static readonly ClothChainKind[] Kinds = { ClothChainKind.Skirt, ClothChainKind.Cloak, ClothChainKind.Hood };
        private static readonly string[] TimeScaleNames = { "1x", "0.5x", "0.25x", "0.1x" };

        private readonly HashSet<string> chosen = new HashSet<string>();
        private readonly HashSet<string> chosenPaints = new HashSet<string>();
        private readonly HashSet<string> chosenAttachments = new HashSet<string>();
        private ArtAssetManifest[] bodies = new ArtAssetManifest[0];
        private int bodyIndex;
        private WardrobePreview preview;
        private ClothMotionMeter meter;
        private int timeScale;
        private int frame;
        private float lastStressTime;
        private Camera previewCamera;
        private RenderTexture texture;
        private bool paused;
        private float yaw = 200f;
        private float pitch = 10f;
        private float distance = 3.2f;
        private double lastTime;
        private string problem;
        private Vector2 scroll;
        private bool tuning;

        [MenuItem(MenuPath)]
        public static void Open()
        {
            GetWindow<WardrobeWindow>("Wardrobe").Show();
        }

        private void OnEnable()
        {
            bodies = WardrobePreview.Bodies();
            lastTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            Rebuild();
        }

        private void OnDisable()
        {
            EditorApplication.update -= Tick;
            Release();
        }

        private void Rebuild()
        {
            Release();
            problem = null;
            if (bodies.Length == 0)
            {
                problem = "No body has an appearance catalog with garments; export a body and a garment first.";
                return;
            }

            bodyIndex = Mathf.Clamp(bodyIndex, 0, bodies.Length - 1);
            try
            {
                preview = new WardrobePreview(bodies[bodyIndex]);
                chosen.IntersectWith(preview.Catalog.Garments.Select(garment => garment.Name));
                chosenPaints.IntersectWith(preview.Catalog.Paints.Select(paint => paint.Name));
                chosenAttachments.IntersectWith(preview.Catalog.Attachments.Select(attachment => attachment.Name));
                preview.Wear(chosen, chosenPaints, chosenAttachments);
                meter = new ClothMotionMeter(preview);
            }
            catch (System.Exception error)
            {
                problem = error.Message;
                Release();
                return;
            }

            var cameraObject = new GameObject("WardrobeCamera") { hideFlags = HideFlags.HideAndDontSave };
            previewCamera = cameraObject.AddComponent<Camera>();
            previewCamera.enabled = false;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(0.55f, 0.6f, 0.68f);
            previewCamera.fieldOfView = 30f;
            previewCamera.nearClipPlane = 0.05f;
            previewCamera.farClipPlane = 100f;
        }

        private void Release()
        {
            meter?.Dispose();
            meter = null;
            preview?.Dispose();
            preview = null;
            if (previewCamera != null)
            {
                DestroyImmediate(previewCamera.gameObject);
                previewCamera = null;
            }

            if (texture != null)
            {
                texture.Release();
                DestroyImmediate(texture);
                texture = null;
            }
        }

        private void Tick()
        {
            var now = EditorApplication.timeSinceStartup;
            var deltaTime = Mathf.Min((float)(now - lastTime), 0.1f);
            lastTime = now;
            if (preview == null || paused)
            {
                return;
            }

            if (preview.Stress != null && preview.Stress.JitteryFrames)
            {
                deltaTime = Mathf.Lerp(1f / 240f, 1f / 20f, Random.value);
            }

            Advance(deltaTime * TimeScales[timeScale]);
        }

        private void Advance(float deltaTime)
        {
            preview.Step(deltaTime, Quaternion.Euler(pitch, yaw, 0f) * (Vector3.back * distance));
            AimCamera();
            if (preview.StressTime < lastStressTime)
            {
                meter.Reset();
            }

            lastStressTime = preview.StressTime;
            meter.Sample(preview.Stress, preview.StressTime, deltaTime, frame++ % MeshEvery == 0);
            Repaint();
        }

        private void AimCamera()
        {
            var focus = preview.Focus;
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            previewCamera.transform.position = focus + rotation * (Vector3.back * distance);
            previewCamera.transform.LookAt(focus);
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (var side = new EditorGUILayout.ScrollViewScope(scroll, GUILayout.Width(SidebarWidth)))
                {
                    scroll = side.scrollPosition;
                    DrawSidebar();
                }

                var area = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                DrawView(area);
            }
        }

        private void DrawSidebar()
        {
            if (bodies.Length > 0)
            {
                var names = bodies.Select(body => body.Name).ToArray();
                var picked = EditorGUILayout.Popup("Body", bodyIndex, names);
                if (picked != bodyIndex)
                {
                    bodyIndex = picked;
                    Rebuild();
                }
            }

            if (GUILayout.Button("Reload catalogs"))
            {
                bodies = WardrobePreview.Bodies();
                Rebuild();
            }

            if (problem != null)
            {
                EditorGUILayout.HelpBox(problem, MessageType.Warning);
            }

            if (preview == null)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Garments", EditorStyles.boldLabel);
            foreach (var garment in preview.Catalog.Garments)
            {
                var worn = chosen.Contains(garment.Name);
                var wear = EditorGUILayout.ToggleLeft(garment.Name + "  (" + garment.Slot + ", " + garment.Layer + ")", worn);
                if (wear != worn)
                {
                    if (wear)
                    {
                        // A body wears one garment per visual slot.
                        foreach (var other in preview.Catalog.OthersInSlot(garment))
                        {
                            chosen.Remove(other.Name);
                        }

                        chosen.Add(garment.Name);
                    }
                    else
                    {
                        chosen.Remove(garment.Name);
                    }

                    preview.Wear(chosen, chosenPaints, chosenAttachments);
                }
            }

            // One choice per paint category and slot, by its rule: underwear is always worn.
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Paint", EditorStyles.boldLabel);
            foreach (var group in preview.Catalog.Paints.Where(paint => paint != null).GroupBy(paint => (paint.Category, paint.Slot)))
            {
                var required = AppearanceRules.For(group.Key.Category).Required;
                var choices = (required ? new string[0] : new[] { "none" }).Concat(group.Select(paint => paint.Name)).ToArray();
                var current = System.Array.FindIndex(choices, name => chosenPaints.Contains(name));
                if (current < 0)
                {
                    current = 0;
                }

                var label = group.Key.Category + (group.Key.Slot.Length > 0 ? " (" + group.Key.Slot + ")" : string.Empty);
                var picked = EditorGUILayout.Popup(label, current, choices);
                if (picked != current)
                {
                    foreach (var paint in group)
                    {
                        chosenPaints.Remove(paint.Name);
                    }

                    if (required || picked > 0)
                    {
                        chosenPaints.Add(choices[picked]);
                    }

                    preview.Wear(chosen, chosenPaints, chosenAttachments);
                }
            }

            // One attachment per socket.
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Attachments", EditorStyles.boldLabel);
            foreach (var attachment in preview.Catalog.Attachments)
            {
                var held = chosenAttachments.Contains(attachment.Name);
                var hold = EditorGUILayout.ToggleLeft(attachment.Name + "  (" + attachment.Socket + ")", held);
                if (hold != held)
                {
                    chosenAttachments.RemoveWhere(name => preview.Catalog.AttachmentNamed(name)?.Bone == attachment.Bone);
                    if (hold)
                    {
                        chosenAttachments.Add(attachment.Name);
                    }

                    preview.Wear(chosen, chosenPaints, chosenAttachments);
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Motion", EditorStyles.boldLabel);
            foreach (WardrobePreview.Motion motion in System.Enum.GetValues(typeof(WardrobePreview.Motion)))
            {
                if (GUILayout.Toggle(preview.Stress == null && preview.Playing == motion, motion.ToString(), EditorStyles.miniButton)
                    && (preview.Stress != null || preview.Playing != motion))
                {
                    preview.Play(motion);
                    meter.Reset();
                }
            }

            EditorGUILayout.LabelField("Stress motion", EditorStyles.boldLabel);
            foreach (var motion in ClothStressMotion.All)
            {
                if (GUILayout.Toggle(preview.Stress == motion, motion.Name, EditorStyles.miniButton) && preview.Stress != motion)
                {
                    preview.Play(motion);
                    meter.Reset();
                    lastStressTime = 0f;
                }
            }

            timeScale = EditorGUILayout.Popup("Playback", timeScale, TimeScaleNames);
            preview.Springs = EditorGUILayout.ToggleLeft("Springs (off: the target pose alone)", preview.Springs);
            using (new EditorGUILayout.HorizontalScope())
            {
                paused = EditorGUILayout.ToggleLeft("Paused", paused, GUILayout.Width(70f));
                using (new EditorGUI.DisabledScope(!paused))
                {
                    if (GUILayout.Button("Step 1/60 s"))
                    {
                        Advance(1f / 60f);
                    }
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Speed", preview.Speed.ToString("0.0") + " m/s");
            EditorGUILayout.LabelField("Drawn", string.Join(", ", preview.Worn.Select(garment => garment.Name)));
            EditorGUILayout.LabelField("Painted", string.Join(", ", preview.Painted.Select(paint => paint.Name)));
            EditorGUILayout.LabelField("Held", string.Join(", ", preview.Held.Select(attachment => attachment.Name)));
            EditorGUILayout.LabelField("Cloth", !preview.Solver.IsActive
                ? "none"
                : preview.Solver.CurrentDetail + (preview.Solver.CurrentDetail == ClothDetail.Spring
                    ? ", " + preview.Solver.SpringWeight.ToString("0.00") + (preview.Solver.Sleeps ? ", sleeping" : string.Empty)
                    : string.Empty));
            if (preview.Stress != null)
            {
                EditorGUILayout.LabelField("Time", preview.StressTime.ToString("0.00") + " of " + preview.Stress.Seconds.ToString("0.0") + " s");
            }

            var report = meter.Report;
            EditorGUILayout.LabelField("Through cloth", meter.LastPoked + " now, " + report.Poked + " at most, "
                + (report.PokeDepth * 1000f).ToString("0") + " mm");
            EditorGUILayout.LabelField("Robe through cloak", report.LayerPoked + ", " + (report.LayerPokeDepth * 1000f).ToString("0") + " mm");
            EditorGUILayout.LabelField("Jerk", report.JerkRms.ToString("0") + " m/s^3 RMS");
            EditorGUILayout.LabelField("Flare, settle", (report.Flare * 100f).ToString("0.0") + " cm, " + report.SettleSeconds.ToString("0.00") + " s");
            EditorGUILayout.LabelField("Cloak pushed", (report.CloakPushed * 100f).ToString("0") + "% of steady frames, "
                + report.CloakPushDegrees.ToString("0") + " degrees at most");
            DrawTuning();
        }

        // Sliders for the springs of every kind of cloth the body wears, which apply at once.
        private void DrawTuning()
        {
            EditorGUILayout.Space();
            tuning = EditorGUILayout.Foldout(tuning, "Tune the springs", true);
            if (!tuning)
            {
                return;
            }

            foreach (var kind in Kinds)
            {
                if (!preview.Solver.ProfileOf(kind).HasValue)
                {
                    continue;
                }

                EditorGUILayout.LabelField(kind.ToString(), EditorStyles.boldLabel);
                var profile = preview.ProfileOf(kind);
                var tuned = profile;
                tuned.FrequencyRoot = EditorGUILayout.Slider("Hz at root", profile.FrequencyRoot, 0.5f, 10f);
                tuned.FrequencyTip = EditorGUILayout.Slider("Hz at tip", profile.FrequencyTip, 0.5f, 10f);
                tuned.DampingRoot = EditorGUILayout.Slider("Damping at root", profile.DampingRoot, 0.05f, 1.5f);
                tuned.DampingTip = EditorGUILayout.Slider("Damping at tip", profile.DampingTip, 0.05f, 1.5f);
                tuned.ConeRoot = EditorGUILayout.Slider("Cone at root", profile.ConeRoot, 5f, 90f);
                tuned.ConeTip = EditorGUILayout.Slider("Cone at tip", profile.ConeTip, 5f, 90f);
                tuned.Twist = EditorGUILayout.Slider("Twist", profile.Twist, 0f, 45f);
                tuned.Gravity = EditorGUILayout.Slider("Gravity", profile.Gravity, 0f, 3f);
                tuned.SpeedLean = EditorGUILayout.Slider("Wind per m/s", profile.SpeedLean, 0f, 20f);
                tuned.SpeedLeanLimit = EditorGUILayout.Slider("Wind at most", profile.SpeedLeanLimit, 0f, 100f);
                if (!tuned.Equals(profile))
                {
                    preview.Tune(kind, tuned);
                }

                if (GUILayout.Button("Reset " + kind))
                {
                    preview.Tune(kind, ClothProfile.For(kind));
                }
            }

            if (GUILayout.Button("Log profiles"))
            {
                foreach (var kind in Kinds)
                {
                    var profile = preview.ProfileOf(kind);
                    Debug.Log("Cloth profile " + kind + ": " + JsonUtility.ToJson(profile));
                }
            }
        }

        private void DrawView(Rect area)
        {
            if (preview == null || area.width < 2f || area.height < 2f)
            {
                return;
            }

            var current = Event.current;
            if (current.type == EventType.MouseDrag && area.Contains(current.mousePosition))
            {
                yaw += current.delta.x * 0.5f;
                pitch = Mathf.Clamp(pitch + current.delta.y * 0.3f, -20f, 80f);
                current.Use();
            }
            else if (current.type == EventType.ScrollWheel && area.Contains(current.mousePosition))
            {
                distance = Mathf.Clamp(distance * (1f + current.delta.y * 0.05f), 0.6f, 12f);
                current.Use();
            }

            if (current.type != EventType.Repaint)
            {
                return;
            }

            var width = Mathf.Max(1, (int)area.width);
            var height = Mathf.Max(1, (int)area.height);
            if (texture == null || texture.width != width || texture.height != height)
            {
                if (texture != null)
                {
                    texture.Release();
                    DestroyImmediate(texture);
                }

                texture = new RenderTexture(width, height, 24) { hideFlags = HideFlags.HideAndDontSave, antiAliasing = 4 };
            }

            previewCamera.aspect = area.width / area.height;
            AimCamera();
            preview.Render(previewCamera, texture);
            GUI.DrawTexture(area, texture, ScaleMode.StretchToFill, false);
        }
    }
}
