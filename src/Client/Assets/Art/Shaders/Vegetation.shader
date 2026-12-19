Shader "Mmorpg/Vegetation"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Cull Off
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            int _VegetationCount;
            float4 _VegetationFeet[8];
            float4 _VegetationTrails[8];

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half4 colorFog : TEXCOORD1;
            };

            float3 Bend(float3 position, float4 root)
            {
                float height = max(0.0, position.y - root.y);
                // Independent rhythms avoid a travelling wave across the field.
                float key = frac(root.w);
                float phase = key * TWO_PI + _Time.y * (0.62 + 0.48 * frac(key * 13.0));
                float wind = sin(phase) + 0.3 * sin(phase * 1.71 + key * 31.0);
                float distanceToEye = distance(_WorldSpaceCameraPos, root.xyz);
                float breeze = saturate(root.w) * (1.0 - smoothstep(8.0, 22.0, distanceToEye));
                float2 bend = float2(0.021, 0.010) * wind * breeze;
                float press = 0.0;
                for (int i = 0; i < _VegetationCount; i++)
                {
                    float3 foot = _VegetationFeet[i].xyz;
                    float3 trail = _VegetationTrails[i].xyz - foot;
                    float3 delta = root.xyz - foot;
                    float t = saturate(dot(delta, trail) / max(dot(trail, trail), 0.0001));
                    float3 away = delta - trail * t;
                    float influence = (1 - smoothstep(0.05, 0.65, length(away))) * (1 - t * 0.65 * saturate(length(trail)));
                    bend += influence * (away.xz - 0.22 * trail.xz) * 3.0;
                    press = max(press, influence);
                }

                position.xz += height * bend / max(1.0, length(bend));
                position.y -= height * press * 0.72;
                return lerp(position, root.xyz - float3(0, 0.04, 0), smoothstep(25.0, 40.0, distanceToEye));
            }
        ENDHLSL

        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            Varyings Vert(float3 position : POSITION, float4 root : TEXCOORD0, half3 color : COLOR)
            {
                position = Bend(position, root);
                Varyings output;
                output.positionCS = TransformWorldToHClip(position);
                output.world = position;
                output.colorFog = half4(color, ComputeFogFactor(output.positionCS.z));
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                    float4 shadow = ComputeScreenPos(TransformWorldToHClip(input.world));
                #else
                    float4 shadow = TransformWorldToShadowCoord(input.world);
                #endif
                Light sun = GetMainLight(shadow);
                half3 lighting = SampleSH(half3(0, 1, 0)) + sun.color * sun.shadowAttenuation * saturate(sun.direction.y) * 0.36h;
                return half4(MixFog(input.colorFog.rgb * lighting, input.colorFog.a), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            float3 _LightDirection;

            float4 ShadowVert(float3 position : POSITION, float4 root : TEXCOORD0) : SV_POSITION
            {
                float3 world = Bend(position, root);
                return TransformWorldToHClip(ApplyShadowBias(world, float3(0, 1, 0), _LightDirection));
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
