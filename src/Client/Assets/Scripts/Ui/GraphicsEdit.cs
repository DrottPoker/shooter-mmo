using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Only the display changes during a preview. The rest of the draft waits for Keep.
    internal sealed class GraphicsEdit
    {
        private const int PreviewSeconds = 15;
        private readonly IGraphicsOutput output;
        private GraphicsOptions original;
        private float deadline;

        public GraphicsEdit(IGraphicsOutput graphics)
        {
            output = graphics;
        }

        public GraphicsOptions Draft;
        public IReadOnlyList<Vector2Int> Sizes { get; private set; }
        public bool CanSetDisplay => output.CanSetDisplay && Sizes.Count > 0;
        public bool Changed => !Draft.Equals(original);
        public bool Previewing { get; private set; }

        public void Begin()
        {
            original = output.Read();
            Draft = original;
            Sizes = output.Resolutions();
        }

        public void SetMode(FullScreenMode mode)
        {
            Draft.Mode = mode;
            // A resized window may have a size that the monitor does not advertise.
            if (mode != FullScreenMode.Windowed && Sizes.Count > 0 && !Sizes.Contains(Draft.Size))
            {
                Draft.Size = Sizes[Sizes.Count - 1];
            }
        }

        public void Reset()
        {
            Draft = GraphicsOptions.Defaults(original.Mode, original.Size);
        }

        public void Apply(float now)
        {
            if (Previewing || !Changed)
            {
                return;
            }

            var current = output.Read();
            if (CanSetDisplay && !Draft.SameDisplay(original) && !Draft.SameDisplay(current))
            {
                original = current;
                deadline = now + PreviewSeconds;
                Previewing = true;
                output.SetDisplay(Draft);
                return;
            }

            Save(current);
        }

        public int SecondsLeft(float now)
        {
            return Mathf.Max(0, Mathf.CeilToInt(deadline - now));
        }

        public void Keep(float now)
        {
            if (!Previewing)
            {
                return;
            }

            if (now >= deadline)
            {
                Revert();
                return;
            }

            Previewing = false;
            Save(output.Read());
        }

        public void Revert()
        {
            if (Previewing)
            {
                Previewing = false;
                output.SetDisplay(original);
                Draft = original;
            }
        }

        private void Save(GraphicsOptions actual)
        {
            // The OS may have chosen the nearest available size.
            Draft.Mode = actual.Mode;
            Draft.Size = actual.Size;
            output.Save(Draft);
            original = Draft;
        }
    }
}
