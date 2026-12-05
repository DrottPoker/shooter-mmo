#ifndef MMORPG_BUILDING_CUTAWAY_FADE_PASS_INCLUDED
#define MMORPG_BUILDING_CUTAWAY_FADE_PASS_INCLUDED

// The fragments of the building cutaway fade shader: URP Lit's, after a dither that leaves out
// the share of the pixels that the fade hides. Include after the pass include of URP whose
// fragment it wraps: LitForwardPass.hlsl, LitGBufferPass.hlsl, DepthOnlyPass.hlsl, or
// LitDepthNormalsPass.hlsl. The shadow caster has no dither, so shadows stay while a part fades;
// after ShadowCasterPass.hlsl it gives the caster's vertex function its own bias instead.

// A 4x4 ordered dither on the screen: of every 16 pixels, the fade keeps its share. Its
// thresholds lie between 1/32 and 31/32, so a fade of 1 keeps every pixel and 0 none.
void CutawayFadeClip(float4 positionCS)
{
    float2 cell = fmod(floor(positionCS.xy), 4.0);
    float2 fine = fmod(cell, 2.0);
    float2 coarse = floor(cell * 0.5);
    // The 2x2 Bayer matrix 0 2 / 3 1 is (2x + 3y) mod 4.
    float order = 4.0 * fmod(2.0 * fine.x + 3.0 * fine.y, 4.0) + fmod(2.0 * coarse.x + 3.0 * coarse.y, 4.0);
    clip(_CutawayFade - ((order + 0.5) / 16.0));
}

#if defined(UNIVERSAL_FORWARD_LIT_PASS_INCLUDED)
void CutawayFadeForwardFragment(
    Varyings input
    , out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    CutawayFadeClip(input.positionCS);
    LitPassFragment(input, outColor
#ifdef _WRITE_RENDERING_LAYERS
        , outRenderingLayers
#endif
    );
}
#endif

#if defined(UNIVERSAL_LIT_GBUFFER_PASS_INCLUDED)
GBufferFragOutput CutawayFadeGBufferFragment(Varyings input)
{
    CutawayFadeClip(input.positionCS);
    return LitGBufferPassFragment(input);
}
#endif

#if defined(UNIVERSAL_DEPTH_ONLY_PASS_INCLUDED)
half CutawayFadeDepthOnlyFragment(Varyings input) : SV_TARGET
{
    CutawayFadeClip(input.positionCS);
    return DepthOnlyFragment(input);
}
#endif

#if defined(UNIVERSAL_FORWARD_LIT_DEPTH_NORMALS_PASS_INCLUDED)
void CutawayFadeDepthNormalsFragment(
    Varyings input
    , out half4 outNormalWS : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    CutawayFadeClip(input.positionCS);
    DepthNormalsFragment(input, outNormalWS
#ifdef _WRITE_RENDERING_LAYERS
        , outRenderingLayers
#endif
    );
}
#endif

#if defined(UNIVERSAL_SHADOW_CASTER_PASS_INCLUDED)
// GetShadowPositionHClip of URP 17.6's ShadowCasterPass.hlsl with the bias of a hidden part.
// URP moves a caster away from the light by its depth bias and insets it along its normal, which
// keeps a surface from shadowing itself but lets the light leak onto a face that lies flush
// against the caster. A hidden part has no surface of its own to protect, so as it hides its
// caster goes over to its unbiased position moved toward the light by the depth bias, without
// the inset. At _CutawayFade 1 the position is exactly URP's.
float4 CutawayFadeShadowPositionHClip(Attributes input)
{
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

#if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif

    // The light direction points toward the light and _ShadowBias.x, the depth bias, is negative.
    float3 biased = ApplyShadowBias(positionWS, normalWS, lightDirectionWS);
    float3 towardLight = positionWS - (lightDirectionWS * _ShadowBias.x);
    float hidden = 1.0 - _CutawayFade;
    float4 positionCS = TransformWorldToHClip(lerp(biased, towardLight, hidden));
    positionCS = ApplyShadowClamping(positionCS);
    return positionCS;
}

// ShadowPassVertex of URP 17.6 with the position above.
Varyings CutawayFadeShadowPassVertex(Attributes input)
{
    Varyings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);

    #if defined(_ALPHATEST_ON)
    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    #endif

    output.positionCS = CutawayFadeShadowPositionHClip(input);
    return output;
}
#endif

#endif
