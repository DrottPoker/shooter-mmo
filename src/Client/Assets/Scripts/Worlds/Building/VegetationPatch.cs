using System;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    public enum PlantKind { Grass, Daisy, Buttercup, Violet, Cornflower }

    // One rooted clump. Grass and flowers occupy independent slots.
    [Serializable]
    public struct VegetationPlant
    {
        public int slot;
        public Vector3 root;
        public PlantKind kind;
        public float height;
        public float width;
        public Color32 tint;
        public bool wind;
        public bool onTerrain;
        public uint seed;

        public bool IsShortFill => slot >= VegetationPatch.FillStart;

        // Zero disables wind. The seed keeps the rhythm stable across patch rebuilds.
        public float WindKey => wind ? 1f + (seed >> 8) * (1f / 16777216f) : 0f;
    }

    // Scene data only. Meshes are transient, so Undo and a discarded scene need no asset repair.
    [DisallowMultipleComponent]
    public sealed class VegetationPatch : MonoBehaviour
    {
        public const int Size = 8;
        public const int Cells = 20;
        // Keep the original interleaved grass and flower slot numbers.
        public const int FillStart = Cells * Cells * 2;
        [SerializeField, HideInInspector] private VegetationPlant[] plants = Array.Empty<VegetationPlant>();
        [NonSerialized] private bool dirty;
        private Bounds bounds;

        public VegetationPlant[] Plants => plants;
        public Vector2Int Tile => VegetationField.Tile(plants.Length > 0 ? plants[0].root : transform.position);

        public void SetPlants(VegetationPlant[] value)
        {
            plants = value;
            dirty = true;
        }

        internal Bounds Bounds
        {
            get
            {
                if (dirty || bounds.size == Vector3.zero)
                {
                    bounds = new Bounds(plants[0].root, Vector3.zero);
                    foreach (var plant in plants)
                    {
                        bounds.Encapsulate(plant.root);
                    }

                    bounds.Expand(3f);
                    dirty = false;
                }

                return bounds;
            }
        }

        internal bool Dirty => dirty;

        private void OnValidate()
        {
            dirty = true;
        }
    }
}
