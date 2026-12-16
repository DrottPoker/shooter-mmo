using System;
using System.Collections.Generic;

namespace Mmorpg.WorldData.Worlds
{
    // A static bounding volume hierarchy for a validated World's places, transition ends or
    // opening click areas. A leaf retains its source index even after sorting the boxes.
    public sealed class WorldBoxIndex
    {
        private readonly Node[] nodes;

        public WorldBoxIndex(List<Box> boxes)
        {
            if (boxes == null)
            {
                throw new ArgumentNullException(nameof(boxes));
            }

            nodes = new Node[Math.Max(0, boxes.Count * 2 - 1)];
            if (boxes.Count != 0)
            {
                Build(boxes.ToArray(), 0, boxes.Count, 0);
            }
        }

        public static WorldBoxIndex Places(WorldPlaceDocument[] places)
        {
            var boxes = new List<Box>(places.Length);
            for (var index = 0; index < places.Length; index++)
            {
                var bounds = places[index].bounds;
                boxes.Add(new Box(index, bounds.minimumX, bounds.maximumX, 0f, 0f, bounds.minimumZ, bounds.maximumZ));
            }

            return new WorldBoxIndex(boxes);
        }

        public static WorldBoxIndex Transitions(WorldTransitionDocument[] transitions)
        {
            var boxes = new List<Box>(transitions.Length * WorldPlaces.TransitionEndCount);
            for (var transition = 0; transition < transitions.Length; transition++)
            {
                var ends = transitions[transition].ends;
                for (var end = 0; end < ends.Length; end++)
                {
                    if (WorldPlaces.CanBeEntered(ends[end]))
                    {
                        var volume = ends[end].volume;
                        boxes.Add(new Box(transition * WorldPlaces.TransitionEndCount + end,
                            volume.minimumX, volume.maximumX, volume.minimumY, volume.maximumY, volume.minimumZ, volume.maximumZ));
                    }
                }
            }

            return new WorldBoxIndex(boxes);
        }

        public bool TryFindTransitionEnd(float x, float y, float z, out int transition, out int end)
        {
            var index = Find(x, y, z);
            transition = index < 0 ? -1 : index / WorldPlaces.TransitionEndCount;
            end = index < 0 ? -1 : index % WorldPlaces.TransitionEndCount;
            return index >= 0;
        }

        // The lowest matching index wins if the tolerance of two click areas overlaps.
        public int Find(float x, float y, float z, float tolerance = 0f)
        {
            var match = -1;
            for (var i = 0; i < nodes.Length;)
            {
                ref readonly var node = ref nodes[i];
                ref readonly var box = ref node.Bounds;
                if (x >= box.MinX - tolerance && x <= box.MaxX + tolerance
                    && z >= box.MinZ - tolerance && z <= box.MaxZ + tolerance
                    && y >= box.MinY - tolerance && y <= box.MaxY + tolerance)
                {
                    if (box.Index >= 0 && (match < 0 || box.Index < match))
                    {
                        match = box.Index;
                    }

                    i++;
                }
                else
                {
                    i = node.After;
                }
            }

            return match;
        }

        // Append every box touching the horizontal square. Height never prevents prefetching.
        public void CollectNear(float x, float z, float distance, List<int> results)
        {
            for (var i = 0; i < nodes.Length;)
            {
                ref readonly var node = ref nodes[i];
                ref readonly var box = ref node.Bounds;
                if (x >= box.MinX - distance && x <= box.MaxX + distance
                    && z >= box.MinZ - distance && z <= box.MaxZ + distance)
                {
                    if (box.Index >= 0)
                    {
                        results.Add(box.Index);
                    }

                    i++;
                }
                else
                {
                    i = node.After;
                }
            }
        }

        // Split the longest horizontal extent at the median. Preorder storage lets queries
        // skip an entire subtree on a miss, without a stack or a per-query allocation.
        private int Build(Box[] boxes, int start, int count, int index)
        {
            var bounds = boxes[start];
            var next = index + 1;
            if (count > 1)
            {
                for (var i = start + 1; i < start + count; i++)
                {
                    var b = boxes[i];
                    bounds = new Box(-1, Math.Min(bounds.MinX, b.MinX), Math.Max(bounds.MaxX, b.MaxX),
                        Math.Min(bounds.MinY, b.MinY), Math.Max(bounds.MaxY, b.MaxY),
                        Math.Min(bounds.MinZ, b.MinZ), Math.Max(bounds.MaxZ, b.MaxZ));
                }

                var alongX = bounds.MaxX - bounds.MinX >= bounds.MaxZ - bounds.MinZ;
                Array.Sort(boxes, start, count, alongX ? ByX : ByZ);
                var left = count / 2;
                next = Build(boxes, start, left, next);
                next = Build(boxes, start + left, count - left, next);
            }

            nodes[index] = new Node(bounds, next);
            return next;
        }

        private static readonly IComparer<Box> ByX = Comparer<Box>.Create((a, b) => (a.MinX + a.MaxX).CompareTo(b.MinX + b.MaxX));
        private static readonly IComparer<Box> ByZ = Comparer<Box>.Create((a, b) => (a.MinZ + a.MaxZ).CompareTo(b.MinZ + b.MaxZ));

        private readonly struct Node
        {
            public readonly Box Bounds;
            public readonly int After;

            public Node(Box bounds, int after)
            {
                Bounds = bounds;
                After = after;
            }
        }

        public readonly struct Box
        {
            internal readonly int Index;
            internal readonly float MinX;
            internal readonly float MaxX;
            internal readonly float MinY;
            internal readonly float MaxY;
            internal readonly float MinZ;
            internal readonly float MaxZ;

            public Box(int index, float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
            {
                Index = index;
                MinX = minX;
                MaxX = maxX;
                MinY = minY;
                MaxY = maxY;
                MinZ = minZ;
                MaxZ = maxZ;
            }
        }
    }
}
