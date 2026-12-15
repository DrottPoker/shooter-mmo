#ifndef MMORPG_WORLD_ATMOSPHERE_INCLUDED
#define MMORPG_WORLD_ATMOSPHERE_INCLUDED

// Linear radiance shared by the sky and the two water passes. W is the wrapped cycle.
float4 _WorldSun;
float3 _WorldMoon;
float3 _WorldZenith;
float3 _WorldHorizon;
float3 _WorldGlow;
float _WorldSkyActive;

float3 WorldAtmosphere(float3 ray)
{
    float height = saturate(ray.y);
    float nearHorizon = pow(1.0 - height, 4.5);
    float toward = dot(ray, _WorldSun.xyz);
    float dusk = 1.0 - smoothstep(0.0, 0.39, abs(_WorldSun.y));
    float warm = smoothstep(-0.15, 0.93, toward);
    float3 horizon = lerp(_WorldHorizon, _WorldGlow, warm * dusk * 0.72);
    float3 sky = lerp(_WorldZenith, horizon, nearHorizon);
    // Warmth lingers above the horizon after the sun has set.
    sky += _WorldGlow * (pow(saturate(toward), 7.0) * (0.13 + dusk * 0.61));
    sky += float3(0.078, 0.15, 0.31) * pow(saturate(dot(ray, _WorldMoon)), 18.0)
         * (1.0 - smoothstep(-0.22, 0.01, _WorldSun.y));
    return sky;
}

float3 WorldWaterReflection(float3 ray, float3 fallback)
{
    if (_WorldSkyActive < 0.5)
        return fallback;

    ray.y = abs(ray.y);
    return WorldAtmosphere(ray);
}

#endif
