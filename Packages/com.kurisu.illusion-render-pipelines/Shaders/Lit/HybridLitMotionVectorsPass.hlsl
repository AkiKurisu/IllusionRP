#ifndef HYBRID_LIT_MOTION_VECTORS_PASS_INCLUDED
#define HYBRID_LIT_MOTION_VECTORS_PASS_INCLUDED

#pragma target 3.5

#pragma vertex vert
#pragma fragment frag

#pragma multi_compile_instancing
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/UnityInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/MetallicSpecGloss.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SpecGloss.hlsl"

// 0: conventional only, 1: conventional + OIT, 2: OIT only
float _IllusionTransparentMotionMode;

struct Attributes
{
    float4 position             : POSITION;
#if defined(_ALPHATEST_ON) || defined(_SURFACE_TYPE_TRANSPARENT) || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    float2 uv                   : TEXCOORD0;
#endif
    float3 positionOld          : TEXCOORD4;
#if _ADD_PRECOMPUTED_VELOCITY
    float3 alembicMotionVector  : TEXCOORD5;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS                 : SV_POSITION;
    float4 positionCSNoJitter         : POSITION_CS_NO_JITTER;
    float4 previousPositionCSNoJitter : PREV_POSITION_CS_NO_JITTER;
#if defined(_ALPHATEST_ON) || defined(_SURFACE_TYPE_TRANSPARENT) || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    float2 uv                         : TEXCOORD0;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings vert(Attributes input)
{
    Varyings output = (Varyings)0;

    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

#if defined(_ORDER_INDEPENDENT_ON)
    if (_IllusionTransparentMotionMode < 0.5)
    {
        output.positionCS = 0;
        return output;
    }
#elif defined(_SURFACE_TYPE_TRANSPARENT)
    if (_IllusionTransparentMotionMode > 1.5)
    {
        output.positionCS = 0;
        return output;
    }
#endif

    const VertexPositionInputs vertexInput = GetVertexPositionInputs(input.position.xyz);

#if defined(_ALPHATEST_ON) || defined(_SURFACE_TYPE_TRANSPARENT) || APPLICATION_SPACE_WARP_MOTION_TRANSPARENT
    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
#endif

#if defined(APPLICATION_SPACE_WARP_MOTION)
    output.positionCSNoJitter = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.position));
    output.positionCS = output.positionCSNoJitter;
#else
    output.positionCS = vertexInput.positionCS;
    output.positionCSNoJitter = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.position));
#endif

    float4 prevPos = (unity_MotionVectorsParams.x == 1) ? float4(input.positionOld, 1) : input.position;

#if _ADD_PRECOMPUTED_VELOCITY
    prevPos = prevPos - float4(input.alembicMotionVector, 0);
#endif

    output.previousPositionCSNoJitter = mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, prevPos));

    return output;
}

float4 frag(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

#if defined(_ALPHATEST_ON)
    half albedoAlpha = SampleBaseMap(input.uv).a;
    AlphaDiscard((UseSmoothnessTextureAlbedoChannelA() || UseGlossinessFromBaseAlpha()) ? _BaseColor.a : albedoAlpha * _BaseColor.a, _Cutoff);
#elif defined(_SURFACE_TYPE_TRANSPARENT)
    half albedoAlpha = SampleBaseMap(input.uv).a;
    half surfaceAlpha = (UseSmoothnessTextureAlbedoChannelA() || UseGlossinessFromBaseAlpha()) ? _BaseColor.a : albedoAlpha * _BaseColor.a;
    clip(surfaceAlpha - 0.001h);
#endif

    LODFadeCrossFade(input.positionCS);

#if defined(APPLICATION_SPACE_WARP_MOTION)
    return float4(CalcAswNdcMotionVectorFromCsPositions(input.positionCSNoJitter, input.previousPositionCSNoJitter), 1);
#else
    return float4(CalcNdcMotionVectorFromCsPositions(input.positionCSNoJitter, input.previousPositionCSNoJitter), 0, 0);
#endif
}

#endif // HYBRID_LIT_MOTION_VECTORS_PASS_INCLUDED
