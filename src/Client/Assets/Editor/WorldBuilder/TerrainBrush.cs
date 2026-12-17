using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Editor
{
    // The swept disc of a stroke. Sample the whole line so the result is independent of frame rate.
    internal sealed class TerrainBrush
    {
        private readonly Vector2[] points;
        private readonly float radius;
        private readonly float inner;
        private readonly float height;
        private readonly bool level;

        private TerrainBrush(TerrainStroke stroke)
        {
            Stroke = stroke;
            radius = stroke.Radius;
            inner = stroke.Hardness * radius;
            level = stroke.Level;
            height = level ? stroke.transform.position.y : stroke.Height;
            points = stroke.Points.Select(point => WorldBuilderGeometry.Planar(
                stroke.transform.TransformPoint(new Vector3(point.x, 0f, point.y)))).ToArray();
            var bounds = WorldBuilderGeometry.Bounds(points);
            Bounds = Rect.MinMaxRect(bounds.xMin - radius, bounds.yMin - radius, bounds.xMax + radius, bounds.yMax + radius);
        }

        public TerrainStroke Stroke { get; }
        public Rect Bounds { get; }

        public static List<TerrainBrush> Collect(Scene scene, List<WorldBuilderIssue> issues = null)
        {
            var brushes = new List<TerrainBrush>();
            foreach (var stroke in WorldBuilder.Shapes<TerrainStroke>(scene))
            {
                if (stroke.Points.Count == 0 || !float.IsFinite(stroke.Radius) || stroke.Radius < 0.5f
                    || !float.IsFinite(stroke.Height) || !(stroke.Hardness >= 0f && stroke.Hardness <= 1f)
                    || stroke.Points.Any(point => !float.IsFinite(point.x) || !float.IsFinite(point.y)))
                {
                    issues?.Add(new WorldBuilderIssue(stroke, "A stroke needs finite points and height, a radius of at least 0.5 m and hardness from 0 to 1."));
                    continue;
                }

                brushes.Add(new TerrainBrush(stroke));
            }

            return brushes;
        }

        public bool Reaches(Terrain terrain)
        {
            var origin = terrain.GetPosition();
            var size = terrain.terrainData.size;
            return Bounds.xMin <= origin.x + size.x && Bounds.xMax >= origin.x
                && Bounds.yMin <= origin.z + size.z && Bounds.yMax >= origin.z;
        }

        // A click is a single segment whose ends coincide.
        public int SegmentCount => Mathf.Max(1, points.Length - 1);

        public Rect SegmentBounds(int index)
        {
            var start = points[index];
            var end = points[Mathf.Min(index + 1, points.Length - 1)];
            var min = Vector2.Min(start, end) - Vector2.one * radius;
            var max = Vector2.Max(start, end) + Vector2.one * radius;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        public float Weight(int index, Vector2 point)
        {
            var distance = WorldBuilderGeometry.DistanceToSegment(points[index], points[Mathf.Min(index + 1, points.Length - 1)], point);
            if (distance > radius)
            {
                return 0f;
            }

            return distance <= inner ? 1f : WorldBuilderGeometry.Smooth01((radius - distance) / (radius - inner));
        }

        public float Apply(float ground, float weight)
        {
            return Mathf.Lerp(ground, level ? height : ground + height, weight);
        }
    }
}
