#ifndef MMORPG_WATER_LIGHTING_INCLUDED
#define MMORPG_WATER_LIGHTING_INCLUDED

float _WaterUnderground;

// Scattered light reaches the whole sheet. The glint faces the eye.
half3 WaterLocalLights(float3 positionWS, float2 screenUV, half3 normal, half3 view, out half3 glint)
{
    half3 scattered = 0;
    glint = 0;
    #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
        InputData inputData = (InputData)0;
        inputData.positionWS = positionWS;
        inputData.normalizedScreenSpaceUV = screenUV;
        uint count = GetAdditionalLightsCount();
        LIGHT_LOOP_BEGIN(count)
            Light lamp = GetAdditionalLight(lightIndex, positionWS);
            half3 radiance = lamp.color * min(lamp.distanceAttenuation, 4.0);
            scattered += radiance * (0.18 + 0.55 * saturate(dot(normal, lamp.direction)));
            half highlight = saturate(dot(normal, SafeNormalize(lamp.direction + view)));
            glint += radiance * (0.27 * pow(highlight, 28.0) + 1.2 * pow(highlight, 210.0));
        LIGHT_LOOP_END
    #endif
    return scattered;
}

#endif
