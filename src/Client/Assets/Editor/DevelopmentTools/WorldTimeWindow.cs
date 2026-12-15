using Mmorpg.Client.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // A Play Mode preview, local to the loaded World. Never changes the session or the asset.
    public sealed class WorldTimeWindow : EditorWindow
    {
        private WorldPlaceEnvironment environment;

        [MenuItem("MMORPG/Tools/World Time")]
        private static void Open()
        {
            GetWindow<WorldTimeWindow>("World Time");
        }

        private void OnInspectorUpdate()
        {
            if (Application.isPlaying && environment == null)
            {
                environment = FindAnyObjectByType<WorldPlaceEnvironment>();
            }

            Repaint();
        }

        private void OnDisable()
        {
            if (environment != null && environment.PreviewSource == TimePreviewSource.Editor)
            {
                environment.ResumeWorldTime();
            }
        }

        private void OnGUI()
        {
            if (environment == null || !Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter a World in Play Mode to preview the sky.", MessageType.Info);
                return;
            }

            float seconds = environment.CycleSeconds;
            int minutes = WorldTime.Minute(seconds);
            EditorGUILayout.LabelField(
                environment.PreviewSource != TimePreviewSource.None ? "Local preview" : "World clock",
                $"{minutes / 60:00}:{minutes % 60:00}", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            float value = GUILayout.HorizontalSlider(seconds, 0f, WorldTime.Period);
            if (EditorGUI.EndChangeCheck())
            {
                Preview(value, 0f);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                PreviewButton("Sunrise", WorldTime.Sunrise);
                PreviewButton("Noon", WorldTime.Period / 2f);
                PreviewButton("Sunset", WorldTime.Sunset);
                PreviewButton("Midnight", 0f);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                PreviewButton("Pause", seconds);
                PreviewButton("60x", seconds, 60f);
                if (GUILayout.Button("Resume world time"))
                {
                    environment.ResumeWorldTime();
                }
            }

            if (environment.IsUnderground)
            {
                EditorGUILayout.HelpBox("Underground lighting stays fixed. Return to the surface to see the sky.", MessageType.Info);
            }
        }

        private void PreviewButton(string label, float seconds, float speed = 0f)
        {
            if (GUILayout.Button(label))
            {
                Preview(seconds, speed);
            }
        }

        private void Preview(float seconds, float speed)
        {
            environment.PreviewTime(TimePreviewSource.Editor, seconds, speed);
        }
    }
}
