#ifndef ILLUSION_VOLUMETRIC_FOG_INCLUDED
#define ILLUSION_VOLUMETRIC_FOG_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/VolumeRendering.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"

// Guard shared URP globals when URP's VolumetricFog.hlsl is already included via RealtimeLights.hlsl.
#if !defined(UNIVERSAL_VOLUMETRIC_FOG_INCLUDED)
float  _MainLightFogDensity;
float  _MainLightFogBaseHeight;
float2 _MainLightFogExponents;

half ComputeMainLightFogAttenuation(float3 positionWS, float3 mainLightDirection)
{
    half attenuation = half(1.0);

#if defined(_VOLUMETRIC_FOG)
    if (_MainLightFogDensity > 0.0)
    {
        float cosZenithAngle = max(mainLightDirection.y, 0.001f);
        attenuation = TransmittanceHeightFog(_MainLightFogDensity, _MainLightFogBaseHeight,
                                             _MainLightFogExponents, cosZenithAngle, positionWS.y);
    }
#endif

    return attenuation;
}
#endif

#if !defined(SHADER_STAGE_COMPUTE)

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Filtering.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/ShaderVariables.hlsl"

#if !defined(UNIVERSAL_VOLUMETRIC_FOG_INCLUDED)
TEXTURE3D(_VBuffer);

float4 _DepthEncodingParams;
float4 _DepthDecodingParams;
float4 _VBufferSize;
float  _VBufferRcpSliceCount;
float  _VBufferLastSliceDist;
float  _VolumetricFilteringEnabled;

float4 _AnalyticFogColor;
float  _MaxFogDistance;
float  _AnalyticFogEnabled;
float  _AnalyticFogExtinction;
float  _AnalyticFogHeightMode;
float  _AnalyticFogBaseHeight;
float2 _AnalyticFogExponents;
#endif

float IllusionVolumetricFogSliceCoord(float distanceAlongView)
{
    float w = EncodeLogarithmicDepthGeneralized(distanceAlongView, _DepthEncodingParams);
    w -= (sqrt(3.0) * 0.5) * _VBufferRcpSliceCount;
    return clamp(w, 0.5 * _VBufferRcpSliceCount, 1.0 - 0.5 * _VBufferRcpSliceCount);
}

float4 IllusionSampleVBufferTrilinear(float2 uv, float w)
{
    return SAMPLE_TEXTURE3D_LOD(_VBuffer, sampler_TrilinearClamp, float3(uv, w), 0);
}

void IllusionApplyAnalyticFog(float rayDirY, float camPosY, float tStart, float tEnd, inout float3 fogRadiance, inout float opacity)
{
    if (_AnalyticFogEnabled == 0.0 || tEnd <= tStart)
        return;

    float od;
    if (_AnalyticFogHeightMode != 0.0)
    {
        od = OpticalDepthHeightFog(_AnalyticFogExtinction, _AnalyticFogBaseHeight,
                                   _AnalyticFogExponents, rayDirY,
                                   camPosY + tStart * rayDirY, tEnd - tStart);
    }
    else
    {
        od = _AnalyticFogExtinction * (tEnd - tStart);
    }

    float distantTransmittance = TransmittanceFromOpticalDepth(od);
    float distantOpacity = 1.0 - distantTransmittance;

    fogRadiance += (1.0 - opacity) * distantOpacity * (_AnalyticFogColor.rgb * GetCurrentExposureMultiplier());
    opacity = 1.0 - (1.0 - opacity) * distantTransmittance;
}

half3 IllusionMixVolumetricFog(half3 color, half alpha, half blendMode, bool useAlphaPremultiply, float4 positionCS, float3 positionWS)
{
#if defined(_ILLUSION_VOLUMETRIC_FOG)
    float2 uv = GetNormalizedScreenSpaceUV(positionCS);
    float3 toFragment = positionWS - _WorldSpaceCameraPos.xyz;
    float tFrag = length(toFragment);

    float w = IllusionVolumetricFogSliceCoord(tFrag);
    float4 fogSample = DelinearizeRGBD(IllusionSampleVBufferTrilinear(uv, w));
    float3 fogRadiance = fogSample.rgb;
    float opacity = OpacityFromOpticalDepth(fogSample.a);
    float lastSliceDist = _VBufferLastSliceDist;

    IllusionApplyAnalyticFog(toFragment.y / max(tFrag, 1e-5), _WorldSpaceCameraPos.y, lastSliceDist, tFrag, fogRadiance, opacity);

    bool premultipliedBlend = blendMode == 1.0 || useAlphaPremultiply;

    if (blendMode == 2.0)
    {
        color *= half(1.0 - opacity);
    }
    else if (blendMode == 3.0)
    {
        color = lerp(color, half3(1.0, 1.0, 1.0), half(opacity));
    }
    else if (premultipliedBlend)
    {
        color = color * half(1.0 - opacity) + half3(fogRadiance) * alpha;
    }
    else
    {
        color = color * half(1.0 - opacity) + half3(fogRadiance);
    }
#endif

    return color;
}

#endif // !defined(SHADER_STAGE_COMPUTE)

#endif
