using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    [CustomEditor(typeof(TerrainStroke))]
    internal sealed class TerrainStrokeEditor : OutlineShapeEditor
    {
        protected override string OutlineProperty => "points";
        protected override bool Closed => false;
        protected override int MinimumPoints => 1;
        protected override string Hint => "Move the object to move the stroke. Level uses its world height. Disable it to see the ground without it.";

        public override void OnInspectorGUI()
        {
            EditorGUILayout.HelpBox(Hint + " Drag a point, Shift+click a segment to add a point or Ctrl+click a point to remove it.", MessageType.Info);
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("radius"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("hardness"));
            var level = serializedObject.FindProperty("level");
            EditorGUILayout.PropertyField(level);
            if (!level.boolValue)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("height"));
            }

            EditorGUILayout.PropertyField(serializedObject.FindProperty("points"), true);
            serializedObject.ApplyModifiedProperties();
        }

        protected override void OnSceneGUI()
        {
            var stroke = (TerrainStroke)target;
            using (new Handles.DrawingScope(WorldBuilderHandles.LineColor))
            {
                foreach (var point in stroke.Points)
                {
                    var center = stroke.transform.TransformPoint(new Vector3(point.x, 0f, point.y));
                    Handles.DrawWireDisc(center, Vector3.up, stroke.Radius);
                }
            }

            base.OnSceneGUI();
        }
    }
}
