using System;
using Mmorpg.Client.Worlds;
using Unity.Mathematics;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    public enum VegetationLayer { Grass, Flowers, Mixed }
    public enum FlowerChoice { Wildflowers, Daisy, Buttercup, Violet, Cornflower }
    public enum VegetationPreset { Meadow, ShortGrass, WildGrass, Wildflowers, DryGrass, CoastalGrass, ForestFloor, Lawn }

    [Serializable]
    public sealed class VegetationBrush
    {
        public VegetationLayer layer = VegetationLayer.Mixed;
        public FlowerChoice flower = FlowerChoice.Wildflowers;
        public float radius = 4f;
        public float hardness = 0.65f;
        public float density = 0.35f;
        public float shortFill;
        public float flowerDensity = 0.035f;
        public float height = 0.23f;
        public float width = 0.039f;
        public float variation = 0.65f;
        public Color tint = new Color32(143, 184, 37, 255);
        public bool wind = true;
        public bool avoidWater = true;
        public bool avoidRoads = true;
        public bool followGround = true;

        public void SetPreset(VegetationPreset preset)
        {
            shortFill = preset == VegetationPreset.Lawn ? 1f : 0f;
            (height, width, density, flowerDensity, tint) = preset switch
            {
                VegetationPreset.Lawn => (0.12f, 0.026f, 1f, 0f, new Color32(131, 177, 42, 255)),
                VegetationPreset.ShortGrass => (0.10f, 0.019f, 0.22f, 0.01f, new Color32(152, 187, 56, 255)),
                VegetationPreset.WildGrass => (0.34f, 0.032f, 0.65f, 0.04f, new Color32(151, 174, 44, 255)),
                VegetationPreset.Wildflowers => (0.24f, 0.024f, 0.32f, 0.21f, new Color32(138, 178, 36, 255)),
                VegetationPreset.DryGrass => (0.23f, 0.022f, 0.28f, 0.01f, new Color32(209, 171, 75, 255)),
                VegetationPreset.CoastalGrass => (0.32f, 0.017f, 0.27f, 0.02f, new Color32(169, 185, 87, 255)),
                VegetationPreset.ForestFloor => (0.15f, 0.04f, 0.24f, 0.03f, new Color32(84, 146, 50, 255)),
                _ => (0.23f, 0.039f, 0.35f, 0.035f, new Color32(143, 184, 37, 255))
            };
        }

        internal void Validate()
        {
            if (!(radius >= 0.5f && radius <= 32f && hardness >= 0f && hardness <= 1f
                && density >= 0f && density <= 1f && flowerDensity >= 0f && flowerDensity <= 1f
                && shortFill >= 0f && shortFill <= 1f
                && height >= 0.03f && height <= 0.6f && width >= 0.004f && width <= 0.07f
                && variation >= 0f && variation <= 1f) || !Enum.IsDefined(typeof(VegetationLayer), layer)
                || !Enum.IsDefined(typeof(FlowerChoice), flower))
            {
                throw new ArgumentException("Choose valid vegetation brush settings.");
            }
        }

        internal const float Step = (float)VegetationPatch.Size / VegetationPatch.Cells;

        // Samples 0 and 1 retain the original roots. Each extra root gets a quarter cell.
        internal static Vector3 Candidate(int x, int z, int sample, out Unity.Mathematics.Random random)
        {
            var seed = math.hash(new int3(x, z, sample));
            random = new Unity.Mathematics.Random(seed == 0 ? 1u : seed);
            var u = random.NextFloat(0.06f, 0.94f);
            var v = random.NextFloat(0.06f, 0.94f);
            if (sample >= 2)
            {
                u = (u + (sample - 2) % 2) * 0.5f;
                v = (v + (sample - 2) / 2) * 0.5f;
            }

            return new Vector3((x + u) * Step, 0f, (z + v) * Step);
        }

        internal bool Matches(PlantKind kind)
        {
            return kind == PlantKind.Grass ? layer != VegetationLayer.Flowers
                : layer != VegetationLayer.Grass && (flower == FlowerChoice.Wildflowers || (int)kind == (int)flower);
        }

        internal VegetationPlant Plant(Vector3 point, int slot, bool flowers, Color ground, Unity.Mathematics.Random random)
        {
            var kind = flowers ? (flower == FlowerChoice.Wildflowers ? (PlantKind)random.NextInt(1, 5) : (PlantKind)flower)
                : PlantKind.Grass;
            var color = tint * (followGround ? ground : Color.white);
            color *= 1f + variation * random.NextFloat(-0.15f, 0.12f);
            color.a = 1f;
            var fill = slot >= VegetationPatch.FillStart;
            var baseHeight = fill ? Mathf.Min(height * 0.72f, 0.10f) : height;
            var baseWidth = fill ? Mathf.Min(width * 0.85f, 0.024f) : width;
            return new VegetationPlant
            {
                slot = slot,
                root = point,
                kind = kind,
                height = baseHeight * (flowers ? 1.24f : 1f) * (1f + variation * random.NextFloat(-0.36f, 0.36f)),
                width = baseWidth * (1f - variation * random.NextFloat(0f, 0.48f)),
                tint = color,
                wind = wind,
                seed = random.NextUInt()
            };
        }
    }
}
