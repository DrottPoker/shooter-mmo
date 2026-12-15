using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // A small leader mark independent of the glyphs included in the HUD font.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class PartyCrown : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = GetPixelAdjustedRect();
            void Point(float x, float y)
            {
                mesh.AddVert(new Vector3(rect.x + x * rect.width, rect.y + y * rect.height), color, Vector2.zero);
            }

            Point(0.10f, 0f);
            Point(0f, 0.84f);
            Point(0.30f, 0.45f);
            Point(0.5f, 1f);
            Point(0.70f, 0.45f);
            Point(1f, 0.84f);
            Point(0.90f, 0f);
            mesh.AddTriangle(0, 1, 2);
            mesh.AddTriangle(2, 3, 4);
            mesh.AddTriangle(4, 5, 6);
            mesh.AddTriangle(0, 2, 4);
            mesh.AddTriangle(0, 4, 6);
        }
    }
}
