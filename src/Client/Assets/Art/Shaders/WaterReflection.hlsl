#ifndef MMORPG_WATER_REFLECTION_INCLUDED
#define MMORPG_WATER_REFLECTION_INCLUDED

#include "WorldClouds.hlsl"

float _WaterReflectScene;
TEXTURE2D_X(_WaterReflectedFalls);

// Zero alpha means no waterfall. Compare its eye depth against the solid scene
// at the same coordinate, so a bridge or a character still hides the fall.
float ReflectionDepth(float2 uv, out half4 fall)
{
    float solid = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
    fall = SAMPLE_TEXTURE2D_X_LOD(_WaterReflectedFalls, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(uv), 0);
    if (fall.a <= 0 || fall.a >= solid)
        fall = 0;
    return fall.a > 0 ? fall.a : solid;
}

half3 ReflectedSky(float3 ray, half3 horizon, half3 ambient)
{
    ray.y = abs(ray.y);
    float3 sky = WorldAtmosphere(ray);
    float2 plan = ray.xz / (0.21 + ray.y);
    float density = Billows(plan * 3.6, float2(256.0 * _WorldSun.w, 0), true);
    float base = lerp(1.05, 0.085, _WorldCloudCoverage);
    float cover = smoothstep(base - 0.11, base + 0.125, density) * smoothstep(0.008, 0.15, ray.y);
    float dusk = 1 - smoothstep(0.0, 0.36, abs(_WorldSun.y));
    float warm = smoothstep(-0.25, 0.95, dot(ray, _WorldSun.xyz)) * dusk;
    float3 light = lerp(_WorldCloudLight, _WorldGlow * 1.54, warm);
    float3 cloud = lerp(light, _WorldCloudShade, smoothstep(base - 0.08, base + 0.24, density) * 0.83);
    half3 result = lerp(sky, cloud, cover * 0.65);
    if (_WorldSkyActive < 0.5)
    {
        result = _WaterUnderground > 0.5 ? ambient * half3(0.23, 0.39, 0.54)
            : lerp(GlossyEnvironmentReflection(ray, 0.08, 1), horizon, 0.45);
    }
    return result;
}

// March the reflected ray through opaque depth. The perspective divide happens after
// advancing in meters. Uncertain silhouettes and screen edges fade back to the sky.
half3 ReflectWaterScene(float3 positionWS, float3 ray, half3 sky)
{
    half3 result = sky;

    float4 start = ComputeScreenPos(TransformWorldToHClip(positionWS));
    int steps = _WaterReflectScene > 0.5 && ray.y >= 0.012 && start.w < 40 && unity_OrthoParams.w == 0 ? 17 : 0;
    float4 stepCS = ComputeScreenPos(mul(UNITY_MATRIX_VP, float4(ray, 0)));
    float previous = 0.04;
    float stride = 0.13;
    [loop]
    for (int i = 0; i < steps; i++)
    {
        float travel = previous + stride;
        float4 p = start + stepCS * travel;
        float2 uv = p.xy / max(p.w, 0.001);
        if (p.w < _ProjectionParams.y || any(uv <= 0) || any(uv >= 1))
            break;
        half4 fall;
        float delta = p.w - ReflectionDepth(uv, fall);
        if (delta >= 0)
        {
            // Refine the first crossing only. Reject foreground occluders and hits
            // that would project below the surface.
            float nearT = previous;
            [unroll]
            for (int j = 0; j < 5; j++)
            {
                float mid = (nearT + travel) * 0.5;
                float4 q = start + stepCS * mid;
                float2 probe = q.xy / q.w;
                half4 candidate;
                float error = q.w - ReflectionDepth(probe, candidate);
                if (error >= 0)
                {
                    travel = mid;
                    delta = error;
                    uv = probe;
                    fall = candidate;
                }
                else
                    nearT = mid;
            }

            float2 edge = min(uv, 1 - uv);
            float trust = smoothstep(0.0, 0.065, min(edge.x, edge.y));
            trust *= 1 - smoothstep(0.09, 0.26 + stride * 0.13, delta);
            trust *= smoothstep(0.05, 0.28, travel) * (1 - smoothstep(14, 30, travel));
            trust *= smoothstep(0.012, 0.085, ray.y) * (1 - smoothstep(28, 40, start.w));
            half3 scene = SAMPLE_TEXTURE2D_X_LOD(_CameraOpaqueTexture, sampler_LinearClamp,
                UnityStereoTransformScreenSpaceTex(uv), 0).rgb;
            result = lerp(sky, fall.a > 0 ? fall.rgb : scene, trust);
            break;
        }
        previous = travel;
        stride *= 1.28;
    }
    return result;
}

#endif
