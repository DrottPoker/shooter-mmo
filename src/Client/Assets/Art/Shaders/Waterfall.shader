// The falling water of a waterfall, a column with a body of its own that is lit as the water
// surfaces are: the rock behind shows through clear water, bent by ripples that rush down it, the
// sky and the sun glint in it, and thin streaks and clumps of foam fall with the water. The water
// fades in over the stream above as it nears the lip, slides glassy over the lip, breaks into
// streaks as it falls, and turns white at the foot. Its outline frays and fades where it turns
// away around the column, so it has no hard edge from any side, and clear water looks denser
// where the view passes through it at a slant. The streaks keep to the water that carries them,
// so they stretch as the water speeds up.
//
// The texture coordinate holds the meters around the column from its front, the seconds the
// water has fallen, negative before it falls, how far down the fall the vertex lies, from 0 at the
// lip to 1 at the foot, and how far the column has faded in over the water above. The normals
// face out of the column and the tangents run around it. It draws the column's outside after the
// water surfaces, without writing depth, and sees through itself the scene with those surfaces,
// which WaterRendererFeature copies after drawing them, so the pool shows through the fall as
// water. Its streaks run on the water's clock of WaterCommon.hlsl. See docs/ART_PIPELINE.md under
// Water.
Shader "Mmorpg/Waterfall"
{
    Properties
    {
        [Header(Color)]
        _Color("Clear water color", Color) = (0.36, 0.82, 0.86, 1)
        _DeepColor("Shaded water color", Color) = (0.06, 0.36, 0.52, 1)
        _FoamColor("Foam color", Color) = (0.92, 0.97, 1, 1)
        _HorizonColor("Reflected horizon color", Color) = (0.62, 0.84, 0.95, 1)
        _Opacity("Opacity of clear water", Range(0, 1)) = 0.55

        [Header(Pattern)]
        [NoScaleOffset] _FallTexture("Streaks (R), foam clumps (G), sparkle noise (B)", 2D) = "black" {}
        [NoScaleOffset][Normal] _NormalMap("Ripple normals", 2D) = "bump" {}
        _PatternSpeed("Pattern speed (m/s)", Float) = 3.2
        _StreakWidth("Streak pattern width (m)", Float) = 0.7
        _StreakLength("Streak pattern length (m)", Float) = 8
        _NormalStrength("Ripple strength", Range(0, 2)) = 0.8

        [Header(Foam)]
        _Foam("Foam on the falling water", Range(0, 1)) = 0.42
        _LipGlass("Clear water over the lip (share of the fall)", Range(0, 1)) = 0.18
        _FootFoam("Foam at the foot (share of the fall)", Range(0, 1)) = 0.3
        _OutlineSoftness("Outline softness", Range(0.01, 1)) = 0.3

        [Header(Light)]
        _RefractionStrength("Refraction", Range(0, 0.2)) = 0.035
        _ReflectionStrength("Reflection", Range(0, 1)) = 0.55
        _SpecularPower("Sun glint sharpness", Range(16, 2048)) = 300
        _SpecularIntensity("Sun glint", Range(0, 16)) = 3
        _SparkleIntensity("Sparkles", Range(0, 8)) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+1"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
        #include "WaterCommon.hlsl"
        #include "WaterLighting.hlsl"
        #include "WaterReflection.hlsl"

        TEXTURE2D(_FallTexture);
        SAMPLER(sampler_FallTexture);
        TEXTURE2D(_NormalMap);
        SAMPLER(sampler_NormalMap);

        // The scene behind the column with the water surfaces drawn into it.
        TEXTURE2D_X(_WaterSceneColorTexture);
        SAMPLER(sampler_WaterSceneColorTexture);

        half3 SampleWaterSceneColor(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X(_WaterSceneColorTexture, sampler_WaterSceneColorTexture, UnityStereoTransformScreenSpaceTex(uv)).rgb;
        }

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _DeepColor;
            half4 _FoamColor;
            half4 _HorizonColor;
            half _Opacity;
            float _PatternSpeed;
            float _StreakWidth;
            float _StreakLength;
            half _NormalStrength;
            half _Foam;
            half _LipGlass;
            half _FootFoam;
            half _OutlineSoftness;
            half _RefractionStrength;
            half _ReflectionStrength;
            half _SpecularPower;
            half _SpecularIntensity;
            half _SparkleIntensity;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float4 column : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS : TEXCOORD1;
            float3 aroundWS : TEXCOORD2;
            float4 column : TEXCOORD3;
            half fogFactor : TEXCOORD4;
        };

        Varyings Vertex(Attributes input)
        {
            Varyings output;
            float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
            // Use the rest position around the section so the duplicate seam vertices
            // move together. Leave the stream and the lip fixed.
            output.normalWS = TransformObjectToWorldNormal(input.normalOS);
            float2 rest = positionWS.xz;
            float phase = input.column.y * _PatternSpeed;
            float swell = sin(dot(rest, float2(4.7, 3.2)) + TWO_PI * (phase / 2.8 - WaterCycles(_PatternSpeed / 2.8)));
            float fringe = sin(dot(rest, float2(-8.1, 9.5)) + TWO_PI * (phase / 1.37 - WaterCycles(_PatternSpeed / 1.37)));
            positionWS += output.normalWS * (0.082 * swell + 0.043 * fringe) * smoothstep(0.01, 0.82, input.column.z);
            output.positionWS = positionWS;
            output.positionCS = TransformWorldToHClip(positionWS);
            output.aroundWS = TransformObjectToWorldDir(input.tangentOS.xyz);
            output.column = input.column;
            output.fogFactor = ComputeFogFactor(output.positionCS.z);
            return output;
        }

        half4 ShadeFall(Varyings input, bool reflected)
        {
            float around = input.column.x;
            float flight = input.column.y;
            half fall = saturate(input.column.z);
            half fadeIn = smoothstep(0, 1, saturate(input.column.w));

            // A point of the pattern keeps to the water that carries it: its coordinate down
            // the column is how far the water has fallen from the lip, less how far the
            // pattern has moved on, which the water's clock gives for each sample's scale.
            float fallen = flight * _PatternSpeed;
            float streakA = (fallen / _StreakLength) - WaterCycles(_PatternSpeed / _StreakLength);
            float streakScaleB = 1.21 / (_StreakLength * 0.77);
            float streakB = (fallen * streakScaleB) - WaterCycles(_PatternSpeed * streakScaleB);
            float2 veilUV = float2(around / (_StreakWidth * 2.3), streakA * 2);
            half3 veil = SAMPLE_TEXTURE2D(_FallTexture, sampler_FallTexture, veilUV).rgb;
            around += (veil.r - 0.5) * (0.045 + 0.22 * fall);
            half3 fallA = SAMPLE_TEXTURE2D(_FallTexture, sampler_FallTexture, float2(around / _StreakWidth, streakA)).rgb;
            half3 fallB = SAMPLE_TEXTURE2D(_FallTexture, sampler_FallTexture,
                float2((around / (_StreakWidth * 0.63)) + 0.31, streakB)).rgb;
            half streaks = saturate(0.48 * fallA.r + 0.26 * fallB.r + 0.34 * veil.r);
            half clumps = max(fallA.g, fallB.g);

            // Ripples that rush down with the water bend the column's normal.
            float3 surfaceNormal = normalize(input.normalWS);
            float3 aroundWS = normalize(input.aroundWS);
            float3 downWS = normalize(cross(surfaceNormal, aroundWS));
            float rippleDownA = (fallen / 3.5) - WaterCycles(_PatternSpeed / 3.5);
            float rippleDownB = (fallen * (1.3 / 2.2)) - WaterCycles(_PatternSpeed * (1.3 / 2.2));
            half3 rippleA = UnpackNormalScale(
                SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, float2(around / 1.8, rippleDownA)),
                _NormalStrength);
            half3 rippleB = UnpackNormalScale(
                SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, float2((around / 1.1) + 0.4, rippleDownB)),
                _NormalStrength * 0.6);
            float2 slope = rippleA.xy + rippleB.xy;
            float3 normal = normalize(surfaceNormal + (aroundWS * slope.x) + (downWS * slope.y));

            Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
            half3 ambient = SampleSH(normal);
            half3 sunlight = mainLight.color * mainLight.shadowAttenuation;

            // How squarely the column faces the view: the view passes through more water at a
            // slant. The outline fades where the column turns away around its section, which
            // the view's part across the water's path measures, so the top of the water over
            // the lip stays a surface even at a glancing view along the stream.
            float3 viewDirection = normalize(_WorldSpaceCameraPos - input.positionWS);
            half facing = saturate(dot(surfaceNormal, viewDirection));
            float3 viewAcrossPath = viewDirection - (downWS * dot(viewDirection, downWS));
            half outlineFacing = saturate(dot(surfaceNormal, viewAcrossPath) * rsqrt(max(dot(viewAcrossPath, viewAcrossPath), 1e-4)));

            // The rock and the pool behind show through clear water, bent and tinted, less
            // where the view passes through more water and where the water has broken up. A
            // bend that would show something in front of the water, such as a character
            // wading at its foot, looks straight through instead.
            float4 projected = ComputeScreenPos(TransformWorldToHClip(input.positionWS));
            float2 screenUV = projected.xy / max(projected.w, 0.001);
            half3 lampGlint;
            ambient += WaterLocalLights(input.positionWS, screenUV, normal, viewDirection, lampGlint);
            half3 water = lerp(_DeepColor.rgb, _Color.rgb, streaks) * (ambient + (sunlight * 0.5));
            water += _Color.rgb * (ambient + sunlight) * fall * (0.12 + 0.25 * veil.g);
            half3 color = water;
            if (!reflected)
            {
                float2 refractedUV = screenUV + (slope * _RefractionStrength);
                float waterEyeDepth = LinearEyeDepth(input.positionCS.z, _ZBufferParams);
                if (LinearEyeDepth(SampleSceneDepth(refractedUV), _ZBufferParams) < waterEyeDepth)
                    refractedUV = screenUV;

                half3 behind = SampleWaterSceneColor(refractedUV);
                half thickness = lerp(1, 0.6, facing) * lerp(0.6, 1, saturate(fall * 2.5));
                color = lerp(behind * lerp(half3(1, 1, 1), _Color.rgb * 1.2, 0.6), water, saturate(_Opacity * thickness * 1.3));
                half fresnel = _ReflectionStrength * pow(1 - saturate(dot(normal, viewDirection)), 3);
                float3 ray = reflect(-viewDirection, normal);
                color = lerp(color, ReflectedSky(ray, _HorizonColor.rgb, ambient), fresnel);
            }

            half sun = saturate(dot(normal, SafeNormalize(mainLight.direction + viewDirection)));
            half glint = pow(sun, _SpecularPower) * _SpecularIntensity;
            half sparkle = smoothstep(0.4, 0.8, pow(sun, _SpecularPower * 0.08)) * smoothstep(0.65, 0.71, fallA.b) * _SparkleIntensity;

            // Glassy over the lip, breaking into streaks as it falls, white at the foot.
            half glass = 1 - smoothstep(0, _LipGlass, fall);
            half foot = smoothstep(1 - _FootFoam, 1, fall + (veil.b - 0.5) * 0.2);
            half foamAmount = saturate((_Foam * (1 - glass)) + (veil.r - 0.4) * 0.28 + (foot * 0.46));
            half flecks = max(fallA.b, fallB.b);
            half coverage = smoothstep(1 - foamAmount - 0.15, 1 - foamAmount + 0.15,
                max(streaks, clumps) + (flecks - 0.57) * fall * 0.48);
            color += (lampGlint + sunlight * (glint + sparkle)) * (1 - (coverage * 0.7));

            // Foam is brightest in its clumps and greyer between them, so white water keeps
            // its shape.
            half3 foam = _FoamColor.rgb * (ambient + (sunlight * 0.7)) * lerp(0.62, 1.09, saturate(clumps * 0.5 + streaks * 0.52 + flecks * 0.32));
            color = lerp(color, foam, coverage * lerp(0.75, 1, clumps));
            color = MixFog(color, input.fogFactor);

            // The outline frays where clumps of foam reach past it.
            half wisps = smoothstep(0.22, 0.61, streaks + clumps * 0.31);
            half alpha = smoothstep(0.0, _OutlineSoftness, outlineFacing + (wisps - 0.6) * 0.32) * fadeIn;
            alpha *= lerp(1, 0.49 + 0.51 * wisps, smoothstep(0.05, 0.75, fall));
            alpha *= 1 - smoothstep(0.86 + 0.06 * wisps, 1, fall);
            return half4(color, alpha);
        }
        ENDHLSL

        Pass
        {
            Name "WaterfallForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            half4 Fragment(Varyings input) : SV_Target
            {
                return ShadeFall(input, false);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ReflectedWaterfall"
            Tags { "LightMode" = "MmorpgReflectedFall" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment ReflectionFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            half4 ReflectionFragment(Varyings input) : SV_Target
            {
                half4 sheet = ShadeFall(input, true);
                clip(sheet.a - 0.28);
                return half4(sheet.rgb, LinearEyeDepth(input.positionCS.z, _ZBufferParams));
            }
            ENDHLSL
        }
    }

    FallBack Off
}
