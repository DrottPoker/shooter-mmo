using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Undo snapshots only the editable text. The last saved version lives on the window.
    internal sealed class CaveDraft : ScriptableObject
    {
        [SerializeField] private string text;
        public string Text => text;

        public static CaveDraft Create(string json)
        {
            var draft = CreateInstance<CaveDraft>();
            draft.hideFlags = HideFlags.HideAndDontSave;
            draft.text = json;
            return draft;
        }

        public void Change(string json, string label)
        {
            if (text == json)
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, label);
            text = json;
            Undo.IncrementCurrentGroup();
        }

        // Join sparse mouse events with overlapping stamps, including a flat step on
        // diagonal single-cell strokes. Two walkable cells cannot meet only at a point.
        public static void Extend(HashSet<Vector2Int> cells, Vector2Int from, Vector2Int to, int radius,
            System.Action<Vector2Int> onAdded = null)
        {
            void Add(Vector2Int p)
            {
                if (cells.Add(p))
                {
                    onAdded?.Invoke(p);
                }
            }

            var delta = to - from;
            var count = Mathf.Max(1, Mathf.Abs(delta.x), Mathf.Abs(delta.y));
            var previous = from;
            for (var i = 0; i <= count; i++)
            {
                var cell = Vector2Int.RoundToInt(Vector2.Lerp(from, to, i / (float)count));
                if (radius == 0 && previous.x != cell.x && previous.y != cell.y)
                {
                    Add(new Vector2Int(cell.x, previous.y));
                }

                for (var y = -radius; y <= radius; y++)
                {
                    for (var x = -radius; x <= radius; x++)
                    {
                        if (x * x + y * y <= radius * radius + radius / 2)
                        {
                            Add(cell + new Vector2Int(x, y));
                        }
                    }
                }

                previous = cell;
            }
        }
    }
}
