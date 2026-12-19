Shader "Mmorpg/Painted Ground"
{
    Properties
    {
        [NoScaleOffset] _Control("Soil, gravel, paving, coverage", 2D) = "black" {}
        [NoScaleOffset] _Grass("Grass", 2D) = "white" {}
        [NoScaleOffset] _Soil("Soil", 2D) = "white" {}
        [NoScaleOffset] _Gravel("Gravel", 2D) = "white" {}
        [NoScaleOffset] _Paving("Paving", 2D) = "white" {}
        _TileMeters("Tile sizes in meters (grass, soil, gravel, paving)", Vector) = (5, 5, 4.5, 3.1)
        _GrassTint("Grass tint", Color) = (0.8, 0.93, 1, 1)
        _RoadTint("Road tint", Color) = (0.84, 0.96, 1, 1)
        _Relief("Painted relief", Range(0, 0.06)) = 0.025
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-100" }
        Pass
        {
            Name "PaintedGround"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #define _SURFACE_TYPE_TRANSPARENT 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Hashes.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _TileMeters;
                half4 _GrassTint;
                half4 _RoadTint;
                half _Relief;
            CBUFFER_END

            TEXTURE2D(_Control);
            SAMPLER(sampler_Control);
            TEXTURE2D(_Grass);
            SAMPLER(sampler_Grass);
            TEXTURE2D(_Soil);
            SAMPLER(sampler_Soil);
            TEXTURE2D(_Gravel);
            TEXTURE2D(_Paving);

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half3 vertexLight : TEXCOORD2;
                half2 fogAndCoverage : TEXCOORD3;
            };

            Varyings Vert(float3 positionOS : POSITION, float3 normalOS : NORMAL, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = uv;
                output.vertexLight = VertexLighting(output.positionWS, half3(0, 1, 0));
                // Each side of a builder box repeats the entire UV square. Paint only its top.
                output.fogAndCoverage = half2(ComputeFogFactor(output.positionCS.z), saturate(normalOS.y));
                return output;
            }

            // Each vertex of an equilateral grid owns one crop. Its six neighbors are
            // a quarter texture away, so the crop never reaches a mirrored or repeated edge.
            half3 GrassCrop(float2 uv, float2 vertex, float2 dx, float2 dy)
            {
                float3 seed;
                Hash_Tchou_2_3_float(vertex, seed);
                float2 center = float2(vertex.x + 0.5 * vertex.y, 0.8660254 * vertex.y) * 0.25;
                // Vary the lean of the strokes without flipping the clumps.
                float2 axis = normalize(float2(1.0, seed.z * 1.6 - 0.8));
                float2x2 turn = float2x2(axis.x, -axis.y, axis.y, axis.x);
                float2 sampleUV = mul(turn, uv - center) + 0.26 + seed.xy * 0.48;
                return SAMPLE_TEXTURE2D_GRAD(_Grass, sampler_Grass, sampleUV, mul(turn, dx), mul(turn, dy)).rgb;
            }

            half3 MeadowGrass(float2 uv)
            {
                float2 grid = float2(uv.x - uv.y * 0.57735027, uv.y * 1.15470054) * 4.0;
                float2 cell = floor(grid);
                float2 f = frac(grid);
                float diagonal = 1.0 - f.x - f.y;
                float2 corner = cell + (diagonal < 0.0 ? 1.0 : 0.0);
                float3 weights = float3(abs(diagonal), diagonal < 0.0 ? 1.0 - f.yx : f);
                weights *= weights;
                weights /= weights.x + weights.y + weights.z;

                // Use the continuous footprint for mip selection across triangle edges.
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);
                return GrassCrop(uv, corner, dx, dy) * weights.x
                     + GrassCrop(uv, cell + float2(1, 0), dx, dy) * weights.y
                     + GrassCrop(uv, cell + float2(0, 1), dx, dy) * weights.z;
            }

            // Color varies over several meters independently of the painted blades.
            float GroundShade(float2 p)
            {
                float2 cell = floor(p);
                float2 t = smoothstep(0.0, 1.0, frac(p));
                float a, b, c, d;
                Hash_Tchou_2_1_float(cell, a);
                Hash_Tchou_2_1_float(cell + float2(1, 0), b);
                Hash_Tchou_2_1_float(cell + float2(0, 1), c);
                Hash_Tchou_2_1_float(cell + float2(1, 1), d);
                return lerp(lerp(a, b, t.x), lerp(c, d, t.x), t.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // The paint follows the decal. All four surfaces keep their scale in the World.
                float2 p = input.positionWS.xz;
                float4 frequency = rcp(max(_TileMeters, 0.01));
                half4 paint = SAMPLE_TEXTURE2D(_Control, sampler_Control, input.uv);
                // Offset and turn the grain so the middle of the road has no axis of symmetry.
                float2 grain = mul(float2x2(0.8, -0.6, 0.6, 0.8), p) + float2(2.74, 0.36);
                half shade = GroundShade(grain * 0.24);
                float2 warp = float2(shade, 1 - shade) * 0.4;
                half3 soil = SAMPLE_TEXTURE2D(_Soil, sampler_Soil, (grain + warp) * frequency.y).rgb;
                half3 gravel = SAMPLE_TEXTURE2D(_Gravel, sampler_Soil, (p + warp + 1.91) * frequency.z).rgb;
                half3 paving = SAMPLE_TEXTURE2D(_Paving, sampler_Soil, (grain + warp * 0.33) * frequency.w).rgb;
                half3 grass = MeadowGrass(p * frequency.x) * _GrassTint.rgb;
                grass *= lerp(half3(0.65, 0.76, 1.2), half3(1.32, 1.12, 1), smoothstep(0.12h, 0.88h, shade));

                // Keep individual brush strokes at the verge and worn joints at the end of the paving.
                half dirt = smoothstep(0.08h, 0.95h, paint.r + (0.19h - grass.g) * 1.3h);
                half stone = smoothstep(0.15h, 0.85h, paint.b + (paving.g - 0.25h) * 1.4h);
                half3 road = lerp(soil, gravel, paint.g);
                road = lerp(road, Luminance(road).xxx, 0.19h) * _RoadTint.rgb;
                half3 albedo = lerp(lerp(grass, road, dirt), paving * _RoadTint.rgb, stone);

                // Relief follows the painted highlights, with less depth in the grass.
                float3 surface = input.positionWS;
                surface.y += _Relief * albedo.g * (0.35 + dirt + stone);
                float3 normal = cross(ddy(surface), ddx(surface));
                if (normal.y < 0) normal = -normal;
                normal = normalize(float3(normal.x, max(normal.y, 1e-8), normal.z));

                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.positionCS = input.positionCS;
                lighting.normalWS = normal;
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                lighting.bakedGI = SampleSH(normal);
                lighting.vertexLighting = input.vertexLight;
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                SurfaceData material = (SurfaceData)0;
                material.albedo = albedo;
                material.alpha = paint.a;
                material.occlusion = 1;
                material.smoothness = 0.08h + 0.15h * stone;
                half3 color = UniversalFragmentPBR(lighting, material).rgb;
                return half4(MixFog(color, input.fogAndCoverage.x), paint.a * input.fogAndCoverage.y);
            }
            ENDHLSL
        }
    }
}
