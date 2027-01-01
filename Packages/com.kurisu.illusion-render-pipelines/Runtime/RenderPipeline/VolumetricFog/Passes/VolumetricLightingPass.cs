using System;
using Illusion.Rendering.PostProcessing;
using Illusion.Rendering.PRTGI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class VolumetricLightingPass : ScriptableRenderPass, IDisposable
    {
        private static class ShaderIDs
        {
            public static readonly int _FogAnisotropy = Shader.PropertyToID("_FogAnisotropy");
            public static readonly int _HalfVoxelArcLength = Shader.PropertyToID("_HalfVoxelArcLength");
            public static readonly int _MainLightColorVolumetric = Shader.PropertyToID("_MainLightColorVolumetric");
            public static readonly int _MainLightDirection = Shader.PropertyToID("_MainLightDirection");
            public static readonly int _MainLightVolumetricShadowParams = Shader.PropertyToID("_MainLightVolumetricShadowParams");
            public static readonly int _AdditionalLightsVolumetricParams = Shader.PropertyToID("_AdditionalLightsVolumetricParams");
            public static readonly int _MaxZMaskTexture = Shader.PropertyToID("_MaxZMaskTexture");
            public static readonly int _VBufferUnitDepthTexelSpacing = Shader.PropertyToID("_VBufferUnitDepthTexelSpacing");
            public static readonly int _VBufferVoxelSize = Shader.PropertyToID("_VBufferVoxelSize");
            public static readonly int _VolumetricLightingExtinctionCutoff = Shader.PropertyToID("_VolumetricLightingExtinctionCutoff");
            public static readonly int _VolumetricAmbientProbe = Shader.PropertyToID("_VolumetricAmbientProbe");

            public static readonly int _VBufferHistory = Shader.PropertyToID("_VBufferHistory");
            public static readonly int _VBufferFeedback = Shader.PropertyToID("_VBufferFeedback");
            public static readonly int _VBufferSampleOffset = Shader.PropertyToID("_VBufferSampleOffset");
            public static readonly int _VBufferHistoryIsValid = Shader.PropertyToID("_VBufferHistoryIsValid");
            public static readonly int _VBufferPrevViewportSize = Shader.PropertyToID("_VBufferPrevViewportSize");
            public static readonly int _VBufferHistoryViewportScale = Shader.PropertyToID("_VBufferHistoryViewportScale");
            public static readonly int _VolumetricShadowViewBias = Shader.PropertyToID("_VolumetricShadowViewBias");
            public static readonly int _ProbeVolumeContributionWeight = Shader.PropertyToID("_ProbeVolumeContributionWeight");
            public static readonly int _VBufferHistoryViewportLimit = Shader.PropertyToID("_VBufferHistoryViewportLimit");
            public static readonly int _VBufferPrevDistanceEncodingParams = Shader.PropertyToID("_VBufferPrevDistanceEncodingParams");
            public static readonly int _VBufferPrevDistanceDecodingParams = Shader.PropertyToID("_VBufferPrevDistanceDecodingParams");
            public static readonly int _PrevCamPosWS = Shader.PropertyToID("_PrevCamPosWS");
            public static readonly int _VBufferPrevViewProjMatrix = Shader.PropertyToID("_VBufferPrevViewProjMatrix");

            public static readonly int _AdditionalLightsCount = Shader.PropertyToID("_AdditionalLightsCount");
            public static readonly int AdditionalLights = Shader.PropertyToID("AdditionalLights");
            public static readonly int urp_ZBinBuffer = Shader.PropertyToID("urp_ZBinBuffer");
            public static readonly int urp_TileBuffer = Shader.PropertyToID("urp_TileBuffer");
            public static readonly int urp_ZBins = Shader.PropertyToID("urp_ZBins");
            public static readonly int urp_Tiles = Shader.PropertyToID("urp_Tiles");
            public static readonly int _FPParams0 = Shader.PropertyToID("_FPParams0");
            public static readonly int _FPParams1 = Shader.PropertyToID("_FPParams1");
            public static readonly int _FPParams2 = Shader.PropertyToID("_FPParams2");
            public static readonly int _WorldSpaceCameraPos = Shader.PropertyToID("_WorldSpaceCameraPos");
            public static readonly int unity_MatrixV = Shader.PropertyToID("unity_MatrixV");

            public static readonly int _MainLightCookieTexture = Shader.PropertyToID("_MainLightCookieTexture");
            public static readonly int _AdditionalLightsCookieAtlasTexture = Shader.PropertyToID("_AdditionalLightsCookieAtlasTexture");
            public static readonly int _MainLightWorldToLight = Shader.PropertyToID("_MainLightWorldToLight");
            public static readonly int _MainLightCookieTextureFormat = Shader.PropertyToID("_MainLightCookieTextureFormat");
            public static readonly int _AdditionalLightsCookieAtlasTextureFormat = Shader.PropertyToID("_AdditionalLightsCookieAtlasTextureFormat");
            public static readonly int LightCookies = Shader.PropertyToID("LightCookies");
        }

        private const float LightCookieFormatNone = -1f;
        private const int ZeroLightCBVec4sPerLight = 5;

        private readonly IllusionRendererData _rendererData;
        private readonly ComputeShader _shader;
        private readonly int _kernel;
        private readonly LocalKeyword _disableTexture2DXArrayKeyword;
        private readonly LocalKeyword _enableReprojectionKeyword;
        private readonly LocalKeyword _offscreenMultisampleKeyword;
        private readonly LocalKeyword _supportLocalLightsKeyword;
        private readonly LocalKeyword _supportLocalLightsShadowsKeyword;
        private readonly LocalKeyword _lightFalloffQuadraticKeyword;
        private readonly LocalKeyword _probeVolumeContributionKeyword;
        private readonly Vector4[] _additionalLightsVolumetricParams = new Vector4[UniversalRenderPipeline.maxVisibleAdditionalLights];

        private RTHandle _mainLightCookieRTHandle;
        private RTHandle _cookieAtlasBinding;
        private Texture _mainLightCookieSrc;
        private GraphicsBuffer _zeroLightCB;
        private int _zeroLightCBMaxLights;

        private static readonly Vector2[] s_XySeq = ComputeHexagonalClosePackedSpheres7();
        private static readonly float[] s_ZSeq = { 7f / 14f, 3f / 14f, 11f / 14f, 5f / 14f, 9f / 14f, 1f / 14f, 13f / 14f };

        private class PassData
        {
            public ComputeShader cs;
            public int kernel;
            public bool enableReprojection;
            public bool offscreenMultisample;

            public LocalKeyword disableTexture2DXArrayKeyword;
            public LocalKeyword enableReprojectionKeyword;
            public LocalKeyword offscreenMultisampleKeyword;
            public LocalKeyword supportLocalLightsKeyword;
            public LocalKeyword supportLocalLightsShadowsKeyword;
            public LocalKeyword lightFalloffQuadraticKeyword;
            public LocalKeyword probeVolumeContributionKeyword;
            public bool enableProbeVolumeContribution;
            public float probeVolumeContributionWeight;
            public float shadowViewBias;
            public bool hasPRTBindings;
            public PRTShaderBindings prtBindings;
            public bool depthIsArray;
            public bool applyLocalLights;
            public bool useAdditionalLightShadows;
            public bool useQuadraticFalloff;
            public bool useStructuredBuffer;

            public TextureHandle depthTexture;
            public TextureHandle maxZMaskTexture;
            public TextureHandle vbufferDensity;
            public TextureHandle vbuffer;
            public TextureHandle exposureTexture;
            public TextureHandle prevExposureTexture;
            public TextureHandle historyBuffer;
            public TextureHandle feedbackBuffer;

            public Vector4 cameraPositionWS;
            public float cameraNearPlane;
            public Matrix4x4 coordToViewDirWS;
            public Matrix4x4 viewMatrix;

            public int vbufferW;
            public int vbufferH;
            public int sliceCount;
            public Vector4 vbufferViewportSize;
            public Vector2 voxelSize;
            public float unitDepthTexelSpacing;
            public Vector4 decodingParams;
            public Vector4 encodingParams;
            public float halfVoxelArcLength;

            public float fogAnisotropy;
            public float extinctionCutoff;
            public readonly Vector4[] ambientProbe = new Vector4[7];

            public Vector4 mainLightDirection;
            public Vector4 mainLightColorVolumetric;
            public Vector4 mainLightShadowParams;

            public Vector4[] additionalLightsVolumetricParams;
            public GraphicsBuffer additionalLightsCB;
            public int additionalLightsCBSizeBytes;
            public int additionalLightsCount;
            public GraphicsBuffer zBinsBuffer;
            public GraphicsBuffer tileMasksBuffer;
            public Vector4 fpParams0;
            public Vector4 fpParams1;
            public Vector4 fpParams2;

            public GraphicsBuffer zeroLightCB;
            public int zeroLightCBSizeBytes;
            public int zeroCookieCBSizeBytes;

            public LightCookieManager cookieManager;
            public TextureHandle whiteTexture;
            public TextureHandle mainCookieTexture;
            public Matrix4x4 mainCookieWorldToLight;
            public float mainCookieFormat;
            public TextureHandle additionalCookieAtlas;
            public RTHandle pendingCookieAtlas;

            public Vector4 sampleOffset;
            public uint historyIsValid;
            public Vector4 prevViewportSize;
            public Vector4 historyViewportScale;
            public Vector4 historyViewportLimit;
            public Vector4 prevEncodingParams;
            public Vector4 prevDecodingParams;
            public Vector4 prevCamPosWS;
            public Matrix4x4 prevViewProj;
        }

        public VolumetricLightingPass(IllusionRendererData rendererData)
        {
            _rendererData = rendererData;
            profilingSampler = new ProfilingSampler("Volumetric Fog Lighting");
            renderPassEvent = IllusionRenderPassEvent.VolumetricFogLightingPass;
            _shader = rendererData.RuntimeResources.volumetricFogLightingCS;
            if (_shader != null)
            {
                _kernel = _shader.FindKernel("VolumetricLighting");
                _disableTexture2DXArrayKeyword = new LocalKeyword(_shader, "DISABLE_TEXTURE2D_X_ARRAY");
                _enableReprojectionKeyword = new LocalKeyword(_shader, "ENABLE_REPROJECTION");
                _offscreenMultisampleKeyword = new LocalKeyword(_shader, "OFFSCREEN_MULTISAMPLE");
                _supportLocalLightsKeyword = new LocalKeyword(_shader, "SUPPORT_LOCAL_LIGHTS");
                _supportLocalLightsShadowsKeyword = new LocalKeyword(_shader, "SUPPORT_LOCAL_LIGHTS_SHADOWS");
                _lightFalloffQuadraticKeyword = new LocalKeyword(_shader, "_LIGHT_FALLOFF_QUADRATIC");
                _probeVolumeContributionKeyword = new LocalKeyword(_shader, "_PROBE_VOLUME_CONTRIBUTION_ENABLED");
            }
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Dispose()
        {
            _mainLightCookieRTHandle?.Release();
            _mainLightCookieRTHandle = null;
            _mainLightCookieSrc = null;
            _cookieAtlasBinding?.Release();
            _cookieAtlasBinding = null;

            _zeroLightCB?.Dispose();
            _zeroLightCB = null;
            _zeroLightCBMaxLights = 0;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_shader == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            var shadowData = frameData.Get<UniversalShadowData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogParamsValid || !fogData.volumetricFogEnabled || !fogData.vbufferDensity.IsValid())
                return;

            var maxZMaskTexture = fogData.maxZMaskTexture;
            if (!resourceData.cameraDepthTexture.IsValid() || !maxZMaskTexture.IsValid())
                return;

            if (cameraData.renderer is not UniversalRenderer universalRenderer)
                return;

            ForwardLights forwardLights = universalRenderer.IllusionForwardLights;
            if (forwardLights == null)
                return;

            ref readonly var vBufferParams = ref fogData.vBufferParams;
            Camera camera = cameraData.camera;
            bool depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;

            bool isOffscreenCapture = _rendererData.IsOffscreenCapture;
            bool offscreenMultisample = isOffscreenCapture && fogData.enableReprojection;
            var history = _rendererData.CurrentVolumetricFogHistory;
            bool cameraSupportsReprojection = camera.cameraType == CameraType.Game
                || (camera.cameraType == CameraType.SceneView && CoreUtils.AreAnimatedMaterialsEnabled(camera));
            bool reprojectionRequested = !isOffscreenCapture && fogData.enableReprojection && cameraSupportsReprojection && history != null;
            bool reprojectionActive = reprojectionRequested && history.PrepareFrame(
                camera.name,
                vBufferParams.vbufferW,
                vBufferParams.vbufferH,
                vBufferParams.sliceCount,
                _rendererData.ResetPostProcessingHistory);

            int frameIndex = history != null ? history.FrameIndex : Time.renderedFrameCount;

            bool applyLocalLights = fogData.lightFilter != VolumetricFogLightFilter.DirectionalOnly
                                    && UniversalVolumetricFogAccess.UsePersistentConstantBuffer
                                    && universalRenderer.IllusionUsesClusterLightLoop
                                    && forwardLights.IllusionZBinsBuffer != null
                                    && forwardLights.IllusionTileMasksBuffer != null;

            using (var builder = renderGraph.AddComputePass<PassData>("Volumetric Fog Lighting", out var passData))
            {
                passData.cs = _shader;
                passData.kernel = _kernel;
                passData.enableReprojection = reprojectionActive;
                passData.offscreenMultisample = offscreenMultisample;
                passData.disableTexture2DXArrayKeyword = _disableTexture2DXArrayKeyword;
                passData.enableReprojectionKeyword = _enableReprojectionKeyword;
                passData.offscreenMultisampleKeyword = _offscreenMultisampleKeyword;
                passData.supportLocalLightsKeyword = _supportLocalLightsKeyword;
                passData.supportLocalLightsShadowsKeyword = _supportLocalLightsShadowsKeyword;
                passData.lightFalloffQuadraticKeyword = _lightFalloffQuadraticKeyword;
                passData.probeVolumeContributionKeyword = _probeVolumeContributionKeyword;
                bool enableProbeVolume = fogData.enableProbeVolumeContribution && fogData.probeVolumeContributionWeight > 0f;
                bool hasPRT = enableProbeVolume && _rendererData.SampleProbeVolumes && frameData.Contains<PRTShaderResources>();
                bool hasAPV = enableProbeVolume && !hasPRT
                    && (Shader.IsKeywordEnabled("PROBE_VOLUMES_L1") || Shader.IsKeywordEnabled("PROBE_VOLUMES_L2"));
                passData.enableProbeVolumeContribution = hasPRT || hasAPV;
                passData.probeVolumeContributionWeight = fogData.probeVolumeContributionWeight;
                passData.shadowViewBias = fogData.shadowViewBias;
                passData.hasPRTBindings = hasPRT;
                if (hasPRT)
                {
                    passData.prtBindings = frameData.Get<PRTShaderResources>().Bindings;
                    passData.prtBindings.DeclareReads(builder);
                }
                passData.depthIsArray = depthIsArray;
                passData.applyLocalLights = applyLocalLights;
                passData.useAdditionalLightShadows = shadowData.supportsAdditionalLightShadows;
                passData.useQuadraticFalloff = applyLocalLights && UniversalRenderPipeline.IsQuadraticFalloffEnabled();
                passData.useStructuredBuffer = UniversalVolumetricFogAccess.UseStructuredBuffer;

                passData.vbufferW = vBufferParams.vbufferW;
                passData.vbufferH = vBufferParams.vbufferH;
                passData.sliceCount = vBufferParams.sliceCount;
                passData.coordToViewDirWS = vBufferParams.coordToViewDirWS;
                passData.decodingParams = vBufferParams.decodingParams;
                passData.encodingParams = vBufferParams.encodingParams;
                passData.vbufferViewportSize = vBufferParams.viewportSize;
                passData.halfVoxelArcLength = vBufferParams.halfVoxelArcLength;
                passData.voxelSize = vBufferParams.voxelSize;
                passData.unitDepthTexelSpacing = vBufferParams.unitDepthTexelSpacing;
                passData.cameraNearPlane = camera.nearClipPlane;
                passData.cameraPositionWS = camera.transform.position;
                passData.viewMatrix = cameraData.GetViewMatrix(0);

                SetupMainAndAdditionalLights(passData, fogData, lightData);

                passData.zBinsBuffer = forwardLights.IllusionZBinsBuffer;
                passData.tileMasksBuffer = forwardLights.IllusionTileMasksBuffer;
                UniversalVolumetricFogAccess.GetForwardPlusParams(
                    forwardLights,
                    cameraData,
                    out passData.fpParams0,
                    out passData.fpParams1,
                    out passData.fpParams2);

                passData.additionalLightsCB = forwardLights.IllusionAdditionalLightsConstantBuffer;
                passData.additionalLightsCBSizeBytes = forwardLights.IllusionAdditionalLightsConstantBufferSizeBytes;
                passData.additionalLightsCount = applyLocalLights ? lightData.additionalLightsCount : 0;

                EnsureZeroStandInBuffer(passData);
                SetupLightCookies(renderGraph, builder, passData, fogData, lightData, forwardLights.IllusionLightCookieManager);

                passData.fogAnisotropy = fogData.fogAnisotropy;
                passData.extinctionCutoff = fogData.extinctionCutoff;
                ConvolveAmbientProbe(fogData.fogAnisotropy, fogData.ambientLightMultiplier, passData.ambientProbe);

                int sampleIndex = Math.Abs(frameIndex) % 7;
                passData.sampleOffset = new Vector4(s_XySeq[sampleIndex].x, s_XySeq[sampleIndex].y, s_ZSeq[sampleIndex], frameIndex);

                if (reprojectionActive)
                {
                    passData.feedbackBuffer = renderGraph.ImportTexture(history.CurrentTexture);
                    builder.UseTexture(passData.feedbackBuffer, AccessFlags.Write);

                    passData.historyBuffer = renderGraph.ImportTexture(history.PreviousTexture);
                    builder.UseTexture(passData.historyBuffer, AccessFlags.Read);

                    bool valid = history.IsHistoryValid;
                    passData.historyIsValid = valid ? 1u : 0u;
                    passData.prevViewportSize = valid ? history.PreviousViewportSize : vBufferParams.viewportSize;
                    passData.historyViewportScale = history.PreviousViewportScale;
                    passData.historyViewportLimit = history.PreviousViewportLimit;
                    passData.prevEncodingParams = valid ? history.PreviousDepthEncodingParams : vBufferParams.encodingParams;
                    passData.prevDecodingParams = valid ? history.PreviousDepthDecodingParams : vBufferParams.decodingParams;
                    passData.prevCamPosWS = valid
                        ? new Vector4(history.PreviousCameraPositionWS.x, history.PreviousCameraPositionWS.y, history.PreviousCameraPositionWS.z, 0f)
                        : passData.cameraPositionWS;
                    Matrix4x4 currentUnjitteredVP = UniversalVolumetricFogAccess.GetUnjitteredGPUViewProjectionMatrix(cameraData, 0);
                    passData.prevViewProj = valid ? history.PreviousViewProjMatrix : currentUnjitteredVP;

                    history.CommitFrame(
                        currentUnjitteredVP,
                        camera.transform.position,
                        vBufferParams.encodingParams,
                        vBufferParams.decodingParams);
                }

                passData.depthTexture = resourceData.cameraDepthTexture;
                builder.UseTexture(passData.depthTexture, AccessFlags.Read);

                passData.maxZMaskTexture = maxZMaskTexture;
                builder.UseTexture(passData.maxZMaskTexture, AccessFlags.Read);

                if (resourceData.mainShadowsTexture.IsValid())
                    builder.UseTexture(resourceData.mainShadowsTexture, AccessFlags.Read);
                if (resourceData.additionalShadowsTexture.IsValid())
                    builder.UseTexture(resourceData.additionalShadowsTexture, AccessFlags.Read);

                passData.vbufferDensity = fogData.vbufferDensity;
                builder.UseTexture(passData.vbufferDensity, AccessFlags.Read);

                passData.exposureTexture = renderGraph.ImportTexture(_rendererData.GetExposureTexture());
                passData.prevExposureTexture = renderGraph.ImportTexture(_rendererData.GetPreviousExposureTexture());
                builder.UseTexture(passData.exposureTexture, AccessFlags.Read);
                builder.UseTexture(passData.prevExposureTexture, AccessFlags.Read);

                passData.vbuffer = renderGraph.CreateTexture(new TextureDesc(vBufferParams.vbufferW, vBufferParams.vbufferH)
                {
                    format = GraphicsFormat.R16G16B16A16_SFloat,
                    dimension = TextureDimension.Tex3D,
                    slices = vBufferParams.sliceCount,
                    enableRandomWrite = true,
                    name = "VBuffer Lighting"
                });
                builder.UseTexture(passData.vbuffer, AccessFlags.ReadWrite);
                builder.SetGlobalTextureAfterPass(passData.vbuffer, SharedIDs._VBuffer);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (PassData data, ComputeGraphContext ctx) => ExecutePass(data, ctx));

                fogData.vbuffer = passData.vbuffer;
            }
        }

        private void SetupMainAndAdditionalLights(PassData passData, VolumetricFogFrameData fogData, UniversalLightData lightData)
        {
            var visibleLights = lightData.visibleLights;
            int mainLightIndex = lightData.mainLightIndex;

            bool includeMainLight = fogData.lightFilter != VolumetricFogLightFilter.LocalOnly;
            if (includeMainLight && mainLightIndex >= 0 && mainLightIndex < visibleLights.Length)
            {
                VisibleLight mainLight = visibleLights[mainLightIndex];
                Vector4 dir = -mainLight.localToWorldMatrix.GetColumn(2);
                passData.mainLightDirection = new Vector4(dir.x, dir.y, dir.z, 0f);

                float mult = 1f;
                float sd = 1f;
                if (mainLight.light != null && mainLight.light.TryGetComponent<VolumetricAdditionalLight>(out var mainVolLight))
                {
                    mult = mainVolLight.enabled ? mainVolLight.Scattering : 0f;
                    sd = mainVolLight.enabled ? Mathf.Clamp01(mainVolLight.ShadowDimmer) : 0f;
                }

                Color col = mainLight.finalColor * mult;
                passData.mainLightColorVolumetric = new Vector4(col.r, col.g, col.b, 0f);
                passData.mainLightShadowParams = new Vector4(sd, 1f - sd, 0f, 0f);
            }
            else
            {
                passData.mainLightDirection = new Vector4(0f, 1f, 0f, 0f);
                passData.mainLightColorVolumetric = Vector4.zero;
                passData.mainLightShadowParams = new Vector4(0f, 1f, 0f, 0f);
            }

            Array.Clear(_additionalLightsVolumetricParams, 0, _additionalLightsVolumetricParams.Length);
            if (fogData.lightFilter != VolumetricFogLightFilter.DirectionalOnly)
            {
                int additionalIndex = 0;
                int maxLights = _additionalLightsVolumetricParams.Length;
                for (int i = 0; i < visibleLights.Length && additionalIndex < maxLights; i++)
                {
                    if (i == mainLightIndex)
                        continue;

                    Vector4 packed = Vector4.zero;
                    Light light = visibleLights[i].light;
                    if (light != null
                        && VolumetricLightManager.TryGetVolumetricAdditionalLight(light, out var volumetricLight)
                        && volumetricLight.gameObject.activeInHierarchy
                        && volumetricLight.enabled
                        && volumetricLight.Scattering > 0f)
                    {
                        float shadowDimmer = Mathf.Clamp01(volumetricLight.ShadowDimmer);
                        packed = new Vector4(volumetricLight.Scattering, shadowDimmer, 1f - shadowDimmer, 0f);
                    }

                    _additionalLightsVolumetricParams[additionalIndex++] = packed;
                }
            }

            passData.additionalLightsVolumetricParams = _additionalLightsVolumetricParams;
        }

        private void EnsureZeroStandInBuffer(PassData passData)
        {
            int maxLights = UniversalRenderPipeline.maxVisibleAdditionalLights;
            int additionalLightsVec4 = ZeroLightCBVec4sPerLight * maxLights;
            int cookieVec4 = maxLights * 6 + CoreUtils.DivRoundUp(maxLights, 32);
            if (_zeroLightCB == null || _zeroLightCBMaxLights != maxLights)
            {
                _zeroLightCB?.Dispose();
                _zeroLightCB = new GraphicsBuffer(GraphicsBuffer.Target.Constant, cookieVec4, 16);
                _zeroLightCB.SetData(new Vector4[cookieVec4]);
                _zeroLightCBMaxLights = maxLights;
            }

            passData.zeroLightCB = _zeroLightCB;
            passData.zeroLightCBSizeBytes = additionalLightsVec4 * 16;
            passData.zeroCookieCBSizeBytes = cookieVec4 * 16;
        }

        private void SetupLightCookies(
            RenderGraph renderGraph,
            IComputeRenderGraphBuilder builder,
            PassData passData,
            VolumetricFogFrameData fogData,
            UniversalLightData lightData,
            LightCookieManager cookieManager)
        {
            passData.whiteTexture = renderGraph.defaultResources.whiteTexture;
            passData.cookieManager = fogData.enableLightCookies ? cookieManager : null;

            Texture mainCookie = null;
            passData.mainCookieWorldToLight = Matrix4x4.identity;
            passData.mainCookieFormat = LightCookieFormatNone;
            if (passData.cookieManager != null && lightData.mainLightIndex >= 0 && lightData.mainLightIndex < lightData.visibleLights.Length)
            {
                var mainLight = lightData.visibleLights[lightData.mainLightIndex];
                UniversalVolumetricFogAccess.TryGetMainLightCookieData(
                    cookieManager,
                    ref mainLight,
                    out mainCookie,
                    out passData.mainCookieWorldToLight,
                    out passData.mainCookieFormat);
            }

            if (mainCookie != null)
            {
                if (_mainLightCookieRTHandle == null || _mainLightCookieRTHandle.externalTexture == null || _mainLightCookieSrc != mainCookie)
                {
                    _mainLightCookieRTHandle?.Release();
                    _mainLightCookieRTHandle = RTHandles.Alloc(mainCookie);
                    _mainLightCookieSrc = mainCookie;
                }
                passData.mainCookieTexture = renderGraph.ImportTexture(_mainLightCookieRTHandle);
                builder.UseTexture(passData.mainCookieTexture, AccessFlags.Read);
            }
            else
            {
                passData.mainCookieTexture = passData.whiteTexture;
            }

            builder.UseTexture(passData.whiteTexture, AccessFlags.Read);

            passData.pendingCookieAtlas = null;
            passData.additionalCookieAtlas = passData.whiteTexture;
            if (passData.cookieManager == null || passData.additionalLightsCount == 0)
                return;

            var atlas = UniversalVolumetricFogAccess.GetAdditionalLightsCookieAtlasTexture(cookieManager);
            if (atlas != null)
            {
                passData.additionalCookieAtlas = renderGraph.ImportTexture(atlas);
            }
            else
            {
                // URP allocates the first atlas during execution. Import its wrapper now and bind the texture after light setup.
                _cookieAtlasBinding ??= RTHandles.Alloc(new RenderTargetIdentifier(ShaderIDs._AdditionalLightsCookieAtlasTexture),
                    "Universal Light Cookie Atlas");
                passData.pendingCookieAtlas = _cookieAtlasBinding;
                var asset = UniversalRenderPipeline.asset;
                var size = asset.additionalLightsCookieResolution;
                passData.additionalCookieAtlas = renderGraph.ImportTexture(_cookieAtlasBinding, new RenderTargetInfo
                {
                    width = size.x, height = size.y, volumeDepth = 1, msaaSamples = 1, format = asset.additionalLightsCookieFormat
                });
            }
            builder.UseTexture(passData.additionalCookieAtlas, AccessFlags.Read);
        }

        private static void ExecutePass(PassData data, ComputeGraphContext ctx)
        {
            var cmd = ctx.cmd;
            var cs = data.cs;
            int kernel = data.kernel;

            cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !data.depthIsArray);
            cmd.SetKeyword(cs, data.enableReprojectionKeyword, data.enableReprojection);
            cmd.SetKeyword(cs, data.offscreenMultisampleKeyword, data.offscreenMultisample);
            cmd.SetKeyword(cs, data.supportLocalLightsKeyword, data.applyLocalLights && !data.useAdditionalLightShadows);
            cmd.SetKeyword(cs, data.supportLocalLightsShadowsKeyword, data.applyLocalLights && data.useAdditionalLightShadows);
            cmd.SetKeyword(cs, data.lightFalloffQuadraticKeyword, data.useQuadraticFalloff);
            cmd.SetKeyword(cs, data.probeVolumeContributionKeyword, data.enableProbeVolumeContribution);
            cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricShadowViewBias, data.shadowViewBias);
            cmd.SetComputeFloatParam(cs, ShaderIDs._ProbeVolumeContributionWeight, data.probeVolumeContributionWeight);
            cmd.SetComputeTextureParam(cs, kernel, IllusionShaderProperties._ExposureTexture, data.exposureTexture);
            cmd.SetComputeTextureParam(cs, kernel, IllusionShaderProperties._PrevExposureTexture, data.prevExposureTexture);
            if (data.hasPRTBindings)
                data.prtBindings.Bind(cmd, cs, kernel);

            cmd.SetComputeMatrixParam(cs, SharedIDs._VBufferCoordToViewDirWS, data.coordToViewDirWS);
            cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
            cmd.SetComputeVectorParam(cs, SharedIDs._DepthEncodingParams, data.encodingParams);
            cmd.SetComputeVectorParam(cs, SharedIDs._VBufferSize, data.vbufferViewportSize);
            cmd.SetComputeVectorParam(cs, ShaderIDs._MainLightDirection, data.mainLightDirection);
            cmd.SetComputeVectorParam(cs, ShaderIDs._MainLightColorVolumetric, data.mainLightColorVolumetric);
            cmd.SetComputeVectorParam(cs, ShaderIDs._MainLightVolumetricShadowParams, data.mainLightShadowParams);
            if (data.applyLocalLights)
                cmd.SetComputeVectorArrayParam(cs, ShaderIDs._AdditionalLightsVolumetricParams, data.additionalLightsVolumetricParams);
            cmd.SetComputeFloatParam(cs, ShaderIDs._FogAnisotropy, data.fogAnisotropy);
            cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricLightingExtinctionCutoff, data.extinctionCutoff);
            cmd.SetComputeVectorArrayParam(cs, ShaderIDs._VolumetricAmbientProbe, data.ambientProbe);
            cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferVoxelSize, data.voxelSize);
            cmd.SetComputeFloatParam(cs, ShaderIDs._VBufferUnitDepthTexelSpacing, data.unitDepthTexelSpacing);
            cmd.SetComputeIntParam(cs, SharedIDs._VBufferSliceCount, data.sliceCount);
            cmd.SetComputeFloatParam(cs, SharedIDs._VBufferRcpSliceCount, 1.0f / data.sliceCount);
            cmd.SetComputeFloatParam(cs, SharedIDs._CameraNearPlane, data.cameraNearPlane);
            cmd.SetComputeFloatParam(cs, ShaderIDs._HalfVoxelArcLength, data.halfVoxelArcLength);
            cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);
            cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferSampleOffset, data.sampleOffset);

            cmd.SetComputeTextureParam(cs, kernel, SharedIDs._CameraDepthTexture, data.depthTexture);
            cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._MaxZMaskTexture, data.maxZMaskTexture);
            cmd.SetComputeTextureParam(cs, kernel, SharedIDs._VBufferDensity, data.vbufferDensity);
            cmd.SetComputeTextureParam(cs, kernel, SharedIDs._VBuffer, data.vbuffer);

            GraphicsBuffer additionalLightsCB = data.additionalLightsCB ?? data.zeroLightCB;
            int additionalLightsCBBytes = data.additionalLightsCB != null ? data.additionalLightsCBSizeBytes : data.zeroLightCBSizeBytes;
            cmd.SetComputeConstantBufferParam(cs, ShaderIDs.AdditionalLights, additionalLightsCB, 0, additionalLightsCBBytes);
            cmd.SetComputeVectorParam(cs, ShaderIDs._AdditionalLightsCount, new Vector4(data.additionalLightsCount, 0f, 0f, 0f));

            if (data.zBinsBuffer != null && data.tileMasksBuffer != null)
            {
                if (data.useStructuredBuffer)
                {
                    cmd.SetComputeBufferParam(cs, kernel, ShaderIDs.urp_ZBins, data.zBinsBuffer);
                    cmd.SetComputeBufferParam(cs, kernel, ShaderIDs.urp_Tiles, data.tileMasksBuffer);
                }
                else
                {
                    cmd.SetComputeConstantBufferParam(cs, ShaderIDs.urp_ZBinBuffer, data.zBinsBuffer, 0, UniversalRenderPipeline.maxZBinWords * 4);
                    cmd.SetComputeConstantBufferParam(cs, ShaderIDs.urp_TileBuffer, data.tileMasksBuffer, 0, UniversalRenderPipeline.maxTileWords * 4);
                }

                cmd.SetComputeVectorParam(cs, ShaderIDs._FPParams0, data.fpParams0);
                cmd.SetComputeVectorParam(cs, ShaderIDs._FPParams1, data.fpParams1);
                cmd.SetComputeVectorParam(cs, ShaderIDs._FPParams2, data.fpParams2);
                cmd.SetComputeVectorParam(cs, ShaderIDs._WorldSpaceCameraPos, data.cameraPositionWS);
                cmd.SetComputeMatrixParam(cs, ShaderIDs.unity_MatrixV, data.viewMatrix);
            }

            var cookieManager = data.cookieManager;
            bool sampleCookies = UniversalVolumetricFogAccess.IsLightCookieKeywordEnabled(cookieManager);
            cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._MainLightCookieTexture, data.mainCookieTexture);
            cmd.SetComputeMatrixParam(cs, ShaderIDs._MainLightWorldToLight, data.mainCookieWorldToLight);
            cmd.SetComputeFloatParam(cs, ShaderIDs._MainLightCookieTextureFormat, sampleCookies ? data.mainCookieFormat : LightCookieFormatNone);

            var atlas = data.whiteTexture;
            float format = LightCookieFormatNone;
            GraphicsBuffer cookieCB = data.zeroLightCB;
            int cookieCBBytes = data.zeroCookieCBSizeBytes;
            if (sampleCookies && data.additionalLightsCount > 0
                && UniversalVolumetricFogAccess.TryGetAdditionalLightsCookieConstantBuffer(cookieManager, out var buffer, out int size))
            {
                if (data.pendingCookieAtlas != null)
                {
                    var currentAtlas = UniversalVolumetricFogAccess.GetAdditionalLightsCookieAtlasTexture(cookieManager);
                    RTHandleStaticHelpers.SetRTHandleUserManagedWrapper(ref data.pendingCookieAtlas, currentAtlas.nameID);
                }
                atlas = data.additionalCookieAtlas;
                format = cookieManager.additionalLightsCookieAtlasFormat;
                cookieCB = buffer;
                cookieCBBytes = size;
            }
            cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._AdditionalLightsCookieAtlasTexture, atlas);
            cmd.SetComputeFloatParam(cs, ShaderIDs._AdditionalLightsCookieAtlasTextureFormat, format);
            cmd.SetComputeConstantBufferParam(cs, ShaderIDs.LightCookies, cookieCB, 0, cookieCBBytes);

            if (data.enableReprojection)
            {
                cmd.SetComputeIntParam(cs, ShaderIDs._VBufferHistoryIsValid, (int)data.historyIsValid);
                cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferPrevViewportSize, data.prevViewportSize);
                cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferHistoryViewportScale, data.historyViewportScale);
                cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferHistoryViewportLimit, data.historyViewportLimit);
                cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferPrevDistanceEncodingParams, data.prevEncodingParams);
                cmd.SetComputeVectorParam(cs, ShaderIDs._VBufferPrevDistanceDecodingParams, data.prevDecodingParams);
                cmd.SetComputeVectorParam(cs, ShaderIDs._PrevCamPosWS, data.prevCamPosWS);
                cmd.SetComputeMatrixParam(cs, ShaderIDs._VBufferPrevViewProjMatrix, data.prevViewProj);
                cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._VBufferHistory, data.historyBuffer);
                cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._VBufferFeedback, data.feedbackBuffer);
            }

            int dispatchX = CoreUtils.DivRoundUp(data.vbufferW, 8);
            int dispatchY = CoreUtils.DivRoundUp(data.vbufferH, 8);
            cmd.DispatchCompute(cs, kernel, dispatchX, dispatchY, 1);
        }

        private static void ConvolveAmbientProbe(float g, float multiplier, Vector4[] output)
        {
            var sh = RenderSettings.ambientProbe;

            const float fC0 = 0.2820947918f, fC1 = 0.3257350079f;
            const float fC2 = 0.2731371076f, fC3 = 0.0788478913f, fC4 = 0.1365685538f;
            for (int c = 0; c < 3; c++)
            {
                sh[c, 0] /= fC0;
                sh[c, 1] /= -fC1; sh[c, 2] /= fC1; sh[c, 3] /= -fC1;
                sh[c, 4] /= fC2; sh[c, 5] /= -fC2; sh[c, 6] /= fC3; sh[c, 7] /= -fC2; sh[c, 8] /= fC4;
            }

            float g2 = g * g;
            float zh0 = 0.282095f;
            float zh1 = 0.293162f * g * (4.0f + g2) / (2.0f + g2);
            float zh2 = (0.126157f + 1.44179f * g2 + 0.324403f * g2 * g2) / (2.0f + g2);

            float p0 = Mathf.Sqrt(4.0f * Mathf.PI) * zh0 * multiplier;
            float p1 = Mathf.Sqrt(4.0f * Mathf.PI / 3.0f) * zh1 * multiplier;
            float p2 = Mathf.Sqrt(4.0f * Mathf.PI / 5.0f) * zh2 * multiplier;
            for (int c = 0; c < 3; c++)
            {
                sh[c, 0] *= p0;
                sh[c, 1] *= p1; sh[c, 2] *= p1; sh[c, 3] *= p1;
                sh[c, 4] *= p2; sh[c, 5] *= p2; sh[c, 6] *= p2; sh[c, 7] *= p2; sh[c, 8] *= p2;
            }

            const float k0 = 0.2820947918f, k1 = 0.4886025119f;
            const float k2 = 1.0925484306f, k3 = 0.3153915653f, k4 = 0.5462742153f;
            for (int c = 0; c < 3; c++)
            {
                sh[c, 0] *= k0;
                sh[c, 1] *= -k1; sh[c, 2] *= k1; sh[c, 3] *= -k1;
                sh[c, 4] *= k2; sh[c, 5] *= -k2; sh[c, 6] *= k3; sh[c, 7] *= -k2; sh[c, 8] *= k4;
            }

            for (int c = 0; c < 3; c++)
            {
                output[c] = new Vector4(sh[c, 3], sh[c, 1], sh[c, 2], sh[c, 0] - sh[c, 6]);
                output[3 + c] = new Vector4(sh[c, 4], sh[c, 5], sh[c, 6] * 3.0f, sh[c, 7]);
            }
            output[6] = new Vector4(sh[0, 8], sh[1, 8], sh[2, 8], 1.0f);
        }

        private static Vector2[] ComputeHexagonalClosePackedSpheres7()
        {
            const float r = 0.17054068870105443882f;
            float d = 2f * r;
            float s = r * Mathf.Sqrt(3f);
            var coords = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(-d, 0f),
                new Vector2(d, 0f),
                new Vector2(-r, -s),
                new Vector2(r, s),
                new Vector2(r, -s),
                new Vector2(-r, s),
            };
            const float cos15 = 0.96592582628906828675f;
            const float sin15 = 0.25881904510252076235f;
            for (int i = 0; i < coords.Length; i++)
            {
                var c = coords[i];
                coords[i] = new Vector2(c.x * cos15 - c.y * sin15, c.x * sin15 + c.y * cos15);
            }
            return coords;
        }
    }
}
