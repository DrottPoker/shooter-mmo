#ifndef MMORPG_WATER_DISTURBANCES_INCLUDED
#define MMORPG_WATER_DISTURBANCES_INCLUDED

// The newest nearby footfalls, in the same world coordinates as the particle rings.
int _WaterImpulseCount;
float4 _WaterImpulses[8]; // still surface, normalized age
float4 _WaterMotions[8];  // heading, strength, selection distance

float2 WakeSlope(float3 position, out float foam)
{
    float2 slope = 0;
    foam = 0;
    [loop]
    for (int i = 0; i < _WaterImpulseCount; i++)
    {
        float4 impulse = _WaterImpulses[i];
        float3 offset = position - impulse.xyz;
        if (abs(offset.y) > 0.6 || dot(offset.xz, offset.xz) > 4)
            continue;

        float age = impulse.w;
        float3 motion = _WaterMotions[i].xyz;
        float2 delta = offset.xz + motion.xy * (age * 0.45 * motion.z);
        float radius = max(length(delta), 0.001);
        float2 direction = delta / radius;
        float behind = saturate(0.7 - 0.65 * dot(direction, motion.xy));
        float energy = (0.25 + 0.75 * motion.z) * behind * (1 - age) * smoothstep(0, 0.08, age);
        float wave = radius - (0.15 + age * (0.8 + motion.z * 0.6));
        float band = saturate(1 - abs(wave) * 3.8);
        slope += direction * (sin(24 * wave) * band * energy * 0.28);
        foam += band * energy * (0.3 + motion.z * 0.6);
    }
    return slope;
}

// Random phase per cell, with every ring fading before it reaches its cell edge.
float2 RainSlope(float2 position, float rain)
{
    if (rain <= 0)
        return 0;

    float2 cell = position * 1.65;
    float3 seed = frac(floor(cell).xyx * float3(0.1031, 0.1030, 0.0973));
    seed += dot(seed, seed.yzx + 33.33);
    float3 random = frac((seed.xxy + seed.yzz) * seed.zyx);
    float age = frac(WaterCycles(1.65) + random.z);
    float2 delta = frac(cell) - 0.5 + (random.xy - 0.5) * 0.32;
    float radius = max(length(delta), 0.001);
    float band = (radius - age * 0.32) * 30;
    return (delta / radius) * (rain * 0.17 * sin(band) * saturate(1 - abs(band) * 0.32)
        * (1 - age) * smoothstep(0, 0.18, age));
}

#endif
