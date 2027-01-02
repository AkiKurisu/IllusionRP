using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    public static class IllusionShaders
    {
        public const string ScreenSpaceShadows = "Hidden/ScreenSpaceShadows";

        public const string PenumbraMask = "Hidden/PenumbraMask";

        public const string ScreenSpaceReflection = "Hidden/ScreenSpaceReflection";

        public const string GroundTruthAmbientOcclusion = "Hidden/GroundTruthAmbientOcclusion";

        public const string SubsurfaceScattering = "Hidden/SubsurfaceScattering";

        public const string WeightedBlendedOITComposite = "Hidden/WeightedBlendedOITComposite";

        public const string ApplyVolumetricFog = "Hidden/Illusion/ApplyVolumetricFog";

        public const string SunShafts = "Hidden/SunShafts";

        public const string ConvolutionBloomBrightMask = "Hidden/ConvolutionBloom/BrightMask";

        public const string ConvolutionBloomBlend = "Hidden/ConvolutionBloom/Blend";

        public const string ConvolutionBloomPsfRemap = "Hidden/ConvolutionBloom/PsfRemap";

        public const string ConvolutionBloomPsfGenerator = "Hidden/ConvolutionBloom/PsfGenerator";

        public const string ApplyExposure = "Hidden/ApplyExposure";

        public const string UberPost = "Hidden/UberPost";

#if DEBUG || UNITY_EDITOR
        internal const string DebugExposure = "Hidden/DebugExposure";
        
        internal const string DebugMotionVectors = "Hidden/DebugMotionVectors";
        
        
        internal const string ProbeSHDebug = "Hidden/ProbeSHDebug";

        internal const string DebugPRTCascades = "Hidden/DebugPRTCascades";

        internal const string DebugDisplayHDShadowMap = "Hidden/AreaLights/DebugDisplayHDShadowMap";
#endif
    }

    public static class IllusionShaderKeywords
    {
        public const string _CONTACT_SHADOWS = "_CONTACT_SHADOWS";

        public const string _TRANSPARENT_PER_OBJECT_SHADOWS = "_TRANSPARENT_PER_OBJECT_SHADOWS";

        public const string _SHADOW_BIAS_FRAGMENT = "_SHADOW_BIAS_FRAGMENT";

        public const string _SCREEN_SPACE_SSS = "_SCREEN_SPACE_SSS";

        public const string _DEFERRED_RENDERING_PATH = "_DEFERRED_RENDERING_PATH";

        public const string _USE_LIGHT_FACING_NORMAL = "_USE_LIGHT_FACING_NORMAL";

        public const string _SCREEN_SPACE_REFLECTION = "_ILLUSION_SCREEN_SPACE_REFLECTION";

        public const string _SCREEN_SPACE_GLOBAL_ILLUMINATION = "_SCREEN_SPACE_GLOBAL_ILLUMINATION";

        public const string _PRT_GLOBAL_ILLUMINATION = "_PRT_GLOBAL_ILLUMINATION";

        /// <summary> Keyword used for IllusionRP RenderPass. </summary>
        public const string _ILLUSION_RENDER_PASS_ENABLED = "_ILLUSION_RENDER_PASS_ENABLED";

        public const string _PCSS_SHADOWS = "_PCSS_SHADOWS";

        public const string _DEBUG_SCREEN_SPACE_SHADOW_MAINLIGHT = "_DEBUG_SCREEN_SPACE_SHADOW_MAINLIGHT";

        public const string _DEBUG_SCREEN_SPACE_SHADOW_CONTACT = "_DEBUG_SCREEN_SPACE_SHADOW_CONTACT";

        // Area light shadow filtering tiers, the off variant disables area lights.
        public const string AREA_SHADOW_MEDIUM = "AREA_SHADOW_MEDIUM";

        public const string AREA_SHADOW_HIGH = "AREA_SHADOW_HIGH";

        public const string _ILLUSION_VOLUMETRIC_FOG = "_ILLUSION_VOLUMETRIC_FOG";
    }

    public static class IllusionShaderPasses
    {
        public const string SubsurfaceDiffuse = "SubsurfaceDiffuse";

        public const string OITPassName = "OITTransparent";

        public const string OIT = "OIT";

        public const string WaterSSRData = "WaterSSRData";

        public const string PostDepthOnly = "PostDepthOnly";
    }

    public static class IllusionShaderProperties
    {
        public static readonly int _PerObjShadowCasterId = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _StencilTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _BlitTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _BlitScaleBias = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _BlitMipLevel = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _Size = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _Source = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _Destination = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _CameraNormalsTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ForwardGBuffer = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _CameraDepthTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _DepthTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _PreRefractionColorTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _WaterSSRNormalTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ContactShadowMap = MemberNameHelpers.ShaderPropertyID();

        public static readonly int ScreenSpaceShadowmapTexture = Shader.PropertyToID("_ScreenSpaceShadowmapTexture");

        public static readonly int _MotionVectorTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ColorPyramidTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _HistoryColorTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _AmbientProbeData = MemberNameHelpers.ShaderPropertyID();

        // Pre-integrated texture name
        public static readonly int _PreIntegratedFGD_GGXDisneyDiffuse = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _PreIntegratedFGD_CharlieAndFabric = MemberNameHelpers.ShaderPropertyID();

        public static readonly int DepthPyramidConstants = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _DepthMipChain = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _DepthPyramid = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _DepthPyramidMipLevelOffsets = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ColorPyramidUvScaleAndLimitPrevFrame = MemberNameHelpers.ShaderPropertyID();

        public static readonly int OrderIndependent = Shader.PropertyToID("_OrderIndependent");

        public static readonly int SsrLightingTexture = Shader.PropertyToID("_SsrLightingTexture");
        
        public static readonly int ScreenSpaceReflections = Shader.PropertyToID("_ScreenSpaceReflections");

        public static readonly int WaterReflectionMode = Shader.PropertyToID("_WaterReflectionMode");

        public static readonly int _WaterPreDepthTexture = MemberNameHelpers.ShaderPropertyID();
        
        public static readonly int ScreenSpaceOcclusionTexture = Shader.PropertyToID("_ScreenSpaceOcclusionTexture");

        public static readonly int ScreenSpaceAmbientOcclusion = Shader.PropertyToID("_ScreenSpaceAmbientOcclusion");

        public static readonly int StencilRefDepth = Shader.PropertyToID("_StencilRefDepth");

        public static readonly int StencilWriteMaskDepth = Shader.PropertyToID("_StencilWriteMaskDepth");

        public static readonly int StencilRefGBuffer = Shader.PropertyToID("_StencilRefGBuffer");

        public static readonly int StencilWriteMaskGBuffer = Shader.PropertyToID("_StencilWriteMaskGBuffer");

        public static readonly int _OwenScrambledTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ScramblingTileXSPP = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _RankingTileXSPP = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ScramblingTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ClearValue = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _Buffer2D = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _BufferSize = MemberNameHelpers.ShaderPropertyID();

        public static readonly int ShaderVariablesGlobal = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ExposureTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _PrevExposureTexture = MemberNameHelpers.ShaderPropertyID();
        
        public static readonly int _MainLightShadowCascadeBiases = MemberNameHelpers.ShaderPropertyID();
        public static readonly int _AdditionalLightShadowReceiverBiases = MemberNameHelpers.ShaderPropertyID();

        // Area lights
        public static readonly int _AreaLightCount = MemberNameHelpers.ShaderPropertyID();
        public static readonly int _AreaShadowAtlasSize = MemberNameHelpers.ShaderPropertyID();
        public static readonly int _CachedAreaShadowAtlasSize = MemberNameHelpers.ShaderPropertyID();
        public static readonly int _CookieAtlasSize = MemberNameHelpers.ShaderPropertyID();
        public static readonly int _CookieAtlasData = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _AreaLightDatas = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _HDShadowDatas = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ShadowmapAreaAtlas = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _CachedAreaLightShadowmapAtlas = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _LtcData = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _CookieAtlas = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _InputTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _OutputTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _SrcRect = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _DstRect = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _BlurWeightsStorage = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _EVSMExponent = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _AtlasTexture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _TextureScaleBias = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ValidRange = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _RcpGlobalScaleFactor = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ConvolutionBloom_Texture = MemberNameHelpers.ShaderPropertyID();

        public static readonly int _ConvolutionBloom_Params = MemberNameHelpers.ShaderPropertyID();
    }

    /// <summary>
    /// Define global stencil usage in IllusionRP
    /// </summary>
    public static class IllusionStencilUsage
    {
        // Prepass (Forward+ => Attachment, Forward => DepthTexture)
        public static uint NotReceiveAmbientOcclusion = 1 << 0;

        // Forward (Attachment)
        public static uint CharacterSkin = 1 << 0;

        // Forward (Attachment)
        public static uint CharacterHair = 1 << 1;

        // GBuffer (DepthTexture)
        public static uint TraceReflectionRay = 1 << 2;

        /// <summary>
        /// Combined write mask for the unified ForwardGBuffer pass (SSAO opt-out + SSR trace).
        /// </summary>
        public static uint ForwardGBufferWriteMask = NotReceiveAmbientOcclusion | TraceReflectionRay;
    }

    public enum IllusionFrameHistoryType
    {
        /// <summary>
        /// Color buffer mip chain.
        /// </summary>
        ColorBufferMipChain,
        /// <summary>
        /// Exposure buffer.
        /// </summary>
        Exposure,
        /// <summary>
        /// Screen Space Reflection Accumulation.
        /// </summary>
        ScreenSpaceReflectionAccumulation,
        /// <summary>
        /// Depth buffer for temporal effects.
        /// </summary>
        Depth,
        /// <summary>
        /// Normal buffer for temporal effects.
        /// </summary>
        Normal,
        /// <summary>
        /// Screen Space Global Illumination history buffer for temporal denoising.
        /// </summary>
        ScreenSpaceGlobalIllumination,
        /// <summary>
        /// Screen Space Global Illumination second history buffer for second denoiser pass.
        /// </summary>
        ScreenSpaceGlobalIllumination2,
        /// <summary>
        /// Screen Space Shadow history buffer for temporal denoising.
        /// </summary>
        ScreenSpaceShadowHistory,
        /// <summary>
        /// Screen Space Shadow history validity buffer for temporal denoising.
        /// </summary>
        ScreenSpaceShadowHistoryValidity
    }

    public enum IllusionGraphicsFenceEvent
    {
        AmbientOcclusion,
        ScreenSpaceReflection
    }

    /// <summary>
    /// Define render pass event order in IllusionRP, only works in Forward and Forward+ rendering path.
    /// </summary>
    /// <remarks>Passes with same event should not require each other.</remarks>
    public static class IllusionRenderPassEvent
    {
        public const RenderPassEvent SetGlobalVariablesPass = RenderPassEvent.BeforeRendering;

        // ================================= Depth Prepass ================================================ //
        // @IllusionRP:
        // URP 17, CameraDepth will be copied to CameraDepthTexture AfterRenderingPrePasses.
        public const RenderPassEvent ForwardGBufferPass = RenderPassEvent.BeforeRenderingPrePasses;

        // Copy pre-depth should before depth only post pass.
        public const RenderPassEvent TransparentCopyPreDepthPass = RenderPassEvent.AfterRenderingPrePasses;

        // Screen space effect need ignore transparent post depth since normal is not matched with depth.
        public const RenderPassEvent DepthPyramidPass = RenderPassEvent.AfterRenderingPrePasses;

        public const RenderPassEvent TransparentDepthOnlyPrePass = RenderPassEvent.AfterRenderingPrePasses + 1;

        public const RenderPassEvent TransparentMotionVectorsPass = RenderPassEvent.AfterRenderingPrePasses + 1;
        // ================================= Depth Prepass ================================================ //

        // ============================== Screen Space Lighting ============================================ //
        // Async Compute
        public const RenderPassEvent AmbientOcclusionPass = RenderPassEvent.AfterRenderingPrePasses + 2;

        // Async Compute
        public const RenderPassEvent ScreenSpaceReflectionPass = RenderPassEvent.AfterRenderingPrePasses + 3;
        // ============================== Screen Space Lighting ============================================ //

        // ====================================== Shadows ================================================== //
        public const RenderPassEvent PerObjectShadowCasterPass = RenderPassEvent.AfterRenderingPrePasses + 4;

        public const RenderPassEvent ContactShadowsPass = RenderPassEvent.AfterRenderingPrePasses + 4;

        public const RenderPassEvent AreaLightShadowPass = RenderPassEvent.AfterRenderingPrePasses + 4;
        // ====================================== Shadows ================================================== //

        // Require main shadow pass
        public const RenderPassEvent PrecomputedRadianceTransferRelightPass = RenderPassEvent.AfterRenderingPrePasses + 5;

        public const RenderPassEvent DiffuseShadowDenoisePass = RenderPassEvent.AfterRenderingPrePasses + 5;

        public const RenderPassEvent ScreenSpaceGlobalIlluminationPass = RenderPassEvent.AfterRenderingPrePasses + 6;

        // Composite shadows to Screen Space Shadows
        public const RenderPassEvent ScreenSpaceShadowsPass = RenderPassEvent.BeforeRenderingOpaques;

        public const RenderPassEvent SubsurfaceScatteringPass = RenderPassEvent.BeforeRenderingOpaques;

        public const RenderPassEvent ScreenSpaceShadowsPostPass = RenderPassEvent.AfterRenderingOpaques;

        // Copy the opaque scene color for screen-space refraction.
        public const RenderPassEvent CopyPreRefractionColorPass = RenderPassEvent.AfterRenderingOpaques + 1;

        // Render water surface data for screen space reflections.
        public const RenderPassEvent WaterSSRDataPass = RenderPassEvent.AfterRenderingOpaques + 2;

        // Render screen space reflections for transparent surfaces.
        public const RenderPassEvent TransparentScreenSpaceReflectionPass = RenderPassEvent.AfterRenderingOpaques + 3;

        // =================================== Volumetric Fog ============================================== //
        public const RenderPassEvent VolumetricFogGlobalsPass = RenderPassEvent.BeforeRenderingShadows;

        public const RenderPassEvent VolumetricFogMaxZPass = RenderPassEvent.AfterRenderingSkybox;

        public const RenderPassEvent VolumetricFogVoxelizationPass = RenderPassEvent.AfterRenderingSkybox + 1;

        public const RenderPassEvent VolumetricFogLightingPass = RenderPassEvent.AfterRenderingSkybox + 2;

        public const RenderPassEvent VolumetricFogFilteringPass = RenderPassEvent.AfterRenderingSkybox + 3;

        public const RenderPassEvent ApplyVolumetricFogPass = RenderPassEvent.AfterRenderingSkybox + 4;
        // =================================== Volumetric Fog ============================================== //

        // ==================================== Transparency =============================================== //
        public const RenderPassEvent OrderIndependentTransparentPass = RenderPassEvent.AfterRenderingTransparents + 1;

        // Copy post-depth before overdrawing.
        public const RenderPassEvent TransparentCopyPostDepthPass = RenderPassEvent.AfterRenderingTransparents + 2;
        
        public const RenderPassEvent TransparentStencilVRSPass = RenderPassEvent.AfterRenderingTransparents + 3;

        public const RenderPassEvent TransparentOverdrawPass = RenderPassEvent.AfterRenderingTransparents + 4;
        // ==================================== Transparency =============================================== //

        public const RenderPassEvent ColorPyramidPass = RenderPassEvent.AfterRenderingTransparents + 5;

        public const RenderPassEvent PathTracingPass = RenderPassEvent.AfterRenderingTransparents + 6;

        // =================================== Post Processing ============================================= //
        public const RenderPassEvent SunShaftsPass = RenderPassEvent.BeforeRenderingPostProcessing - 3;

        // Automatic exposure should consider volumetric fog.
        public const RenderPassEvent ExposurePass = RenderPassEvent.BeforeRenderingPostProcessing - 2;

        public const RenderPassEvent CustomPostProcessPass = RenderPassEvent.BeforeRenderingPostProcessing - 1;
        // =================================== Post Processing ============================================= //

        public const RenderPassEvent MotionVectorDebugPass = RenderPassEvent.BeforeRenderingPostProcessing;

        public const RenderPassEvent PostProcessPostPass = RenderPassEvent.AfterRenderingPostProcessing;

        public const RenderPassEvent DLSSNeuralRenderingPass = RenderPassEvent.AfterRenderingPostProcessing + 1;

        public const RenderPassEvent FullScreenDebugPass = RenderPassEvent.AfterRenderingPostProcessing + 2;
    }
}
