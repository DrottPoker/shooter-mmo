#ifndef MMORPG_WORLD_CLOUDS_INCLUDED
#define MMORPG_WORLD_CLOUDS_INCLUDED

float3 _WorldCloudLight;
float3 _WorldCloudShade;
float _WorldCloudCoverage;
TEXTURE2D(_WorldCloudNoise);
SAMPLER(sampler_WorldCloudNoise);

float2 SkyNoise(float2 p)
{
    float2 f = frac(p - 0.5);
    float2 uv = p + f * (1.0 - f) * (2.0 * f - 1.0);
    return SAMPLE_TEXTURE2D(_WorldCloudNoise, sampler_WorldCloudNoise, uv / 256.0).rg;
}

// Angular coordinates keep a bank at the same elevation and apparent size as it drifts.
float2 CloudCoordinates(float3 ray)
{
    float azimuth = atan2(ray.x, ray.z);
    return float2(frac(azimuth / TWO_PI - _WorldSun.w) * 360, degrees(asin(saturate(ray.y))));
}

// A low, broad base with a taller sunlit crown. All dimensions are in degrees.
// Evaluate a second point just below to distinguish shadowed bases from bright tops.
float2 Bank(float2 p, float center, float base, float width, float height)
{
    float dx = (p.x - center) / width;
    float2 dy = (p.y - base - float2(0, 0.58)) / height;
    dy = max(dy, -dy * 3.15);
    return dx * dx + dy * dy;
}

// Leave clear air at the wrap and between groups, including the distant ones.
float2 CloudShape(float2 p)
{
    float2 shape = Bank(p, 32, 7, 19, 5);
    shape = min(shape, Bank(p, 38, 9, 8, 8));
    shape = min(shape, Bank(p, 79, 14, 14, 3.5));
    shape = min(shape, Bank(p, 125, 5, 23, 4));
    shape = min(shape, Bank(p, 117, 6, 8, 6));
    shape = min(shape, Bank(p, 181, 10, 21, 6));
    shape = min(shape, Bank(p, 189, 13, 10, 8));
    shape = min(shape, Bank(p, 229, 6, 12, 3));
    shape = min(shape, Bank(p, 277, 11, 19, 5));
    shape = min(shape, Bank(p, 268, 12, 8, 6));
    shape = min(shape, Bank(p, 329, 7, 16, 3));
    shape = min(shape, Bank(p, 85, 30, 30, 8));
    shape = min(shape, Bank(p, 242, 38, 42, 12));
    return 1 - sqrt(shape);
}

float3 WorldClouds(float3 background, float3 ray, bool reflected)
{
    if (ray.y <= 0.0 || ray.y > 0.87 || _WorldCloudCoverage <= 0)
        return background;

    // Sample every scale in the same moving frame. No layer has its own clock.
    float2 p = CloudCoordinates(ray);
    float2 uv = p * float2(0.27, 0.36);
    float2 broad = SkyNoise(uv * 0.48) - 0.5;
    float2 clumps = SkyNoise(uv + broad * 0.65) - 0.5;
    float2 billows = SkyNoise(uv * 2.26 + clumps * 0.82) - 0.5;
    float2 fine = SkyNoise(uv * 4.93 + billows) - 0.5;
    float2 shape = CloudShape(p + broad * float2(3.2, 1.56) + clumps * float2(0.7, 0.77));
    float detail = dot(float4(broad.r, clumps.g, billows.r, fine.g), float4(0.39, 0.51, 0.28, 0.16));
    if (!reflected)
    {
        detail += (SkyNoise(uv * 10.37 + fine).r - 0.5) * 0.092;
        detail += (SkyNoise(uv * 22.1).g - 0.5) * 0.048;
    }
    float underside = smoothstep(-0.16, 0.58, shape.x - shape.y + billows.g * 0.21 + fine.r * 0.13 - detail * 0.22);
    float density = shape.x + detail + (_WorldCloudCoverage - 0.32) * 1.6;
    float mask = smoothstep(-0.16, 0.22 + underside * 0.09, density) * saturate(_WorldCloudCoverage * 5);
    mask *= smoothstep(0, 8, min(p.x, 360 - p.x)) * (1 - smoothstep(0.77, 0.87, ray.y));
    float depth = smoothstep(0.0, 0.98, density);
    float haze = smoothstep(0.015, 0.19, ray.y);

    float day = smoothstep(-0.17, 0, _WorldSun.y);
    float dusk = 1 - smoothstep(0.0, 0.37, abs(_WorldSun.y));
    float sun = dot(ray, _WorldSun.xyz);
    float facing = lerp(dot(ray, _WorldMoon), sun, day);
    float rim = pow(saturate(facing), 9) * (1 - depth);
    float warm = smoothstep(-0.25, 0.95, sun) * dusk;
    float3 light = lerp(_WorldCloudLight, _WorldGlow * 1.4, warm);
    float3 shade = lerp(_WorldCloudShade, _WorldZenith, 0.1);
    float highlight = saturate(0.625 + detail * 0.68 + clumps.r * 0.38 + billows.g * 0.23
        - depth * 0.23 - underside * 0.19 + fine.r * 0.11);
    float3 body = lerp(shade, light, highlight * (1 - dusk * 0.46));
    body += light * (0.21 * (1 - depth) + 0.66 * rim) * (1 - 0.76 * underside);
    float transmission = 1 - smoothstep(0.987, 1.0, facing) * 0.63;
    return lerp(background, body, mask * (0.45 + 0.51 * haze) * transmission);
}

#endif
