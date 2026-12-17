using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // One brush stroke in local XZ. Its height is applied once, even where the stroke crosses itself.
    [DisallowMultipleComponent]
    public sealed class TerrainStroke : WorldBuilderShape
    {
        [SerializeField, Min(0.5f)] private float radius = 6f;
        [SerializeField, Range(0f, 1f)] private float hardness = 0.25f;
        [Tooltip("Level the ground at the height of this object instead of adding a height.")]
        [SerializeField] private bool level;
        [Tooltip("Height in meters to add to the ground. Negative values lower it.")]
        [SerializeField] private float height = 1f;
        [SerializeField] private List<Vector2> points = new List<Vector2> { Vector2.zero };

        public float Radius => radius;
        public float Hardness => hardness;
        public bool Level => level;
        public float Height => height;
        public IReadOnlyList<Vector2> Points => points;
    }
}
