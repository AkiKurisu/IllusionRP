#ifndef UNIVERSAL_LIGHTING_INCLUDED
#define UNIVERSAL_LIGHTING_INCLUDED

#define USE_DIFFUSE_LAMBERT_BRDF        0   // Set 1 to use Disney Diffuse model.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/BRDF.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Debug/Debugging3D.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GlobalIllumination.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RealtimeLights.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/AmbientOcclusion.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/RealtimeLights.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/Core.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/EvaluateMaterial.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/LightingData.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/BRDF.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/GlobalIllumination.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/WetSurface.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/AreaLight/AreaLightEvaluation.hlsl"

#if defined(ILLUSION_LIT_CUSTOM_LIGHTING)
    #define ILLUSION_LIT_LIGHTING_PARAMETERS , float4x4 customLightingData, float4 customLightingExtra
    #define ILLUSION_LIT_LIGHTING_ARGUMENTS , customLightingData, customLightingExtra
    half3 IllusionCustomDirectBRDF(BRDFData brdfData, half3 diffuseTerm, half3 specularTerm, half3 specularOcclusion,
        half3 normalWS, half3 lightDirectionWS, half3 viewDirectionWS, half3 lightRadiance,
        float4x4 customLightingData, float4 customLightingExtra);
    void IllusionCustomComposeLighting(InputData inputData, SurfaceData surfaceData, BRDFData brdfData,
        inout LightingData lightingData, float4x4 customLightingData, float4 customLightingExtra);
#else
    #define ILLUSION_LIT_LIGHTING_PARAMETERS
    #define ILLUSION_LIT_LIGHTING_ARGUMENTS
#endif

///////////////////////////////////////////////////////////////////////////////
//                      Lighting Functions                                   //
///////////////////////////////////////////////////////////////////////////////

half3 LightingSpecular(half3 lightColor, half3 lightDir, half3 normal, half3 viewDir, half4 specular, half smoothness)
{
    float3 halfVec = SafeNormalize(float3(lightDir) + float3(viewDir));
    half NdotH = half(saturate(dot(normal, halfVec)));
    half modifier = pow(NdotH, smoothness);
    // NOTE: In order to fix internal compiler error on mobile platforms, this needs to be float3
    float3 specularReflection = specular.rgb * modifier;
    return lightColor * specularReflection;
}

half3 LightingPhysicallyBased(BRDFData brdfData, BRDFData brdfDataClearCoat,
    half3 lightColor, half3 lightDirectionWS, 
    float lightAttenuation, half occlusion,
    half3 normalWS, half3 viewDirectionWS,
    half clearCoatMask, bool specularHighlightsOff, BRDFOcclusionFactor aoFactor ILLUSION_LIT_LIGHTING_PARAMETERS)
{
    float3 h = SafeNormalize(float3(viewDirectionWS) + float3(lightDirectionWS));
    half NdotL = dot(normalWS, lightDirectionWS);
    float hDotV = max(dot(h, viewDirectionWS), 0.0);
    half NdotH = saturate(dot(normalWS, h));
    
    lightAttenuation *= NdotL >= 0.0 ? ComputeMicroShadowing(occlusion, NdotL, _MicroShadowOpacity) : 1.0;
    NdotL = saturate(NdotL);
    
    half3 radiance = lightColor * (lightAttenuation * NdotL);
    float NdotV = dot(normalWS, viewDirectionWS);
    float clampNdotV = ClampNdotV(NdotV);
    float LdotV = dot(lightDirectionWS, viewDirectionWS);

#ifdef _DISNEY_DIFFUSE_BURLEY
    half3 diffuseTerm = DirectBRDFDiffuseTermNoPI(NdotL, clampNdotV, LdotV, brdfData.perceptualRoughness).xxx;
    diffuseTerm *= brdfData.diffuse;
#else
    half3 diffuseTerm = Diffuse_GGX_Rough_NoPI(brdfData.diffuse, brdfData.perceptualRoughness, clampNdotV, NdotL, hDotV, NdotH);
#endif

    half3 brdf = diffuseTerm * aoFactor.directAmbientOcclusion;

#if defined(ILLUSION_LIT_CUSTOM_LIGHTING)
    half3 specularTerm = 0;
    half3 specularOcclusion = 0;
    #ifndef _SPECULARHIGHLIGHTS_OFF
    [branch] if (!specularHighlightsOff)
    {
        specularOcclusion = aoFactor.directSpecularOcclusion;
        specularTerm = LitSpecular(brdfData, normalWS, lightDirectionWS, viewDirectionWS)
            * specularOcclusion;
    }
    #endif
    brdf = IllusionCustomDirectBRDF(brdfData, brdf, specularTerm, specularOcclusion,
        normalWS, lightDirectionWS, viewDirectionWS, lightColor * lightAttenuation,
        customLightingData, customLightingExtra);
#endif
    
#ifndef _SPECULARHIGHLIGHTS_OFF
    [branch] if (!specularHighlightsOff)
    {
        #if !defined(ILLUSION_LIT_CUSTOM_LIGHTING)
        brdf += LitSpecular(brdfData, normalWS, lightDirectionWS, viewDirectionWS) * aoFactor.directSpecularOcclusion;
        #endif

#if defined(_CLEARCOAT) || defined(_CLEARCOATMAP)
        // Clear coat evaluates the specular a second timw and has some common terms with the base specular.
        // We rely on the compiler to merge these and compute them only once.
        half brdfCoat = kDielectricSpec.r * DirectBRDFSpecular(brdfDataClearCoat, normalWS, lightDirectionWS, viewDirectionWS);

        // Mix clear coat and base layer using khronos glTF recommended formula
        // https://github.com/KhronosGroup/glTF/blob/master/extensions/2.0/Khronos/KHR_materials_clearcoat/README.md
        // Use NoV for direct too instead of LoH as an optimization (NoV is light invariant).
        half NoV = saturate(dot(normalWS, viewDirectionWS));
        // Use slightly simpler fresnelTerm (Pow4 vs Pow5) as a small optimization.
        // It is matching fresnel used in the GI/Env, so should produce a consistent clear coat blend (env vs. direct)
        half coatFresnel = kDielectricSpec.x + kDielectricSpec.a * Pow4(1.0 - NoV);

        brdf = brdf * (1.0 - clearCoatMask * coatFresnel) + brdfCoat * clearCoatMask * aoFactor.directSpecularOcclusion;
#endif // _CLEARCOAT
    }
#endif // _SPECULARHIGHLIGHTS_OFF

    return brdf * radiance;
}

half3 LightingPhysicallyBased(BRDFData brdfData, BRDFData brdfDataClearCoat, Light light, 
    InputData inputData, SurfaceData surfaceData,
    bool specularHighlightsOff, BRDFOcclusionFactor aoFactor ILLUSION_LIT_LIGHTING_PARAMETERS)
{
    return LightingPhysicallyBased(brdfData, brdfDataClearCoat, light.color, light.direction,
        light.distanceAttenuation * light.shadowAttenuation, surfaceData.occlusion,
        inputData.normalWS,
        inputData.viewDirectionWS, surfaceData.clearCoatMask, specularHighlightsOff, aoFactor ILLUSION_LIT_LIGHTING_ARGUMENTS);
}

///////////////////////////////////////////////////////////////////////////////
//                      Fragment Functions                                   //
//       Used by ShaderGraph and others builtin renderers                    //
///////////////////////////////////////////////////////////////////////////////

////////////////////////////////////////////////////////////////////////////////
/// PBR lighting...
////////////////////////////////////////////////////////////////////////////////
half4 UniversalFragmentPBR(InputData inputData, SurfaceData surfaceData, BRDFData brdfData ILLUSION_LIT_LIGHTING_PARAMETERS)
{
#if defined(_SPECULARHIGHLIGHTS_OFF)
    bool specularHighlightsOff = true;
#else
    bool specularHighlightsOff = false;
#endif
    WetSurfaceLightingState wetSurface = ApplyWetSurface(inputData.normalizedScreenSpaceUV,
        surfaceData, inputData, brdfData);

    #if defined(DEBUG_DISPLAY)
    half4 debugColor;

    if (CanDebugOverrideOutputColor(inputData, surfaceData, brdfData, debugColor))
    {
        return debugColor;
    }
    #endif

    // Clear-coat calculation...
    BRDFData brdfDataClearCoat = CreateClearCoatBRDFData(surfaceData, brdfData);
    half4 shadowMask = CalculateShadowMask(inputData);
    AmbientOcclusionFactor aoFactor = IllusionCreateAmbientOcclusionFactor(inputData, surfaceData);
#if EVALUATE_AO_MULTI_BOUNCE
    #ifdef _SPECULAR_SETUP
        half3 brdfDiffuse = brdfData.albedo;
    #else
        half3 brdfDiffuse = ComputeDiffuseColor(brdfData.albedo, surfaceData.metallic);
    #endif
    float NdotV = max(saturate(dot(inputData.normalWS, inputData.viewDirectionWS)), 0.00001);
    BRDFOcclusionFactor brdfOcclusionFactor = CreateBRDFOcclusionFactorMultiBounce(aoFactor, NdotV, brdfData.perceptualRoughness,
        surfaceData.occlusion, brdfDiffuse, surfaceData.occlusion, brdfData.specular);
#else
    BRDFOcclusionFactor brdfOcclusionFactor = CreateBRDFOcclusionFactor(aoFactor);
#endif
    uint meshRenderingLayers = GetMeshRenderingLayer();
    Light mainLight = IllusionGetMainLight(inputData, shadowMask);

    // NOTE: We don't apply AO to the GI here because it's done in the lighting calculation below...
    MixRealtimeAndBakedGI(mainLight, wetSurface.originalNormal, inputData.bakedGI);

    LightingData lightingData = CreateLightingData(inputData, surfaceData);
    
    lightingData.giColor = HybridGlobalIllumination(brdfData, brdfDataClearCoat, surfaceData.clearCoatMask,
                                              inputData.bakedGI, brdfOcclusionFactor, inputData.positionWS,
                                              inputData.normalWS, inputData.viewDirectionWS,
                                              inputData.normalizedScreenSpaceUV, meshRenderingLayers,
                                              wetSurface.originalBRDF, wetSurface.originalNormal,
                                              wetSurface.ambientFactor, wetSurface.hasWet);

#ifdef _LIGHT_LAYERS
    if (IsMatchingLightLayer(mainLight.layerMask, meshRenderingLayers))
#endif
    {
        lightingData.mainLightColor = LightingPhysicallyBased(brdfData, brdfDataClearCoat, mainLight,
                                                              inputData, surfaceData, 
                                                              specularHighlightsOff, brdfOcclusionFactor ILLUSION_LIT_LIGHTING_ARGUMENTS);
    }

    #if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();

    #if USE_CLUSTER_LIGHT_LOOP
    for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK

        Light light = IllusionGetAdditionalLight(lightIndex, inputData, shadowMask);

#ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
#endif
        {
            lightingData.additionalLightsColor += LightingPhysicallyBased(brdfData, brdfDataClearCoat, light,
                                                                          inputData, surfaceData, 
                                                                          specularHighlightsOff, brdfOcclusionFactor ILLUSION_LIT_LIGHTING_ARGUMENTS);
        }
    }
    #endif

    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = IllusionGetAdditionalLight(lightIndex, inputData, shadowMask);

#ifdef _LIGHT_LAYERS
        if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
#endif
        {
            lightingData.additionalLightsColor += LightingPhysicallyBased(brdfData, brdfDataClearCoat, light,
                                                                          inputData, surfaceData,
                                                                          specularHighlightsOff, brdfOcclusionFactor ILLUSION_LIT_LIGHTING_ARGUMENTS);
        }
    LIGHT_LOOP_END
    #endif

#if defined(_AREA_LIGHTS)
    [branch] if (_AreaLightCount > 0)
    {
        // Rectangle area lights, LTC on the URP BRDF inputs.
        AreaBSDFData areaBsdfData;
        ZERO_INITIALIZE(AreaBSDFData, areaBsdfData);
        areaBsdfData.normalWS = inputData.normalWS;
        areaBsdfData.perceptualRoughness = brdfData.perceptualRoughness;
        areaBsdfData.perceptualRoughnessB = brdfData.perceptualRoughness;
        areaBsdfData.fresnel0 = brdfData.specular;
        float coatIblF = 0.0;
    #if defined(_CLEARCOAT) || defined(_CLEARCOATMAP)
        areaBsdfData.materialFeatures |= MATERIALFEATUREFLAGS_LIT_CLEAR_COAT;
        areaBsdfData.coatRoughness = brdfDataClearCoat.roughness;
        areaBsdfData.coatMask = surfaceData.clearCoatMask;
        half coatNoV = saturate(dot(inputData.normalWS, inputData.viewDirectionWS));
        coatIblF = kDielectricSpec.x + kDielectricSpec.a * Pow4(1.0 - coatNoV);
    #endif

        float clampedNdotV = ClampNdotV(dot(inputData.normalWS, inputData.viewDirectionWS));
        float3 specularFGD;
        float3 diffuseFGD;
        float3 reflectivity;
        GetPreIntegratedFGDGGXAndDisneyDiffuse(clampedNdotV, brdfData.perceptualRoughness, brdfData.specular,
            specularFGD, diffuseFGD, reflectivity);
    #if USE_DIFFUSE_LAMBERT_BRDF
        uint diffuseLtcModel = LTCLIGHTINGMODEL_COUNT;
        diffuseFGD = 1.0;
    #else
        uint diffuseLtcModel = LTCLIGHTINGMODEL_DISNEY_DIFFUSE;
    #endif
        AreaPreLightData areaPreLightData = GetAreaPreLightData(inputData.viewDirectionWS, inputData.normalWS, areaBsdfData,
            diffuseLtcModel, 0.0, specularFGD, diffuseFGD.x, coatIblF);
        float2 positionSS = inputData.normalizedScreenSpaceUV * _ScreenParams.xy;

        for (uint areaLightIndex = 0; areaLightIndex < (uint)_AreaLightCount; areaLightIndex++)
        {
            AreaLightData areaLight = _AreaLightDatas[areaLightIndex];
    #ifdef _LIGHT_LAYERS
            if (!IsMatchingLightLayer(areaLight.lightLayers, meshRenderingLayers))
                continue;
    #endif
            DirectLighting areaLighting = EvaluateBSDF_Area(positionSS, inputData.positionWS, areaPreLightData, areaLight,
                areaBsdfData, true, !specularHighlightsOff);
            lightingData.additionalLightsColor += areaLighting.diffuse * brdfData.diffuse * brdfOcclusionFactor.directAmbientOcclusion
                                                + areaLighting.specular * brdfOcclusionFactor.directSpecularOcclusion;
        }
    }
#endif

    #if defined(_ADDITIONAL_LIGHTS_VERTEX)
    lightingData.vertexLightingColor += inputData.vertexLighting * brdfData.diffuse;
    #endif

#if defined(ILLUSION_LIT_CUSTOM_LIGHTING)
    IllusionCustomComposeLighting(inputData, surfaceData, brdfData, lightingData, customLightingData, customLightingExtra);
#endif

#if REAL_IS_HALF
    // Clamp any half.inf+ to HALF_MAX
    return min(CalculateFinalColor(lightingData, surfaceData.alpha), HALF_MAX);
#else
    return CalculateFinalColor(lightingData, surfaceData.alpha);
#endif
}

half4 UniversalFragmentPBR(InputData inputData, SurfaceData surfaceData ILLUSION_LIT_LIGHTING_PARAMETERS)
{
    BRDFData brdfData;
    InitializeBRDFData(surfaceData, brdfData);
    return UniversalFragmentPBR(inputData, surfaceData, brdfData ILLUSION_LIT_LIGHTING_ARGUMENTS);
}

#endif
