using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Illusion.Rendering.Shadows;
using Illusion.Rendering.PostProcessing;
using Illusion.Rendering.VolumetricLighting;
using Illusion.Rendering.PRTGI;
using UnityEngine.Assertions;

namespace Illusion.Rendering
{
    [DisallowMultipleRendererFeature("Illusion Graphics")]
    public partial class IllusionRendererFeature : ScriptableRendererFeature
    {
        #region General

        /// <summary>
        /// If this is enabled, the camera copies the last rendered view so it can be accessed at next frame in the pipeline.
        /// When temporal anti-aliasing is on, history color will fetch accumulation buffer directly
        /// </summary>
        [SerializeField]
        internal bool requireHistoryColor = true;

        /// <summary>
        /// Whether prefer to calculate effects in compute shader if possible.
        /// </summary>
        [SerializeField]
        internal bool preferComputeShader = true;
        
        [SerializeField]
        internal bool enableStencilVrs = true;

        /// <summary>
        /// Number of Unity world units represented by one logical world unit used by IllusionRP settings.
        /// </summary>
        [SerializeField, Min(0.001f)]
        internal float worldScale = 1.0f;

        #endregion General

        #region Transparency

        /// <summary>
        /// Enable Weighted Blended Order-Independent Transparency which will solve transparent objects rendering order problem
        /// but may lead to inaccurate final blend color when alpha is nearly one.
        /// </summary>
        public bool orderIndependentTransparency = true;

        /// <summary>
        /// Configure the rendering objects LayerMask for the oit passes.
        /// </summary>
        public LayerMask oitFilterLayer = -1;

        /// <summary>
        /// Override the stencil state for the transparent overdraw pass.
        /// </summary>
        public TransparentOverdrawStencilStateData oitOverrideStencil = new();

        /// <summary>
        /// Enable to write transparent depth after depth prepass.
        /// </summary>
        public bool transparentDepthPostPass = true;

        /// <summary>
        /// Enable to render transparent object motion vectors after URP opaque motion vectors.
        /// </summary>
        public bool transparentMotionVectors = true;

        /// <summary>
        /// Enable the opaque color copy used by screen-space refraction.
        /// </summary>
        public bool screenSpaceRefraction = true;

        /// <summary>
        /// Enable screen space reflections for supported transparent surfaces.
        /// </summary>
        public bool transparentScreenSpaceReflection = true;

        /// <summary>
        /// Enable to overdraw universal transparent objects after rendering OIT objects, used to fix background color bleed-through.
        /// </summary>
        public bool oitTransparentOverdrawPass;

        #endregion Transparency

        #region Lighting

        [SerializeField]
        internal bool wetSurfaceDecals;

        /// <summary>
        /// Enable Screen Space Subsurface Scattering.
        /// </summary>
        public bool subsurfaceScattering = true;

        #endregion Lighting

        #region Shadows

        [SerializeField]
        internal RenderingLayerMask perObjectShadowRenderingLayer;

        /// <summary>
        /// Allow cameras to select an additional directional light as their per-object shadow source.
        /// </summary>
        public bool additionalDirectionalPerObjectShadows = true;

        /// <summary>
        /// When enabled, transparent objects will sample per object shadow which will decrease performance."
        /// </summary>
        public bool transparentReceivePerObjectShadows;

        /// <summary>
        /// Get and set enable contact shadows feature
        /// </summary>
        public bool contactShadows;

        public bool pcssShadows;

        public bool fragmentShadowBias;

        /// <summary>
        /// Enable rectangle area lights (LTC lighting and area shadows).
        /// </summary>
        public bool areaLights;

        /// <summary>
        /// Area shadow filtering tier, drives the AREA_SHADOW_MEDIUM / AREA_SHADOW_HIGH global keyword and the atlas blur.
        /// </summary>
        public AreaLights.HDAreaShadowFilteringQuality areaShadowFilteringQuality = AreaLights.HDAreaShadowFilteringQuality.Medium;

        public AreaLights.CookieAtlasResolution areaLightCookieAtlasSize = AreaLights.CookieAtlasResolution.CookieResolution2048;

        public AreaLights.CookieAtlasGraphicsFormat areaLightCookieFormat = AreaLights.CookieAtlasGraphicsFormat.R11G11B10;

        #endregion Shadows

        #region Ambient Occlusion

        public bool groundTruthAO = true;

        #endregion Ambient Occlusion

        #region Global Illumination

        public bool screenSpaceReflection;

        public bool screenSpaceGlobalIllumination;

        public bool rayTracedGlobalIllumination;

        public bool precomputedRadianceTransferGI;

        public bool enableIndirectDiffuseRenderingLayers;

        #endregion Global Illumination

        #region Post Processing

        /// <summary>
        /// Enable high-quality bloom effect using Fast Fourier Transform convolution.
        /// </summary>
        public bool convolutionBloom = true;

        /// <summary>
        /// Enable volumetric fog effect.
        /// </summary>
        public bool volumetricFog = true;

        /// <summary>
        /// Enable screen space sun shafts effect.
        /// </summary>
        public bool sunShafts = true;

        #endregion Post Processing

        private ShadowCasterManager _sceneShadowCasterManager;

        private SetKeywordPass _enableTransparentPerObjectShadowsPass;

        private SetKeywordPass _disableTransparentPerObjectShadowsPass;
        
        private SetKeywordPass _enableFragmentShadowBiasPass;

        private SetKeywordPass _disableFragmentShadowBiasPass;

        private PerObjectShadowCasterPass _perObjShadowPass;

        private PerObjectShadowCasterPreviewPass _perObjShadowPreviewPass;

        private ScreenSpaceShadowsPass _screenSpaceShadowsPass;

        private ScreenSpaceShadowTemporalPass _screenSpaceShadowTemporalPass;

        private DiffuseShadowDenoisePass _diffuseShadowDenoisePass;

        private ScreenSpaceShadowsPostPass _screenSpaceShadowsPostPass;

        private SubsurfaceScatteringPass _subsurfaceScatteringPass;

        private GroundTruthAmbientOcclusionPass _groundTruthAmbientOcclusionPass;
        
        private SetKeywordPass _enableSSAOPass;

        private SetKeywordPass _disableSSAOPass;

        private ContactShadowsPass _contactShadowsPass;

        private AreaLights.AreaLightsPass _areaLightsPass;

        private SetKeywordPass _enableAreaShadowMediumPass;

        private SetKeywordPass _disableAreaShadowMediumPass;

        private SetKeywordPass _enableAreaShadowHighPass;

        private SetKeywordPass _disableAreaShadowHighPass;

        private WeightedBlendedOITPass _weightedBlendedOitPass;

        private TransparentCopyPreDepthPass _transparentCopyPreDepthPass;

        private TransparentCopyPostDepthPass _transparentCopyPostDepthPass;

        private TransparentDepthOnlyPostPass _transparentDepthOnlyPass;

        private TransparentMotionVectorsPass _transparentMotionVectorsPass;

        private TransparentOverdrawPass _transparentOverdrawPass;

        private ColorPyramidPass _colorPyramidPass;

        private SetKeywordPass _enableScreenSpaceSubsurfaceScatteringPass;

        private SetKeywordPass _disableScreenSpaceSubsurfaceScatteringPass;

        private IllusionRendererData _rendererData;

        private IllusionRenderPipelineResources _renderPipelineResources;

        private PreIntegratedFGDPass _ggxAndDisneyDiffusePass;

        private PreIntegratedFGDPass _charlieAndFabricLambertPass;

        private ScreenSpaceReflectionPass _screenSpaceReflectionPass;

        private ScreenSpaceReflectionPass _transparentScreenSpaceReflectionPass;

        private CopyPreRefractionColorPass _copyPreRefractionColorPass;

        private WaterSSRDataPass _waterSSRDataPass;

        private SyncGraphicsFencePass _screenSpaceReflectionSyncFencePass;

        private SetKeywordPass _enableScreenSpaceReflectionPass;

        private SetKeywordPass _disableScreenSpaceReflectionPass;

        private ScreenSpaceGlobalIlluminationPass _screenSpaceGlobalIlluminationPass;
        
        private SetKeywordPass _enableScreenSpaceGlobalIlluminationPass;

        private SetKeywordPass _disableScreenSpaceGlobalIlluminationPass;

        private ForwardGBufferPass _forwardGBufferPass;

        private WetSurfaceMaskPass _wetSurfaceMaskPass;

        private WetSurfaceResetPass _wetSurfaceResetPass;

        private readonly List<WetSurfaceDecalData> _wetSurfaceDecals = new();
        private bool _reportedUnsupportedWetFormat;
        
        private StencilVRSGenerationPass _transparentStencilVRSPass;

        private CopyHistoryColorPass _copyHistoryColorPass;

        private DepthPyramidPass _depthPyramidPass;

        private SetKeywordPass _enableDeferredPass;

        private SetKeywordPass _disableDeferredPass;

        private ConvolutionBloomPass _convolutionBloomPass;

        private VolumetricFogGlobalsPass _volumetricFogGlobalsPass;

        private GenerateMaxZMaskPass _volumetricFogMaxZPass;

        private VolumeVoxelizationPass _volumetricFogVoxelizationPass;

        private VolumetricLightingPass _volumetricFogLightingPass;

        private VolumetricFilteringPass _volumetricFogFilteringPass;

        private ApplyVolumetricFogPass _applyVolumetricFogPass;


        private SunShaftsPass _sunShaftsPass;

        private SunShaftCasterManager _sunShaftCasterManager;

        private SetupPass _setupPass;

        private ShadowDataPass _shadowDataPass;

        private PerObjectShadowMainLightCasterScope _mainLightCasterScope;

        private AdvancedTonemappingPass _advancedTonemappingPass;

        private ExposurePass _exposurePass;

        private PostProcessingPostPass _processingPostPass;

        private PRTRelightPass _prtRelightPass;

        private SetKeywordPass _enablePRTGIPass;

        private SetKeywordPass _disablePRTGIPass;

#if DEBUG || UNITY_EDITOR
        private ExposureDebugPass _exposureDebugPass;
        
        private MotionVectorsDebugPass _motionVectorsDebugPass;
                        
        private StencilVRSDebugPass _stencilVRSDebugPass;

        private TransparentSSRDebugPass _transparentSSRDebugPass;

        private AreaLights.AreaLightShadowAtlasDebugPass _areaLightShadowAtlasDebugPass;

        private PRTCascadeDebugPass _prtCascadeDebugPass;

        private RayTracedGIDebugPass _rayTracedGIDebugPass;
#endif

        public override void Create()
        {
            Release();

            if (!_renderPipelineResources)
            {
                _renderPipelineResources = Resources.Load<IllusionRenderPipelineResources>(nameof(IllusionRenderPipelineResources));
            }

            if (Application.isPlaying)
            {
                Assert.IsTrue((bool)_renderPipelineResources, $"[IllusionRP] Missing {nameof(IllusionRenderPipelineResources)} which is not expected!");
            }
            else
            {
                // Do not block rendering in editor
                if (!_renderPipelineResources) return;
            }
            _rendererData = new IllusionRendererData(_renderPipelineResources);
            UpdateRenderDataSettings();
            _mainLightCasterScope = new PerObjectShadowMainLightCasterScope(
                additionalDirectionalPerObjectShadows, perObjectShadowRenderingLayer);

            _sceneShadowCasterManager = new ShadowCasterManager();

            _ggxAndDisneyDiffusePass = new PreIntegratedFGDPass(_rendererData, PreIntegratedFGD.FGDIndex.FGD_GGXAndDisneyDiffuse);
            _charlieAndFabricLambertPass = new PreIntegratedFGDPass(_rendererData, PreIntegratedFGD.FGDIndex.FGD_CharlieAndFabricLambert);
            _enableTransparentPerObjectShadowsPass = new SetKeywordPass(IllusionShaderKeywords._TRANSPARENT_PER_OBJECT_SHADOWS, true, RenderPassEvent.BeforeRendering);
            _disableTransparentPerObjectShadowsPass = new SetKeywordPass(IllusionShaderKeywords._TRANSPARENT_PER_OBJECT_SHADOWS, false, RenderPassEvent.BeforeRendering);

            _enableFragmentShadowBiasPass = new SetKeywordPass(IllusionShaderKeywords._SHADOW_BIAS_FRAGMENT, true, RenderPassEvent.BeforeRendering);
            _disableFragmentShadowBiasPass = new SetKeywordPass(IllusionShaderKeywords._SHADOW_BIAS_FRAGMENT, false, RenderPassEvent.BeforeRendering);

            _perObjShadowPass = new PerObjectShadowCasterPass(_rendererData);
            _perObjShadowPreviewPass = new PerObjectShadowCasterPreviewPass();

            _contactShadowsPass = new ContactShadowsPass(_rendererData);
            _areaLightsPass = new AreaLights.AreaLightsPass(_rendererData, areaLightCookieAtlasSize, areaLightCookieFormat);
            _enableAreaShadowMediumPass = new SetKeywordPass(IllusionShaderKeywords.AREA_SHADOW_MEDIUM, true, RenderPassEvent.BeforeRendering);
            _disableAreaShadowMediumPass = new SetKeywordPass(IllusionShaderKeywords.AREA_SHADOW_MEDIUM, false, RenderPassEvent.BeforeRendering);
            _enableAreaShadowHighPass = new SetKeywordPass(IllusionShaderKeywords.AREA_SHADOW_HIGH, true, RenderPassEvent.BeforeRendering);
            _disableAreaShadowHighPass = new SetKeywordPass(IllusionShaderKeywords.AREA_SHADOW_HIGH, false, RenderPassEvent.BeforeRendering);
            _screenSpaceShadowsPass = new ScreenSpaceShadowsPass(_rendererData);
            _screenSpaceShadowTemporalPass = new ScreenSpaceShadowTemporalPass(_rendererData);
            _diffuseShadowDenoisePass = new DiffuseShadowDenoisePass(_rendererData);
            _screenSpaceShadowsPostPass = new ScreenSpaceShadowsPostPass();
            _subsurfaceScatteringPass = new SubsurfaceScatteringPass(_rendererData);
            _groundTruthAmbientOcclusionPass = new GroundTruthAmbientOcclusionPass(_rendererData);
            
            _enableSSAOPass = new SetKeywordPass(ShaderKeywordStrings.ScreenSpaceOcclusion, true, RenderPassEvent.BeforeRendering);
            _disableSSAOPass = new SetKeywordPass(ShaderKeywordStrings.ScreenSpaceOcclusion, false, RenderPassEvent.BeforeRendering);


            _prtRelightPass = new PRTRelightPass(_rendererData);
            _enablePRTGIPass = new SetKeywordPass(IllusionShaderKeywords._PRT_GLOBAL_ILLUMINATION, true, RenderPassEvent.BeforeRendering);
            _disablePRTGIPass = new SetKeywordPass(IllusionShaderKeywords._PRT_GLOBAL_ILLUMINATION, false, RenderPassEvent.BeforeRendering);

            _weightedBlendedOitPass = new WeightedBlendedOITPass(oitFilterLayer);
            _transparentOverdrawPass = TransparentOverdrawPass.Create(oitOverrideStencil);
            _transparentDepthOnlyPass = new TransparentDepthOnlyPostPass(_rendererData);
            _transparentMotionVectorsPass = new TransparentMotionVectorsPass();
            _transparentCopyPreDepthPass = new TransparentCopyPreDepthPass();
            _transparentCopyPostDepthPass = new TransparentCopyPostDepthPass();

            _screenSpaceReflectionPass = new ScreenSpaceReflectionPass(_rendererData);
            _transparentScreenSpaceReflectionPass = new ScreenSpaceReflectionPass(_rendererData, true);
            _copyPreRefractionColorPass = new CopyPreRefractionColorPass(_rendererData);
            _waterSSRDataPass = new WaterSSRDataPass(_rendererData);
            _screenSpaceReflectionSyncFencePass = new SyncGraphicsFencePass(RenderPassEvent.BeforeRenderingOpaques, IllusionGraphicsFenceEvent.ScreenSpaceReflection, _rendererData);
            _enableScreenSpaceReflectionPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_REFLECTION, true, RenderPassEvent.BeforeRendering);
            _disableScreenSpaceReflectionPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_REFLECTION, false, RenderPassEvent.BeforeRendering);

            _screenSpaceGlobalIlluminationPass = new ScreenSpaceGlobalIlluminationPass(_rendererData);
            _enableScreenSpaceGlobalIlluminationPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_GLOBAL_ILLUMINATION, true, RenderPassEvent.BeforeRendering);
            _disableScreenSpaceGlobalIlluminationPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_GLOBAL_ILLUMINATION, false, RenderPassEvent.BeforeRendering);

            _enableDeferredPass = new SetKeywordPass(IllusionShaderKeywords._DEFERRED_RENDERING_PATH, true, RenderPassEvent.BeforeRendering);
            _disableDeferredPass = new SetKeywordPass(IllusionShaderKeywords._DEFERRED_RENDERING_PATH, false, RenderPassEvent.BeforeRendering);
            _forwardGBufferPass = new ForwardGBufferPass(_rendererData);
            _wetSurfaceMaskPass = new WetSurfaceMaskPass(_rendererData, _renderPipelineResources.wetSurfaceMaskShader,
                _renderPipelineResources.wetSurfaceBlurNormalsShader,
                _renderPipelineResources.wetSurfaceSmoothnessShader, _renderPipelineResources.wetSurfaceBlueNoise);
            _wetSurfaceResetPass = new WetSurfaceResetPass();
            _depthPyramidPass = new DepthPyramidPass(_rendererData);
            _colorPyramidPass = new ColorPyramidPass(_rendererData);
            _copyHistoryColorPass = CopyHistoryColorPass.Create(_rendererData);

            _enableScreenSpaceSubsurfaceScatteringPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_SSS, true, RenderPassEvent.BeforeRendering);
            _disableScreenSpaceSubsurfaceScatteringPass = new SetKeywordPass(IllusionShaderKeywords._SCREEN_SPACE_SSS, false, RenderPassEvent.BeforeRendering);

            _convolutionBloomPass = new ConvolutionBloomPass(_rendererData);
            _volumetricFogGlobalsPass = new VolumetricFogGlobalsPass(_rendererData);
            _volumetricFogMaxZPass = new GenerateMaxZMaskPass(_rendererData);
            _volumetricFogVoxelizationPass = new VolumeVoxelizationPass(_rendererData);
            _volumetricFogLightingPass = new VolumetricLightingPass(_rendererData);
            _volumetricFogFilteringPass = new VolumetricFilteringPass(_rendererData);
            _applyVolumetricFogPass = new ApplyVolumetricFogPass(_rendererData);
            _sunShaftsPass = new SunShaftsPass();
            _sunShaftCasterManager = new SunShaftCasterManager();
            _advancedTonemappingPass = new AdvancedTonemappingPass();
            _exposurePass = new ExposurePass(_rendererData);
            _processingPostPass = new PostProcessingPostPass(_rendererData);
            CreateDLSSNeuralRenderingBackend();
            CreateRayTracingPasses();

            _setupPass = new SetupPass(this, _rendererData);
            _shadowDataPass = new ShadowDataPass(_rendererData);
            _transparentStencilVRSPass = new StencilVRSGenerationPass(IllusionRenderPassEvent.TransparentStencilVRSPass);

#if DEBUG || UNITY_EDITOR
            _exposureDebugPass = new ExposureDebugPass(_rendererData);
            _motionVectorsDebugPass = new MotionVectorsDebugPass(_rendererData);
            _stencilVRSDebugPass = new StencilVRSDebugPass();
            _transparentSSRDebugPass = new TransparentSSRDebugPass(_rendererData);
            _rayTracedGIDebugPass = new RayTracedGIDebugPass(_rendererData);
            _areaLightShadowAtlasDebugPass = new AreaLights.AreaLightShadowAtlasDebugPass();
            _prtCascadeDebugPass = new PRTCascadeDebugPass();
            IllusionDebugPanels.Register(this);
#endif
        }

        public override void OnCameraPreCull(ScriptableRenderer renderer, in CameraData cameraData)
        {
            if (OffscreenCaptureSession.Get(cameraData.camera) != null)
                UniversalRenderingUtility.ConfigureOffscreenCapture(in cameraData);

            _mainLightCasterScope?.BeginCameraCull(cameraData.camera, renderer);
            // Collecting skinned renderers into the acceleration structure after the shadow casters are culled invalidates that culling.
            if (UseRayTracedGlobalIllumination(cameraData.camera, IllusionRuntimeRenderingConfig.Get(),
                    UniversalRenderingUtility.GetRenderingModeActual(renderer) == RenderingMode.Deferred))
                _rayTracedGlobalIlluminationPass.UpdateScene(cameraData.camera);
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var config = IllusionRuntimeRenderingConfig.Get();
            var offscreenCapture = OffscreenCaptureSession.Get(renderingData.cameraData.camera);
            bool isPreviewCamera = renderingData.cameraData.cameraType == CameraType.Preview;
            bool isGameCamera = renderingData.cameraData.cameraType == CameraType.Game;
            bool enableSceneShadow = !isPreviewCamera;
            bool isPostProcessEnabled = renderingData.postProcessingEnabled && renderingData.cameraData.postProcessEnabled;
            var isDeferred = UniversalRenderingUtility.GetRenderingModeActual(renderer) == RenderingMode.Deferred;
            bool supportsTransparentSSRCompute = SystemInfo.supportsComputeShaders
                                                 && SystemInfo.graphicsDeviceType is not GraphicsDeviceType.OpenGLES3;

            var contactShadowParam = VolumeManager.instance.stack.GetComponent<ContactShadows>();
            bool useContactShadows = config.EnableContactShadows
                                    && contactShadows && !isPreviewCamera 
                                    && contactShadowParam.enable.value;

            bool useTransparentShadow = transparentReceivePerObjectShadows && !isPreviewCamera;
            var areaLightingParam = VolumeManager.instance.stack.GetComponent<AreaLights.AreaLighting>();
            bool useAreaLights = config.EnableAreaLights
                                 && areaLights && !isPreviewCamera && !isDeferred
                                 && areaLightingParam.enable.value;
            var pcssParams = VolumeManager.instance.stack.GetComponent<PercentageCloserSoftShadows>();
            bool useShadowFilter = config.EnablePercentageCloserSoftShadows
                                   && pcssShadows
                                   && !isPreviewCamera
                                   && ScreenSpaceShadowTemporalPass.ShouldFilter(pcssParams, offscreenCapture != null);

            var ambientOcclusionParam = VolumeManager.instance.stack.GetComponent<GroundTruthAmbientOcclusion>();
            bool useAmbientOcclusion = config.EnableScreenSpaceAmbientOcclusion
                                       && groundTruthAO && !isPreviewCamera
                                       && renderingData.cameraData.cameraType != CameraType.Reflection
                                       && ambientOcclusionParam.enable.value;

            var screenSpaceReflectionParam = VolumeManager.instance.stack.GetComponent<ScreenSpaceReflection>();
            bool useScreenSpaceReflection = config.EnableScreenSpaceReflection
                                            && screenSpaceReflection && !isPreviewCamera
                                            && screenSpaceReflectionParam.enable.value;
            bool useTransparentScreenSpaceReflection = useScreenSpaceReflection
                                                        && transparentScreenSpaceReflection
                                                        && config.EnableTransparentScreenSpaceReflection
                                                        && supportsTransparentSSRCompute;

            bool useRayTracedGlobalIllumination = UseRayTracedGlobalIllumination(renderingData.cameraData.camera, config, isDeferred);
            var screenSpaceGlobalIlluminationParam = VolumeManager.instance.stack.GetComponent<ScreenSpaceGlobalIllumination>();
            bool useScreenSpaceGlobalIllumination = config.EnableScreenSpaceGlobalIllumination
                                                    && screenSpaceGlobalIllumination && !isPreviewCamera
                                                    && screenSpaceGlobalIlluminationParam.enable.value
                                                    && !useRayTracedGlobalIllumination;
            
            // ========================================= Post Processing ============================================================ //
            var convolutionBloomParam = VolumeManager.instance.stack.GetComponent<ConvolutionBloom>();
            bool useConvolutionBloom = convolutionBloom 
                                       && config.EnableConvolutionBloom
                                       && isPostProcessEnabled 
                                       && !isPreviewCamera 
                                       && convolutionBloomParam.IsActive();

            var volumetricFogParam = VolumeManager.instance.stack.GetComponent<VolumetricFog>();
            bool useVolumetricFog = config.EnableVolumetricFog
                                    && volumetricFog 
                                    && isPostProcessEnabled 
                                    && !isPreviewCamera 
                                    && volumetricFogParam.IsActive();

            var sunShaftsParam = VolumeManager.instance.stack.GetComponent<SunShafts>();
            bool useSunShafts = config.EnableSunShafts
                                && sunShafts
                                && isPostProcessEnabled
                                && !isPreviewCamera
                                && sunShaftsParam.IsActive();
            // ========================================= Post Processing ============================================================ //

            if (offscreenCapture == null && TryEnqueuePathTracing(renderer, ref renderingData, config, useConvolutionBloom, isPostProcessEnabled))
                return;

            // Path-traced cameras enqueue this pass in TryEnqueuePathTracing.
            renderer.EnqueuePass(_advancedTonemappingPass);

            bool usePrecomputedRadianceTransfer = config.EnablePrecomputedRadianceTransferGlobalIllumination
                                                  && precomputedRadianceTransferGI 
                                                  && !isPreviewCamera;
            bool hasValidVolume = PRTVolumeManager.ProbeVolume && PRTVolumeManager.ProbeVolume.IsActivate();
            _rendererData.SampleProbeVolumes = usePrecomputedRadianceTransfer && hasValidVolume;

            bool useForwardGBuffer = !isDeferred; // Replace DepthNormal with ForwardGBuffer in Forward/Forward+.
            bool useDepthPyramid = useAmbientOcclusion || useScreenSpaceReflection
                                   || useTransparentScreenSpaceReflection || useScreenSpaceGlobalIllumination
                                   || useRayTracedGlobalIllumination;
            bool useTAA = renderingData.cameraData.IsTemporalAAEnabled(); // Disable in scene view
            bool needHistoryColor = requireHistoryColor && !useTAA;
            bool useColorPyramid = useScreenSpaceReflection || useScreenSpaceGlobalIllumination;
            if (offscreenCapture != null)
            {
                offscreenCapture.PrepareRender(_rendererData, useColorPyramid, requireHistoryColor);
                useColorPyramid = offscreenCapture.IsSeed && offscreenCapture.SeedUsesPyramid;
                needHistoryColor = offscreenCapture.IsSeed && !useColorPyramid;
                if (offscreenCapture.IsSeed)
                {
                    renderingData.cameraData.postProcessEnabled = false;
                    useScreenSpaceReflection = false;
                    useTransparentScreenSpaceReflection = false;
                    useScreenSpaceGlobalIllumination = false;
                    useConvolutionBloom = false;
                    useSunShafts = false;
                    useVolumetricFog = false;
                }
            }

            bool useDepthPostPass = transparentDepthPostPass && !isPreviewCamera;
            bool useTransparentOverdrawPass = orderIndependentTransparency && oitTransparentOverdrawPass && !isPreviewCamera;

            bool isOffscreenDepth = UniversalRenderingUtility.IsOffscreenDepthTexture(in renderingData.cameraData);
            bool useTransparentMotionVectors = transparentMotionVectors && !isPreviewCamera && !isOffscreenDepth;
            WetSurfaceDecalRegistry.Collect(_wetSurfaceDecals);
            bool isWetCamera = renderingData.cameraData.cameraType == CameraType.SceneView ||
                               (isGameCamera &&
                                (!renderingData.cameraData.camera.TryGetComponent(out UniversalAdditionalCameraData wetCameraData) ||
                                 wetCameraData.renderType == CameraRenderType.Base));
            bool wetSurfaceRequested = wetSurfaceDecals && config.EnableWetSurfaceDecals &&
                                       !isDeferred && isWetCamera && !isOffscreenDepth &&
                                       _wetSurfaceDecals.Count > 0;
            bool wetFormatSupported = !wetSurfaceRequested || ForwardGBufferPass.SupportsWetSurfaceFormat();
            if (wetSurfaceRequested && !wetFormatSupported && !_reportedUnsupportedWetFormat)
            {
                IllusionLog.Error("Wet Surface: A blendable RGBA8 Forward GBuffer format is required.");
                _reportedUnsupportedWetFormat = true;
            }
            bool useWetSurface = wetSurfaceRequested && wetFormatSupported;
            if (useWetSurface)
                _wetSurfaceMaskPass.SetDecals(_wetSurfaceDecals);
            _forwardGBufferPass.SetWetSurfaceEnabled(useWetSurface);
            _wetSurfaceResetPass.SetEnabled(useWetSurface);
            bool prepareTransparentDepth = useDepthPostPass
                                           || (useTransparentScreenSpaceReflection && !isOffscreenDepth);
            bool useVrs = enableStencilVrs && ShadingRateInfo.supportsPerImageTile && config.EnableVrs;

            // Setup pass must run first
            renderer.EnqueuePass(_setupPass);
            renderer.EnqueuePass(_shadowDataPass);

            // BeforeRendering
            renderer.EnqueuePass(_ggxAndDisneyDiffusePass);
            renderer.EnqueuePass(_charlieAndFabricLambertPass);
            renderer.EnqueuePass(groundTruthAO ? _enableSSAOPass : _disableSSAOPass);
            renderer.EnqueuePass(useTransparentShadow ? _enableTransparentPerObjectShadowsPass : _disableTransparentPerObjectShadowsPass);
            renderer.EnqueuePass(subsurfaceScattering ? _enableScreenSpaceSubsurfaceScatteringPass : _disableScreenSpaceSubsurfaceScatteringPass);
            renderer.EnqueuePass(screenSpaceReflection || rayTracedGlobalIllumination
                ? _enableScreenSpaceReflectionPass : _disableScreenSpaceReflectionPass);
            renderer.EnqueuePass(screenSpaceGlobalIllumination || rayTracedGlobalIllumination
                ? _enableScreenSpaceGlobalIlluminationPass : _disableScreenSpaceGlobalIlluminationPass);
            renderer.EnqueuePass(isDeferred ? _enableDeferredPass : _disableDeferredPass);
            renderer.EnqueuePass(_wetSurfaceResetPass);
            renderer.EnqueuePass(precomputedRadianceTransferGI ? _enablePRTGIPass : _disablePRTGIPass);
            renderer.EnqueuePass(fragmentShadowBias ? _enableFragmentShadowBiasPass : _disableFragmentShadowBiasPass);
            // @IllusionRP: the tier keyword stays resident while the feature is on; volume / config only zero the light count.
            bool areaShadowKeyword = areaLights && !isDeferred;
            bool areaShadowHigh = areaShadowKeyword && areaShadowFilteringQuality == AreaLights.HDAreaShadowFilteringQuality.High;
            renderer.EnqueuePass(areaShadowKeyword && !areaShadowHigh ? _enableAreaShadowMediumPass : _disableAreaShadowMediumPass);
            renderer.EnqueuePass(areaShadowHigh ? _enableAreaShadowHighPass : _disableAreaShadowHighPass);

            // BeforeRenderingPrePasses
            if (prepareTransparentDepth)
            {
                renderer.EnqueuePass(_transparentCopyPreDepthPass);
            }

            if (useDepthPostPass)
            {
                renderer.EnqueuePass(_transparentDepthOnlyPass);
            }

            if (useTransparentMotionVectors)
            {
                _transparentMotionVectorsPass.Setup(orderIndependentTransparency, oitFilterLayer);
                renderer.EnqueuePass(_transparentMotionVectorsPass);
            }

            if (useDepthPyramid && !isOffscreenDepth)
            {
                renderer.EnqueuePass(_depthPyramidPass);
            }

            if (useForwardGBuffer)
            {
                renderer.EnqueuePass(_forwardGBufferPass);
            }
            if (useWetSurface)
            {
                renderer.EnqueuePass(_wetSurfaceMaskPass);
            }

            if (useVrs)
            {
                renderer.EnqueuePass(_transparentStencilVRSPass);
            }

            if (useAmbientOcclusion && !isOffscreenDepth)
            {
                renderer.EnqueuePass(_groundTruthAmbientOcclusionPass);
            }

            if ((screenSpaceReflection || rayTracedGlobalIllumination) && !isOffscreenDepth)
            {
                renderer.EnqueuePass(_screenSpaceReflectionPass);
            }
            if (useScreenSpaceReflection && !isOffscreenDepth)
            {
                renderer.EnqueuePass(_screenSpaceReflectionSyncFencePass); // Sync on BeforeRenderingOpaques
            }

            if (useScreenSpaceGlobalIllumination && !isOffscreenDepth)
            {
                renderer.EnqueuePass(_screenSpaceGlobalIlluminationPass);
            }

            if (useRayTracedGlobalIllumination)
            {
                renderer.EnqueuePass(_rayTracedGlobalIlluminationPass.SceneBuild);
                renderer.EnqueuePass(_rayTracedGlobalIlluminationPass);
            }

            renderer.EnqueuePass(enableSceneShadow ? _perObjShadowPass : _perObjShadowPreviewPass);

            _areaLightsPass.Setup(useAreaLights, enableSceneShadow, areaLightingParam, areaShadowFilteringQuality);
            renderer.EnqueuePass(_areaLightsPass);

            if (useContactShadows)
            {
                renderer.EnqueuePass(_contactShadowsPass);
                switch (contactShadowParam.shadowDenoiser.value)
                {
                    case ShadowDenoiser.None:
                        break;
                    case ShadowDenoiser.Spatial:
                        renderer.EnqueuePass(_diffuseShadowDenoisePass);
                        break;
                }
            }

            _prtRelightPass.FragmentShadowBias = fragmentShadowBias;
            renderer.EnqueuePass(_prtRelightPass);

            // AfterRenderingGBuffer
            renderer.EnqueuePass(_screenSpaceShadowsPass);
            if (useShadowFilter)
            {
                _screenSpaceShadowTemporalPass.ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal
                    | (offscreenCapture == null ? ScriptableRenderPassInput.Motion : ScriptableRenderPassInput.None));
                renderer.EnqueuePass(_screenSpaceShadowTemporalPass);
            }
            
            // Always add subsurface scattering, upload parameters only when feature is disabled.
            renderer.EnqueuePass(_subsurfaceScatteringPass);

            // AfterRenderingOpaques
            renderer.EnqueuePass(_screenSpaceShadowsPostPass);

            bool useScreenSpaceRefraction = screenSpaceRefraction
                                            && config.EnableScreenSpaceRefraction
                                            && !isPreviewCamera
                                            && !isOffscreenDepth;
            _copyPreRefractionColorPass.Setup(useScreenSpaceRefraction);
            renderer.EnqueuePass(_copyPreRefractionColorPass);

            if (!isPreviewCamera && !isOffscreenDepth)
            {
                if (useTransparentScreenSpaceReflection)
                    renderer.EnqueuePass(_waterSSRDataPass);

                // Clear the transparent reflection texture when screen space reflections are disabled.
                renderer.EnqueuePass(_transparentScreenSpaceReflectionPass);
            }

            // AfterRenderingTransparents
            if (orderIndependentTransparency)
            {
                renderer.EnqueuePass(_weightedBlendedOitPass);
            }

            if (useTransparentOverdrawPass)
            {
                renderer.EnqueuePass(_transparentCopyPostDepthPass);
                renderer.EnqueuePass(_transparentOverdrawPass);
            }

            if (useColorPyramid)
            {
                renderer.EnqueuePass(_colorPyramidPass);
            }
            else if (offscreenCapture?.SeedSubmitted != true)
            {
                _rendererData.SetColorPyramidHistoryMipCount(renderingData.cameraData.camera, 1);
            }

            // BeforeRenderingPostProcessing
            if (needHistoryColor)
            {
                renderer.EnqueuePass(_copyHistoryColorPass);
            }

            if (useConvolutionBloom)
            {
                renderer.EnqueuePass(_convolutionBloomPass);
            }

            if (useSunShafts)
            {
                renderer.EnqueuePass(_sunShaftsPass);
            }

            if (useVolumetricFog && !isDeferred && !renderingData.cameraData.camera.orthographic)
            {
                renderer.EnqueuePass(_volumetricFogGlobalsPass);
                renderer.EnqueuePass(_volumetricFogMaxZPass);
                renderer.EnqueuePass(_volumetricFogVoxelizationPass);
                renderer.EnqueuePass(_volumetricFogLightingPass);
                renderer.EnqueuePass(_volumetricFogFilteringPass);
                renderer.EnqueuePass(_applyVolumetricFogPass);
            }

            if (!isPreviewCamera) // Not let material preview affect game or scene view
            {
                // Control exposure in pass itself.
                renderer.EnqueuePass(_exposurePass);
            }

#if DEBUG || UNITY_EDITOR
            // Debug
            if (config.EnableMotionVectorsDebug)
            {
                renderer.EnqueuePass(_motionVectorsDebugPass);
            }
            if (config.ExposureDebugMode != ExposureDebugMode.None && isGameCamera)
            {
                renderer.EnqueuePass(_exposureDebugPass);
            }
            if (useAreaLights && config.EnableAreaLightShadowAtlasDebug)
            {
                renderer.EnqueuePass(_areaLightShadowAtlasDebugPass);
            }

            if (useVrs && config.EnableVrsDebug)
            {
                renderer.EnqueuePass(_stencilVRSDebugPass);
            }
            if (config.EnableTransparentScreenSpaceReflectionDebug)
            {
                renderer.EnqueuePass(_transparentSSRDebugPass);
            }
            if (useRayTracedGlobalIllumination && config.RayTracedGlobalIlluminationDebugView != RayTracedGIDebugView.None)
            {
                renderer.EnqueuePass(_rayTracedGIDebugPass);
            }
            if (config.EnablePRTCascadesDebug && _rendererData.SampleProbeVolumes)
            {
                renderer.EnqueuePass(_prtCascadeDebugPass);
            }
#endif
            // AfterRenderingPostProcessing
            renderer.EnqueuePass(_processingPostPass);

            if (offscreenCapture?.IsSeed != true)
                EnqueueDLSSNeuralRendering(renderer, ref renderingData, config, isPostProcessEnabled);
            if (offscreenCapture != null)
                renderer.EnqueuePass(_offscreenCaptureCompletionPass);
        }

        private void PerformSetup(ContextContainer frameData, IllusionRendererData rendererData)
        {
            UpdateRenderDataSettings();
            rendererData.TransparentScreenSpaceReflectionTexture = default;
            rendererData.RayTracedGIDebugTexture = default;
            rendererData.ScreenSpaceReflectionTexture = default;
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            var shadowData = frameData.Get<UniversalShadowData>();
            rendererData.Update(cameraData, lightData, shadowData);
            rendererData.LockOffscreenExposure();
            var config = IllusionRuntimeRenderingConfig.Get();
            bool isPreviewOrReflectCamera = cameraData.cameraType is CameraType.Preview or CameraType.Reflection;

            var contactShadowParam = VolumeManager.instance.stack.GetComponent<ContactShadows>();
            rendererData.ContactShadowsSampling = contactShadows
                                                  && !isPreviewOrReflectCamera
                                                  && config.EnableContactShadows
                                                  && contactShadowParam.enable.value;
            rendererData.PCSSShadowSampling = pcssShadows
                                              && !isPreviewOrReflectCamera
                                              && config.EnablePercentageCloserSoftShadows;
            var pcssParams = VolumeManager.instance.stack.GetComponent<PercentageCloserSoftShadows>();
            bool useShadowTemporalAccumulation = rendererData.PCSSShadowSampling && pcssParams.shadowTemporalAccumulation.value;

            bool useRayTracedGlobalIllumination = UseRayTracedGlobalIllumination(cameraData.camera, config,
                UniversalRenderingUtility.GetRenderingModeActual(cameraData.renderer) == RenderingMode.Deferred);
            var screenSpaceGlobalIlluminationParam =
                VolumeManager.instance.stack.GetComponent<ScreenSpaceGlobalIllumination>();
            bool useScreenSpaceGlobalIllumination = screenSpaceGlobalIllumination
                                                    && config.EnableScreenSpaceGlobalIllumination
                                                    && !isPreviewOrReflectCamera
                                                    && screenSpaceGlobalIlluminationParam.enable.value
                                                    && !useRayTracedGlobalIllumination;
            bool offscreenSeed = rendererData.OffscreenCapture?.IsSeed == true;
            rendererData.SampleScreenSpaceIndirectDiffuse = useScreenSpaceGlobalIllumination && !offscreenSeed;
            rendererData.SampleRayTracedIndirectDiffuse = useRayTracedGlobalIllumination;

            var screenSpaceReflectionParam = VolumeManager.instance.stack.GetComponent<ScreenSpaceReflection>();
            bool useScreenSpaceReflection = config.EnableScreenSpaceReflection
                                            && screenSpaceReflection && !isPreviewOrReflectCamera
                                            && screenSpaceReflectionParam.enable.value;
            rendererData.SampleScreenSpaceReflection = useScreenSpaceReflection && !offscreenSeed;
            rendererData.SampleTransparentScreenSpaceReflection = rendererData.SampleScreenSpaceReflection
                                                                   && transparentScreenSpaceReflection
                                                                   && config.EnableTransparentScreenSpaceReflection
                                                                   && SystemInfo.supportsComputeShaders
                                                                   && SystemInfo.graphicsDeviceType is not GraphicsDeviceType.OpenGLES3;
            rendererData.RequireHistoryDepthNormal = rendererData.IsOffscreenCapture
                ? offscreenSeed && useScreenSpaceGlobalIllumination
                : useScreenSpaceGlobalIllumination || useShadowTemporalAccumulation;

            var shadow = VolumeManager.instance.stack.GetComponent<PerObjectShadows>();
            bool supportsAdditionalDirectional =
                UniversalRenderingUtility.GetRenderingModeActual(cameraData.renderer) == RenderingMode.ForwardPlus;
            PerObjectShadowLightData perObjectShadowLight =
                PerObjectShadowLightData.Resolve(cameraData, lightData,
                    additionalDirectionalPerObjectShadows, supportsAdditionalDirectional);
            _sceneShadowCasterManager.Cull(cameraData, in perObjectShadowLight,
                PerObjectShadowCasterPass.MaxShadowCount,
                rendererData.ScaleWorldDistance(shadow.perObjectShadowLengthOffset.value),
                IllusionRuntimeRenderingConfig.Get().EnablePerObjectShadowDebug);
            _perObjShadowPass.Setup(_sceneShadowCasterManager, shadow,
                shadow.perObjectShadowDepthBits.value, in perObjectShadowLight);
            _sunShaftsPass.Setup(_sunShaftCasterManager);
        }

        private void UpdateRenderDataSettings()
        {
            var config = IllusionRuntimeRenderingConfig.Get();
            _rendererData.PerObjectShadowRenderingLayer = perObjectShadowRenderingLayer;
            _rendererData.AdditionalDirectionalPerObjectShadows = additionalDirectionalPerObjectShadows;
            _mainLightCasterScope?.UpdateSettings(
                additionalDirectionalPerObjectShadows, perObjectShadowRenderingLayer);
            _rendererData.WorldScale = Mathf.Max(0.001f, worldScale);
            // We should check compute shaders are supported whether we should fall back to fragment shader.
            // But currently IllusionRP only supports platforms that support compute shader.
            _rendererData.PreferComputeShader = preferComputeShader 
                                                && SystemInfo.supportsComputeShaders
                                                && config.EnableComputeShader;
            _rendererData.RequireHistoryColor = requireHistoryColor;
            _rendererData.EnableIndirectDiffuseRenderingLayers = enableIndirectDiffuseRenderingLayers;
        }

        private static void SafeDispose<TDisposable>(ref TDisposable disposable) where TDisposable : class, IDisposable
        {
            disposable?.Dispose();
            disposable = null;
        }

#if UNITY_EDITOR
        // URP can initialize a feature without constructing a renderer to dispose it.
        private void OnDisable() => Release();
#endif

        private void Release()
        {
            SafeDispose(ref _mainLightCasterScope);
            SafeDispose(ref _rendererData);
            SafeDispose(ref _diffuseShadowDenoisePass);
            SafeDispose(ref _groundTruthAmbientOcclusionPass);
            SafeDispose(ref _ggxAndDisneyDiffusePass);
            SafeDispose(ref _charlieAndFabricLambertPass);
            SafeDispose(ref _perObjShadowPass);
            SafeDispose(ref _screenSpaceShadowsPass);
            SafeDispose(ref _screenSpaceShadowTemporalPass);
            SafeDispose(ref _subsurfaceScatteringPass);
            SafeDispose(ref _contactShadowsPass);
            SafeDispose(ref _areaLightsPass);
            SafeDispose(ref _weightedBlendedOitPass);
            SafeDispose(ref _transparentDepthOnlyPass);
            SafeDispose(ref _transparentMotionVectorsPass);
            SafeDispose(ref _transparentCopyPreDepthPass);
            SafeDispose(ref _transparentCopyPostDepthPass);
            SafeDispose(ref _screenSpaceReflectionPass);
            SafeDispose(ref _transparentScreenSpaceReflectionPass);
            SafeDispose(ref _copyPreRefractionColorPass);
            SafeDispose(ref _waterSSRDataPass);
            SafeDispose(ref _screenSpaceGlobalIlluminationPass);
            SafeDispose(ref _forwardGBufferPass);
            SafeDispose(ref _wetSurfaceMaskPass);
            SafeDispose(ref _transparentStencilVRSPass);
            SafeDispose(ref _depthPyramidPass);
            SafeDispose(ref _convolutionBloomPass);
            SafeDispose(ref _volumetricFogLightingPass);
            SafeDispose(ref _applyVolumetricFogPass);
            _volumetricFogGlobalsPass = null;
            _volumetricFogMaxZPass = null;
            SafeDispose(ref _volumetricFogVoxelizationPass);
            _volumetricFogFilteringPass = null;
            SafeDispose(ref _sunShaftsPass);
            SafeDispose(ref _copyHistoryColorPass);
            SafeDispose(ref _colorPyramidPass);
            SafeDispose(ref _exposurePass);
            SafeDispose(ref _prtRelightPass);
            SafeDispose(ref _setupPass);
            SafeDispose(ref _dlssNeuralRenderingBackend);
            DisposeRayTracingPasses();

#if DEBUG || UNITY_EDITOR
            IllusionDebugPanels.Unregister(this);
            SafeDispose(ref _stencilVRSDebugPass);
            SafeDispose(ref _transparentSSRDebugPass);
            SafeDispose(ref _rayTracedGIDebugPass);
            SafeDispose(ref _areaLightShadowAtlasDebugPass);
            SafeDispose(ref _prtCascadeDebugPass);
            SafeDispose(ref _motionVectorsDebugPass);
            SafeDispose(ref _exposureDebugPass);
#endif
        }

        protected override void Dispose(bool disposing)
        {
            Release();
            base.Dispose(disposing);
        }
    }
}
