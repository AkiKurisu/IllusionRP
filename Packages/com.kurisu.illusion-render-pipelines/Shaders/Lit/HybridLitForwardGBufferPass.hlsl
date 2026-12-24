#ifndef HYBRID_LIT_GBUFFER_PASS_INCLUDED
#define HYBRID_LIT_GBUFFER_PASS_INCLUDED

#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/WetSurfaceResponse.hlsl"
float _WetSurfacePackedEnabled;

#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
// Smoothness sampling always needs UV; depth-normals only conditionally adds UV to Varyings.
#define REQUIRES_UV_INTERPOLATOR
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"

// MRT: SV_Target0 = forward smoothness buffer, SV_Target1 = _CameraNormalsTexture (same packing as DepthNormals pass)

// Samples only what alpha clip, normal and smoothness need; the full surface fetch is not required here.
void InitializeLitForwardGBufferData(float2 uv, out half3 normalTS, out half smoothness)
{
#if defined(_ALPHATEST_ON) || FEATURES_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A
    half albedoAlpha = SampleBaseMap(uv).a;
#else
    half albedoAlpha = half(1.0);
#endif
    AlphaDiscard(UseSmoothnessTextureAlbedoChannelA() ? GetBaseColor().a : albedoAlpha * GetBaseColor().a, GetCutoff());
    smoothness = SampleMetallicSpecGloss(uv, albedoAlpha).a;

    normalTS = SampleNormal(uv);
    if (UseDetailMap())
    {
        half detailMask = SampleDetailMask(uv).a;
        float2 detailUv = uv * GetDetailAlbedoMapST().xy + GetDetailAlbedoMapST().zw;
        normalTS = ApplyDetailNormal(detailUv, normalTS, detailMask);
    }
}

void LitForwardGBufferMRTFragment(
    Varyings input,
    out half4 outSmoothness : SV_Target0,
    out half4 outNormalWS : SV_Target1)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    ApplyPerPixelDisplacement(input.viewDirTS, input.uv);
#endif

    half3 normalTS;
    half smoothness;

#if defined(LOD_FADE_CROSSFADE)
    LODFadeCrossFade(input.positionCS);
#endif

    if (_WetSurfacePackedEnabled > 0.5)
    {
        SurfaceData wetSource;
        InitializeStandardLitSurfaceData(input.uv, wetSource);
        normalTS = wetSource.normalTS;
        smoothness = wetSource.smoothness;
        half3 sourceSpecular = IsSpecularSetup() ? wetSource.specular
            : lerp(half3(0.04h, 0.04h, 0.04h), wetSource.albedo, wetSource.metallic);
        outSmoothness = PackWetSurfaceForwardData(smoothness, wetSource.smoothness, sourceSpecular);
    }
    else
    {
        InitializeLitForwardGBufferData(input.uv, normalTS, smoothness);
        outSmoothness = half4(smoothness, smoothness, smoothness, smoothness);
    }

    float3 normalWS = input.normalWS;
#if defined(REQUIRES_WORLD_SPACE_TANGENT_INTERPOLATOR)
    if (UseNormalMap() || UseDetailMap())
    {
        half sgn = input.tangentWS.w;
        half3 bitangent = sgn * cross(input.normalWS.xyz, input.tangentWS.xyz);
        normalWS = TransformTangentToWorld(normalTS, half3x3(input.tangentWS.xyz, bitangent.xyz, input.normalWS.xyz));
    }
#endif

    outNormalWS = half4(NormalizeNormalPerPixel(normalWS, UseNormalMap()), 0.0);
}

#endif
