// The silhouette of a marked character where something hides it, which
// OccludedSilhouetteRendererFeature draws in place of the shader of every material of the marked
// renderers. Unity keeps each material's properties and keywords for it, so it reads the base map,
// color, and cutoff that Mmorpg/Garment, Mmorpg/Character Skin, and URP Lit all name alike, and an
// alpha-clipped material, such as a net shirt, clips here as in its own depth pass. The Mark pass
// sets stencil bit 64 where the character is visible, and the Silhouette pass draws
// _OccludedSilhouetteColor, a global the feature sets, where it is hidden and the bit is not set,
// setting the bit as it draws, so overlapping parts darken once and the character never darkens
// itself. See docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character Silhouette.
Shader "Hidden/Mmorpg/OccludedSilhouette"
{
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0.0, 1.0)) = 0.5
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

        CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half _Cutoff;
        CBUFFER_END

        half4 _OccludedSilhouetteColor;

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 texcoord : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings SilhouetteVertex(Attributes input)
        {
            Varyings output = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
            return output;
        }

        // Cuts where the material's own depth pass cuts: the base map's alpha times the color's
        // below the cutoff, only for a material with _ALPHATEST_ON. A material without a base map
        // reads the white default and cuts nowhere.
        void ClipAsTheMaterial(Varyings input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            #if defined(_ALPHATEST_ON)
                Alpha(SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a, _BaseColor, _Cutoff);
            #endif
        }
        ENDHLSL

        Pass
        {
            Name "Mark"

            // Where the character is visible. The offset keeps this shader's depth from losing
            // against the character's own; both faces, as garments draw both.
            ColorMask 0
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Off
            Stencil
            {
                Ref 64
                WriteMask 64
                Comp Always
                Pass Replace
            }

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SilhouetteVertex
            #pragma fragment MarkFragment
            // No material of this shader exists, so a build must keep both variants.
            #pragma multi_compile_local_fragment _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            half4 MarkFragment(Varyings input) : SV_Target
            {
                ClipAsTheMaterial(input);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Silhouette"

            // Where the character is hidden and was not marked visible; the stencil replace draws
            // each pixel once.
            ZTest Greater
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil
            {
                Ref 64
                ReadMask 64
                WriteMask 64
                Comp NotEqual
                Pass Replace
            }

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex SilhouetteVertex
            #pragma fragment SilhouetteFragment
            #pragma multi_compile_local_fragment _ _ALPHATEST_ON
            #pragma multi_compile_instancing

            half4 SilhouetteFragment(Varyings input) : SV_Target
            {
                ClipAsTheMaterial(input);
                return _OccludedSilhouetteColor;
            }
            ENDHLSL
        }
    }
}
