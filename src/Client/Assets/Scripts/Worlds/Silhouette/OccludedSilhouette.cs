using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // What OccludedSilhouetteRendererFeature draws a dark silhouette of where something hides it:
    // the renderers that carry the rendering layer bit below. Only the local player's character
    // is marked now; marking another object, such as a Mob, is one call to Mark. See
    // docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character Silhouette.
    public static class OccludedSilhouette
    {
        // The rendering layer bit of a marked renderer. It is added to the renderer's mask, so the
        // bits the renderer had keep their meaning.
        public const uint RenderingLayer = 1u << 30;

        // The stencil bit the feature marks the visible pixels of a marked renderer with. The water
        // uses bit 128 and URP's motion vectors bit 1.
        public const int StencilBit = 64;

        // Marks every MeshRenderer and SkinnedMeshRenderer below the root, enabled or not, and the
        // root's own.
        public static void Mark(Transform root)
        {
            if (root == null)
            {
                return;
            }

            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                {
                    renderer.renderingLayerMask |= RenderingLayer;
                }
            }
        }

        public static bool IsMarked(Renderer renderer)
        {
            return renderer != null && (renderer.renderingLayerMask & RenderingLayer) != 0;
        }
    }
}
