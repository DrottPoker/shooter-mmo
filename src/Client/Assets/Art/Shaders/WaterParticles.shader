Shader "Mmorpg/Water Particles"
{
    Properties
    {
        [NoScaleOffset] _BaseMap("Particle", 2D) = "white" {}
        _BaseColor("Tint", Color) = (1, 1, 1, 1)
        [NoScaleOffset] _Masks("Water masks", 2D) = "white" {}
        _Mist("Mist breakup", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent+1" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "WaterParticles"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterCommon.hlsl"
            #include "WaterLighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_Masks);
            SAMPLER(sampler_Masks);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Mist;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half4 tint : COLOR;
                half fog : TEXCOORD2;
            };

            Varyings Vertex(float4 position : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(position.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = uv;
                output.tint = color * _BaseColor;
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * input.tint.a;
                float2 screen = GetNormalizedScreenSpaceUV(input.positionCS);
                float behind = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
                float eye = LinearEyeDepth(input.positionCS.z, _ZBufferParams);
                alpha *= saturate((behind - eye) / lerp(0.055, 0.26, _Mist));

                // World-space billows break up large billboards, leaving tiny drops intact.
                float2 p = input.positionWS.xz + float2(0.41, 1) * input.positionWS.y;
                float2 uv = p * 0.57 - WaterCycles(float2(0.09, 0.36));
                half noise = SAMPLE_TEXTURE2D(_Masks, sampler_Masks, uv).b;
                alpha *= lerp(0.95, 0.34 + 0.9 * smoothstep(0.27, 0.73, noise), _Mist);

                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 up = half3(0, 1, 0);
                half3 glint;
                half3 lamps = WaterLocalLights(input.positionWS, screen, up, GetWorldSpaceNormalizeViewDir(input.positionWS), glint);
                half3 light = SampleSH(up) + lamps + sun.color * sun.shadowAttenuation * 0.66;
                half3 tint = input.tint.rgb * half3(0.85, 0.95, 1) * light;
                return half4(MixFog(tint, input.fog), alpha);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
