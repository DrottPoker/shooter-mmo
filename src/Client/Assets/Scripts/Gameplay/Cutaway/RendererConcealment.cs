using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The renderers of a character's view that the building cutaway conceals while the character
    // stands on a hidden storey. None of them draws, also one that arrives later, such as a body or
    // a garment: a call while concealed collects them again when the root's hierarchy count
    // changed or RecollectSeconds passed since the last collect, which also catches a renderer
    // swapped for another without a change of the count. Between collects a call costs a
    // comparison. The view's GameObject stays active, so it keeps moving and animating. Only the
    // cutaway uses Renderer.forceRenderingOff, so a view's own switches, such as a corpse's
    // renderer.enabled, stay its own.
    public sealed class RendererConcealment
    {
        public const float RecollectSeconds = 0.1f;

        private readonly List<Renderer> renderers = new List<Renderer>();
        private int appliedHierarchyCount = -1;
        private float sinceCollect;

        public bool IsConcealed { get; private set; }

        // Conceals or reveals every renderer below the root, the root's own included. The time
        // since the last call moves the clock of the next collect. True when it collected the
        // renderers again, so a caller can collect what else it conceals with them.
        public bool Apply(Transform root, bool concealed, float deltaTime)
        {
            if (root == null)
            {
                return false;
            }

            if (concealed)
            {
                sinceCollect += Mathf.Max(0f, deltaTime);
                if (IsConcealed
                    && appliedHierarchyCount == root.hierarchyCount
                    && sinceCollect < RecollectSeconds)
                {
                    return false;
                }

                root.GetComponentsInChildren(true, renderers);
                SetForceRenderingOff(true);
                appliedHierarchyCount = root.hierarchyCount;
                sinceCollect = 0f;
                IsConcealed = true;
                return true;
            }

            if (!IsConcealed)
            {
                return false;
            }

            root.GetComponentsInChildren(true, renderers);
            SetForceRenderingOff(false);
            renderers.Clear();
            appliedHierarchyCount = -1;
            sinceCollect = 0f;
            IsConcealed = false;
            return true;
        }

        private void SetForceRenderingOff(bool value)
        {
            for (var index = 0; index < renderers.Count; index++)
            {
                var renderer = renderers[index];
                if (renderer != null)
                {
                    renderer.forceRenderingOff = value;
                }
            }
        }
    }
}
