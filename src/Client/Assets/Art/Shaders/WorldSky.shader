Shader "MMORPG/World Sky"
{
    Properties
    {
        _CloudNoise("Cloud noise", 2D) = "gray" {}
        _CloudLight("Sunlit cloud", Color) = (1, 1, 1, 1)
        _CloudShade("Cloud shadow", Color) = (0.5, 0.6, 0.8, 1)
        _CloudCoverage("Coverage", Range(0, 1)) = 0.53
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "WorldAtmosphere.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CloudLight;
                float4 _CloudShade;
                float _CloudCoverage;
            CBUFFER_END
            #include "WorldClouds.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 ray : TEXCOORD0;
            };

            Varyings Vertex(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(positionOS);
                output.ray = positionOS;
                return output;
            }

            // Scatter stars in 3D direction space to avoid any pole or cube-face seam.
            float StarField(float3 ray, float frequency)
            {
                float3 p = ray * frequency;
                float3 cell = floor(p);
                float3 hash = frac(cell * float3(0.1031, 0.11369, 0.13787));
                hash += dot(hash, hash.yzx + 19.19);
                float seed = frac((hash.x + hash.y) * hash.z);
                float distanceToStar = length(frac(p) - 0.5);
                float pointSize = clamp(length(fwidth(p)) * 0.67, 0.095, 0.34);
                float star = 1.0 - smoothstep(0.0, pointSize, distanceToStar);
                return star * smoothstep(0.76, 1.0, seed) * (0.56 + 1.6 * smoothstep(0.95, 1.0, seed));
            }

            float3 Discs(float3 ray)
            {
                float3 sun = _WorldSun.xyz;
                float solar = length(ray - sun);
                float lunar = length(ray - _WorldMoon);
                float pixel = max(0.0004, length(fwidth(ray)) * 0.42);
                float disc = 1.0 - smoothstep(0.029 - pixel, 0.029 + pixel, solar);
                float3 light = lerp(float3(1.0, 0.61, 0.18), float3(1.0, 0.96, 0.79), smoothstep(0.0, 0.3, sun.y));
                float glow = 0.68 * exp(-solar * 10.0) + 1.3 * exp(-solar * 45.0);
                float3 color = (disc * 5.2 + glow) * light * smoothstep(-0.07, 0.012, sun.y);

                float moon = 1.0 - smoothstep(0.039 - pixel, 0.039 + pixel, lunar);
                float3 right = normalize(cross(float3(0, 1, 0), _WorldMoon));
                float2 uv = float2(dot(ray, right), dot(ray, cross(_WorldMoon, right))) / 0.039;
                float relief = SkyNoise(uv * 3.0).r * 0.62 + SkyNoise(uv * 7.0).g * 0.26 + SkyNoise(uv * 15.0).r * 0.12;
                float maria = smoothstep(0.43, 0.67, relief);
                float limb = sqrt(saturate(1.0 - dot(uv, uv)));
                float halo = 0.29 * exp(-lunar * 11.0) + 0.24 * exp(-lunar * 40.0);
                float moonlight = moon * (0.72 + 0.41 * limb - 0.66 * maria) + halo;
                return color + moonlight * float3(0.62, 0.84, 1.0) * smoothstep(-0.04, 0.08, -sun.y);
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 ray = normalize(input.ray);
                float3 color = WorldAtmosphere(ray);
                float night = 1.0 - smoothstep(-0.33, -0.035, _WorldSun.y);
                float stars = StarField(ray, 55.0) * 1.8 + StarField(ray, 107.0) * 0.71;
                color += float3(0.88, 0.94, 1.0) * stars * night * smoothstep(0.01, 0.2, ray.y);
                color += Discs(ray) * smoothstep(-0.016, 0.008, ray.y);
                color = WorldClouds(color, ray);
                return half4(lerp(_WorldHorizon, color, smoothstep(-0.06, 0.012, ray.y)), 1.0);
            }
            ENDHLSL
        }
    }
}
