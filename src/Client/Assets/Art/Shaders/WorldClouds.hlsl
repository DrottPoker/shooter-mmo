#ifndef MMORPG_WORLD_CLOUDS_INCLUDED
#define MMORPG_WORLD_CLOUDS_INCLUDED

float3 _WorldCloudLight;
float3 _WorldCloudShade;
float _WorldCloudCoverage;
TEXTURE2D(_WorldCloudNoise);
SAMPLER(sampler_WorldCloudNoise);

// A curved layer keeps the silhouettes legible down to the horizon. Each wind
// displacement spans whole texture tiles per day so midnight has no seam.
float2 SkyNoise(float2 p)
{
    float2 f = frac(p - 0.5);
    float2 uv = p + f * (1.0 - f) * (2.0 * f - 1.0);
    return SAMPLE_TEXTURE2D(_WorldCloudNoise, sampler_WorldCloudNoise, uv / 256.0).rg;
}

float Billows(float2 p, float2 flow, bool reflected)
{
    float2 warp = SkyNoise(p * 0.5 + flow) - 0.5;
    p += warp * 1.28;
    float n = SkyNoise(p + flow).r * 0.49;
    n += SkyNoise(p * 2.13 + flow * 2.0).g * 0.255;
    n += SkyNoise(p * 4.47 + flow * 4.0).r * 0.14;
    // The finer octaves are lost under the ripples.
    if (reflected)
        return n + 0.0575;
    n += SkyNoise(p * 9.17 + flow * 9.0).g * 0.075;
    n += SkyNoise(p * 18.9 + flow * 19.0).r * 0.04;
    return n;
}

float3 WorldClouds(float3 background, float3 ray)
{
    float h = saturate(ray.y);
    float2 plan = ray.xz / (0.21 + h);
    float2 flow = float2(256.0 * _WorldSun.w, 0.0);
    float sun = dot(ray, _WorldSun.xyz);
    float day = smoothstep(-0.17, 0.0, _WorldSun.y);
    float dawn = 1.0 - smoothstep(0.0, 0.36, abs(_WorldSun.y));
    float3 source = lerp(_WorldMoon, _WorldSun.xyz, day);
    float facing = dot(ray, source);
    float silver = pow(saturate(facing), 8.0);
    float warm = smoothstep(-0.25, 0.95, sun) * dawn;
    float3 light = lerp(_WorldCloudLight.rgb, _WorldGlow * 1.54, warm);
    float3 shade = lerp(_WorldCloudShade.rgb, _WorldZenith, (1.0 - h) * 0.22);
    // High veils stream across the lower, rounder banks.
    float2 streak = float2(dot(plan, float2(0.8, 0.6)), dot(plan, float2(-0.6, 0.8))) * float2(3.2, 13.5);
    streak += (SkyNoise(plan * 3.9 - flow) - 0.5) * 2.7 + SkyNoise(plan * 11.7 - flow * 3.0);
    float wisps = SkyNoise(streak - flow).g * 0.49
                + SkyNoise(streak * 2.6 - flow * 3.0).r * 0.31
                + SkyNoise(streak * 5.2 - flow * 5.0).g * 0.20;
    float veil = smoothstep(0.47, 0.88, wisps) * saturate(_WorldCloudCoverage * 2.0);
    background = lerp(background, light, veil * 0.16 * smoothstep(0.01, 0.25, h));

    float2 p = plan * 3.6;
    float density = Billows(p, flow, false);
    float base = lerp(1.05, 0.085, _WorldCloudCoverage);
    float mask = smoothstep(base - 0.048, base + 0.039, density);
    // Sample toward the illuminant for the bright edge of each bank.
    float2 delta = source.xz * 0.53 - plan * 0.095;
    float nearby = Billows(p + delta, flow, false);
    float depth = smoothstep(base, base + 0.24, density);
    float highlight = saturate(0.57 + (density - nearby) * 2.7 - depth * 0.31);
    float rim = (1.0 - depth) * (0.13 + 0.51 * silver + 0.16 * warm);
    float3 body = lerp(shade, light, highlight * (1.0 - dawn * 0.54));
    body += light * rim * (0.68 + silver);
    body = lerp(body, _WorldHorizon, 0.45 * pow(1.0 - h, 5.0));
    float transmission = 1.0 - 0.56 * smoothstep(0.99, 1.0, facing);
    return lerp(background, body, mask * smoothstep(0.002, 0.105, h) * lerp(0.78, 1.0, depth) * transmission);
}

#endif
