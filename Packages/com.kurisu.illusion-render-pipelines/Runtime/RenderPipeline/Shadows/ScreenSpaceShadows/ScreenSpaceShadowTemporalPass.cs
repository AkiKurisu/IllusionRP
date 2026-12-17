using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Illusion.Rendering.RayTracing;

namespace Illusion.Rendering.Shadows
{
    public class ScreenSpaceShadowTemporalPass : ScriptableRenderPass, IDisposable
    {
        private readonly IllusionRendererData _rendererData;
        private readonly ComputeShader _temporalFilterCS;
        private readonly DiffuseShadowDenoiser _diffuseShadowDenoiser;

        private readonly int _validateHistoryKernel;
        private readonly int _temporalAccumulationSingleKernel;
        private readonly int _temporalAccumulationColorKernel;
        private readonly int _copyHistoryKernel;
        private readonly int _compositeContactShadowKernel;

        private readonly ProfilingSampler _temporalSampler = new("Screen Space Shadow Temporal");
        private readonly ProfilingSampler _spatialSampler = new("Screen Space Shadow Spatial");
        private readonly ProfilingSampler _contactCompositeSampler = new("Screen Space Shadow Contact Composite");

        private class TemporalPassData
        {
            public ComputeShader TemporalFilterCS;
            public int ValidateHistoryKernel;
            public int TemporalAccumulationKernel;
            public int CopyHistoryKernel;
            public int Width;
            public int Height;
            public int ViewCount;
            public bool Color;
            public float HistoryValidity;
            public float PixelSpreadAngleTangent;
            public Vector4 HistorySizeAndScale;
            public Vector4 ResolutionMultiplier;
            public TextureHandle DepthTexture;
            public TextureHandle HistoryDepthTexture;
            public TextureHandle NormalTexture;
            public TextureHandle HistoryNormalTexture;
            public TextureHandle MotionVectorTexture;
            public TextureHandle InputShadowTexture;
            public TextureHandle HistoryShadowTexture;
            public TextureHandle ValidationTexture;
            public TextureHandle TemporalOutputTexture;
            public TextureHandle FinalShadowSignalTexture;
        }

        private class CompositeContactShadowPassData
        {
            public ComputeShader TemporalFilterCS;
            public int CompositeContactShadowKernel;
            public int Width;
            public int Height;
            public int ViewCount;
            public Vector4 ResolutionMultiplier;
            public TextureHandle InputShadowTexture;
            public TextureHandle ContactShadowTexture;
            public TextureHandle OutputShadowTexture;
        }

        private class SetGlobalShadowTexturePassData
        {
            public TextureHandle ShadowTexture;
        }

        private static class ShaderProperties
        {
            public static readonly int EnableExposureControl = Shader.PropertyToID("_EnableExposureControl");
            public static readonly int DenoiserResolutionMultiplierVals = Shader.PropertyToID("_DenoiserResolutionMultiplierVals");
        }

        public ScreenSpaceShadowTemporalPass(IllusionRendererData rendererData)
        {
            _rendererData = rendererData;
            renderPassEvent = IllusionRenderPassEvent.ScreenSpaceShadowsPass;
            profilingSampler = _temporalSampler;
            _temporalFilterCS = rendererData.RuntimeResources.temporalFilterCS;
            _validateHistoryKernel = _temporalFilterCS.FindKernel("ValidateHistory");
            _temporalAccumulationSingleKernel = _temporalFilterCS.FindKernel("TemporalAccumulationSingle");
            _temporalAccumulationColorKernel = _temporalFilterCS.FindKernel("TemporalAccumulationColor");
            _copyHistoryKernel = _temporalFilterCS.FindKernel("CopyHistory");
            _compositeContactShadowKernel = _temporalFilterCS.FindKernel("CompositeContactShadow");
            _diffuseShadowDenoiser = new DiffuseShadowDenoiser(rendererData.RuntimeResources.diffuseShadowDenoiserCS);
            ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal | ScriptableRenderPassInput.Motion);
        }

        public void Dispose()
        {
            // No owned RTHandles in this pass.
        }

        internal static bool ShouldFilter(PercentageCloserSoftShadows settings, bool offscreenCapture) =>
            offscreenCapture ? settings.shadowSpatialDenoise.value : settings.shadowTemporalAccumulation.value;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_rendererData.IsOffscreenCapture)
            {
                RecordOffscreenCapture(renderGraph, frameData);
                return;
            }

            if (!_rendererData.PCSSShadowSampling || _rendererData.ScreenSpaceShadowsRT == null || !_rendererData.ScreenSpaceShadowsRT.IsValid())
            {
                return;
            }

            var pcssParams = VolumeManager.instance.stack.GetComponent<PercentageCloserSoftShadows>();
            if (!pcssParams.shadowTemporalAccumulation.value)
            {
                return;
            }

            var resource = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            bool useColorShadow = _rendererData.AdditionalDirectionalPerObjectShadows;
            TextureHandle currentDepthTexture = GetCurrentShadowDepthTexture(frameData, resource);
            TextureHandle currentNormalTexture = resource.cameraNormalsTexture;

            TextureHandle sourceShadowTexture = renderGraph.ImportTexture(_rendererData.ScreenSpaceShadowsRT);
            TextureHandle historyShadowTexture = ImportOrAllocateShadowHistory(
                renderGraph, useColorShadow, out bool shadowHistoryReallocated);
            if (!historyShadowTexture.IsValid())
            {
                return;
            }

            var historyDepthRT = _rendererData.GetCurrentFrameRT((int)IllusionFrameHistoryType.Depth);
            bool hasHistoryDepth = historyDepthRT != null && historyDepthRT.IsValid();
            TextureHandle historyDepthTexture = hasHistoryDepth
                ? renderGraph.ImportTexture(historyDepthRT)
                : currentDepthTexture;

            var historyNormalRT = _rendererData.GetCurrentFrameRT((int)IllusionFrameHistoryType.Normal);
            bool hasHistoryNormal = historyNormalRT != null && historyNormalRT.IsValid();
            TextureHandle historyNormalTexture = hasHistoryNormal
                ? renderGraph.ImportTexture(historyNormalRT)
                : currentNormalTexture;

            Vector4 historySizeAndScale = hasHistoryDepth
                ? _rendererData.EvaluateRayTracingHistorySizeAndScale(historyDepthRT)
                : Vector4.one;

            int width = cameraData.cameraTargetDescriptor.width;
            int height = cameraData.cameraTargetDescriptor.height;
            int viewCount = IllusionRendererData.MaxViewCount;

            bool supportsAdditionalDirectional =
                UniversalRenderingUtility.GetRenderingModeActual(cameraData.renderer) == RenderingMode.ForwardPlus;
            PerObjectShadowLightData perObjectShadowLight =
                PerObjectShadowLightData.Resolve(cameraData, lightData,
                    useColorShadow, supportsAdditionalDirectional);
            float historyValidity = EvaluateHistoryValidity(lightData, in perObjectShadowLight,
                hasHistoryDepth, hasHistoryNormal, shadowHistoryReallocated);
            // Temporal capture diagnostics report whether the realtime shadow history is valid.
            ref var captureShadowState = ref _rendererData.CurrentScreenSpaceShadowTemporalState;
            captureShadowState.ActiveThisFrame = true;
            captureShadowState.HistoryValidThisFrame = historyValidity > 0.0f;
            float pixelSpreadAngleTangent = GetPixelSpreadTangent(cameraData.camera.fieldOfView, width, height);
            Vector4 resolutionMultiplier = Vector4.one;
            TextureHandle motionVectorTexture = resource.motionVectorColor;
            if (!motionVectorTexture.IsValid() || historyValidity == 0.0f)
            {
                motionVectorTexture = renderGraph.ImportTexture(_rendererData.GetBlackTextureRT());
            }

            TextureHandle validationTexture = renderGraph.CreateTexture(new TextureDesc(width, height)
            {
                colorFormat = GraphicsFormat.R8_UInt,
                enableRandomWrite = true,
                clearBuffer = true,
                clearColor = Color.black,
                name = "Shadow Temporal Validation"
            });

            TextureHandle temporalOutputTexture = renderGraph.CreateTexture(new TextureDesc(width, height)
            {
                colorFormat = useColorShadow
                    ? GraphicsFormat.R16G16B16A16_SFloat
                    : GraphicsFormat.R16G16_SFloat,
                enableRandomWrite = true,
                name = "Screen Space Shadow Temporal Output"
            });
            TextureHandle finalShadowSignalTexture = useColorShadow
                ? TextureHandle.nullHandle
                : renderGraph.CreateTexture(new TextureDesc(width, height)
                {
                    colorFormat = GraphicsFormat.R16_SFloat,
                    enableRandomWrite = true,
                    name = "Screen Space Shadow Temporal Signal"
                });

            using (var builder = renderGraph.AddComputePass<TemporalPassData>("Screen Space Shadow Temporal", out var passData, _temporalSampler))
            {
                passData.TemporalFilterCS = _temporalFilterCS;
                passData.ValidateHistoryKernel = _validateHistoryKernel;
                passData.TemporalAccumulationKernel = useColorShadow
                    ? _temporalAccumulationColorKernel
                    : _temporalAccumulationSingleKernel;
                passData.CopyHistoryKernel = _copyHistoryKernel;
                passData.Width = width;
                passData.Height = height;
                passData.ViewCount = viewCount;
                passData.Color = useColorShadow;
                passData.HistoryValidity = historyValidity;
                passData.PixelSpreadAngleTangent = pixelSpreadAngleTangent;
                passData.HistorySizeAndScale = historySizeAndScale;
                passData.ResolutionMultiplier = resolutionMultiplier;
                passData.DepthTexture = currentDepthTexture;
                passData.HistoryDepthTexture = historyDepthTexture;
                passData.NormalTexture = currentNormalTexture;
                passData.HistoryNormalTexture = historyNormalTexture;
                passData.MotionVectorTexture = motionVectorTexture;
                passData.InputShadowTexture = sourceShadowTexture;
                passData.HistoryShadowTexture = historyShadowTexture;
                passData.ValidationTexture = validationTexture;
                passData.TemporalOutputTexture = temporalOutputTexture;
                passData.FinalShadowSignalTexture = finalShadowSignalTexture;

                builder.UseTexture(passData.DepthTexture);
                builder.UseTexture(passData.HistoryDepthTexture);
                builder.UseTexture(passData.NormalTexture);
                builder.UseTexture(passData.HistoryNormalTexture);
                builder.UseTexture(passData.MotionVectorTexture);
                builder.UseTexture(passData.InputShadowTexture);
                builder.UseTexture(passData.HistoryShadowTexture, AccessFlags.ReadWrite);
                builder.UseTexture(passData.ValidationTexture, AccessFlags.Write);
                builder.UseTexture(passData.TemporalOutputTexture, AccessFlags.Write);
                if (!passData.Color)
                {
                    builder.UseTexture(passData.FinalShadowSignalTexture, AccessFlags.Write);
                }

                builder.AllowPassCulling(false);

                builder.SetRenderFunc((TemporalPassData data, ComputeGraphContext context) =>
                {
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, RayTracingShaderProperties.DepthTexture, data.DepthTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, RayTracingShaderProperties.HistoryDepthTexture, data.HistoryDepthTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, RayTracingShaderProperties.NormalBufferTexture, data.NormalTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, RayTracingShaderProperties.HistoryNormalTexture, data.HistoryNormalTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, IllusionShaderProperties._MotionVectorTexture, data.MotionVectorTexture);
                    context.cmd.SetComputeFloatParam(data.TemporalFilterCS, RayTracingShaderProperties.HistoryValidity, data.HistoryValidity);
                    context.cmd.SetComputeFloatParam(data.TemporalFilterCS, RayTracingShaderProperties.PixelSpreadAngleTangent, data.PixelSpreadAngleTangent);
                    context.cmd.SetComputeVectorParam(data.TemporalFilterCS, RayTracingShaderProperties.HistorySizeAndScale, data.HistorySizeAndScale);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.ValidateHistoryKernel, RayTracingShaderProperties.ValidationBufferRW, data.ValidationTexture);

                    int tilesX = IllusionRenderingUtils.DivRoundUp(data.Width, 8);
                    int tilesY = IllusionRenderingUtils.DivRoundUp(data.Height, 8);
                    context.cmd.DispatchCompute(data.TemporalFilterCS, data.ValidateHistoryKernel, tilesX, tilesY, data.ViewCount);

                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, RayTracingShaderProperties.DenoiseInputTexture, data.InputShadowTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, RayTracingShaderProperties.HistoryBuffer, data.HistoryShadowTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, RayTracingShaderProperties.DepthTexture, data.DepthTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, RayTracingShaderProperties.ValidationBuffer, data.ValidationTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, IllusionShaderProperties._MotionVectorTexture, data.MotionVectorTexture);
                    context.cmd.SetComputeFloatParam(data.TemporalFilterCS, RayTracingShaderProperties.HistoryValidity, data.HistoryValidity);
                    context.cmd.SetComputeIntParam(data.TemporalFilterCS, RayTracingShaderProperties.ReceiverMotionRejection, 1);
                    context.cmd.SetComputeIntParam(data.TemporalFilterCS, RayTracingShaderProperties.OccluderMotionRejection, 0);
                    context.cmd.SetComputeFloatParam(data.TemporalFilterCS, RayTracingShaderProperties.PixelSpreadAngleTangent, data.PixelSpreadAngleTangent);
                    context.cmd.SetComputeVectorParam(data.TemporalFilterCS, ShaderProperties.DenoiserResolutionMultiplierVals, data.ResolutionMultiplier);
                    context.cmd.SetComputeIntParam(data.TemporalFilterCS, ShaderProperties.EnableExposureControl, 0);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.TemporalAccumulationKernel, RayTracingShaderProperties.AccumulationOutputTextureRW, data.TemporalOutputTexture);
                    context.cmd.DispatchCompute(data.TemporalFilterCS, data.TemporalAccumulationKernel, tilesX, tilesY, data.ViewCount);

                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CopyHistoryKernel, RayTracingShaderProperties.DenoiseInputTexture, data.TemporalOutputTexture);
                    context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CopyHistoryKernel, RayTracingShaderProperties.DenoiseOutputTextureRW, data.HistoryShadowTexture);
                    context.cmd.SetComputeVectorParam(data.TemporalFilterCS, ShaderProperties.DenoiserResolutionMultiplierVals, data.ResolutionMultiplier);
                    context.cmd.DispatchCompute(data.TemporalFilterCS, data.CopyHistoryKernel, tilesX, tilesY, data.ViewCount);

                    if (!data.Color)
                    {
                        // Extract the single-channel visibility signal from the temporal moments buffer.
                        context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CopyHistoryKernel, RayTracingShaderProperties.DenoiseInputTexture, data.TemporalOutputTexture);
                        context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CopyHistoryKernel, RayTracingShaderProperties.DenoiseOutputTextureRW, data.FinalShadowSignalTexture);
                        context.cmd.SetComputeVectorParam(data.TemporalFilterCS, ShaderProperties.DenoiserResolutionMultiplierVals, data.ResolutionMultiplier);
                        context.cmd.DispatchCompute(data.TemporalFilterCS, data.CopyHistoryKernel, tilesX, tilesY, data.ViewCount);
                    }
                });
            }

            TextureHandle finalShadowTexture = useColorShadow
                ? temporalOutputTexture
                : finalShadowSignalTexture;
            RecordSpatialContactAndPublish(renderGraph, cameraData, pcssParams, finalShadowTexture, currentDepthTexture,
                currentNormalTexture, width, height, viewCount, resolutionMultiplier, useColorShadow);
        }

        private void RecordOffscreenCapture(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!frameData.Contains<ScreenSpaceShadowsPass.OffscreenFilterInput>())
                return;

            var resource = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var pcssParams = VolumeManager.instance.stack.GetComponent<PercentageCloserSoftShadows>();
            var sourceShadowTexture = frameData.Get<ScreenSpaceShadowsPass.OffscreenFilterInput>().Texture;
            RecordSpatialContactAndPublish(renderGraph, cameraData, pcssParams, sourceShadowTexture,
                GetCurrentShadowDepthTexture(frameData, resource), resource.cameraNormalsTexture,
                cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height,
                IllusionRendererData.MaxViewCount, Vector4.one, _rendererData.AdditionalDirectionalPerObjectShadows);
        }

        private void RecordSpatialContactAndPublish(RenderGraph renderGraph, UniversalCameraData cameraData,
            PercentageCloserSoftShadows pcssParams, TextureHandle finalShadowTexture, TextureHandle currentDepthTexture,
            TextureHandle currentNormalTexture, int width, int height, int viewCount, Vector4 resolutionMultiplier, bool useColorShadow)
        {
            if (pcssParams.shadowSpatialDenoise.value)
            {
                TextureHandle denoiseIntermediate = renderGraph.CreateTexture(new TextureDesc(width, height)
                {
                    colorFormat = useColorShadow
                        ? GraphicsFormat.R16G16B16A16_SFloat
                        : GraphicsFormat.R16_SFloat,
                    enableRandomWrite = true,
                    name = "Screen Space Shadow Spatial Intermediate"
                });

                TextureHandle denoiseOutput = renderGraph.CreateTexture(new TextureDesc(width, height)
                {
                    colorFormat = useColorShadow
                        ? GraphicsFormat.R16G16B16A16_SFloat
                        : GraphicsFormat.R16_SFloat,
                    enableRandomWrite = true,
                    name = "Screen Space Shadow Spatial Output"
                });

                float lightAngleRadians = pcssParams.angularDiameter.value * Mathf.Deg2Rad;
                float cameraFovRadians = cameraData.camera.fieldOfView * Mathf.Deg2Rad;
                _diffuseShadowDenoiser.DenoiseBuffer(renderGraph,
                    currentDepthTexture, currentNormalTexture,
                    finalShadowTexture, denoiseIntermediate, denoiseOutput,
                    width, height, viewCount,
                    lightAngleRadians, cameraFovRadians, pcssParams.shadowDenoiseKernelSize.value,
                    _spatialSampler, color: useColorShadow);

                finalShadowTexture = denoiseOutput;
            }

            TextureHandle contactShadowTexture = ImportContactShadowTexture(renderGraph);
            if (contactShadowTexture.IsValid())
            {
                TextureHandle contactCompositeTexture = renderGraph.CreateTexture(new TextureDesc(width, height)
                {
                    colorFormat = useColorShadow
                        ? GraphicsFormat.R16G16_SFloat
                        : GraphicsFormat.R16_SFloat,
                    enableRandomWrite = true,
                    name = "Screen Space Shadow Contact Composite"
                });

                using (var builder = renderGraph.AddComputePass<CompositeContactShadowPassData>("Screen Space Shadow Contact Composite",
                    out var passData, _contactCompositeSampler))
                {
                    passData.TemporalFilterCS = _temporalFilterCS;
                    passData.CompositeContactShadowKernel = _compositeContactShadowKernel;
                    passData.Width = width;
                    passData.Height = height;
                    passData.ViewCount = viewCount;
                    passData.ResolutionMultiplier = resolutionMultiplier;
                    passData.InputShadowTexture = finalShadowTexture;
                    passData.ContactShadowTexture = contactShadowTexture;
                    passData.OutputShadowTexture = contactCompositeTexture;

                    builder.UseTexture(passData.InputShadowTexture);
                    builder.UseTexture(passData.ContactShadowTexture);
                    builder.UseTexture(passData.OutputShadowTexture, AccessFlags.Write);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc((CompositeContactShadowPassData data, ComputeGraphContext context) =>
                    {
                        context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CompositeContactShadowKernel, RayTracingShaderProperties.DenoiseInputTexture, data.InputShadowTexture);
                        context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CompositeContactShadowKernel, IllusionShaderProperties._ContactShadowMap, data.ContactShadowTexture);
                        context.cmd.SetComputeTextureParam(data.TemporalFilterCS, data.CompositeContactShadowKernel, RayTracingShaderProperties.DenoiseOutputTextureRW, data.OutputShadowTexture);
                        context.cmd.SetComputeVectorParam(data.TemporalFilterCS, ShaderProperties.DenoiserResolutionMultiplierVals, data.ResolutionMultiplier);

                        int tilesX = IllusionRenderingUtils.DivRoundUp(data.Width, 8);
                        int tilesY = IllusionRenderingUtils.DivRoundUp(data.Height, 8);
                        context.cmd.DispatchCompute(data.TemporalFilterCS, data.CompositeContactShadowKernel, tilesX, tilesY, data.ViewCount);
                    });
                }

                finalShadowTexture = contactCompositeTexture;
            }

            using (var builder = renderGraph.AddComputePass<SetGlobalShadowTexturePassData>("Bind Screen Space Shadow Texture", out var passData))
            {
                passData.ShadowTexture = finalShadowTexture;
                builder.UseTexture(passData.ShadowTexture);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc((SetGlobalShadowTexturePassData data, ComputeGraphContext context) =>
                {
                    context.cmd.SetGlobalTexture(IllusionShaderProperties.ScreenSpaceShadowmapTexture, data.ShadowTexture);
                });
            }
        }

        private static TextureHandle GetCurrentShadowDepthTexture(ContextContainer frameData, UniversalResourceData resource)
        {
            TextureHandle currentDepthTexture = resource.cameraDepthTexture;
            if (frameData.Contains<TransparentDepthData>())
            {
                var transparentDepthData = frameData.Get<TransparentDepthData>();
                if (transparentDepthData.PreDepthTexture.IsValid())
                    currentDepthTexture = transparentDepthData.PreDepthTexture;
            }

            return currentDepthTexture;
        }

        private TextureHandle ImportContactShadowTexture(RenderGraph renderGraph)
        {
            if (!_rendererData.ContactShadowsSampling)
            {
                return TextureHandle.nullHandle;
            }

            var contactShadowParam = VolumeManager.instance.stack.GetComponent<ContactShadows>();
            var contactShadowRT = contactShadowParam.shadowDenoiser.value == ShadowDenoiser.Spatial
                ? _rendererData.ContactShadowsDenoisedRT
                : _rendererData.ContactShadowsRT;

            return contactShadowRT != null && contactShadowRT.IsValid()
                ? renderGraph.ImportTexture(contactShadowRT)
                : TextureHandle.nullHandle;
        }

        private TextureHandle ImportOrAllocateShadowHistory(
            RenderGraph renderGraph, bool useColorShadow, out bool wasAllocated)
        {
            var historyRT = _rendererData.GetCurrentFrameRT((int)IllusionFrameHistoryType.ScreenSpaceShadowHistory);
            GraphicsFormat historyFormat = useColorShadow
                ? GraphicsFormat.R16G16B16A16_SFloat
                : GraphicsFormat.R16G16_SFloat;
            wasAllocated = historyRT == null || !historyRT.IsValid() ||
                           historyRT.rt.graphicsFormat != historyFormat;
            if (wasAllocated)
            {
                _rendererData.ReleaseHistoryFrameRT((int)IllusionFrameHistoryType.ScreenSpaceShadowHistory);

                var allocator = new IllusionRendererData.CustomHistoryAllocator(
                    Vector2.one,
                    historyFormat,
                    "ScreenSpaceShadowHistory");
                historyRT = _rendererData.AllocHistoryFrameRT((int)IllusionFrameHistoryType.ScreenSpaceShadowHistory, allocator.Allocator, 1);
            }

            return historyRT != null && historyRT.IsValid() ? renderGraph.ImportTexture(historyRT) : TextureHandle.nullHandle;
        }

        private float EvaluateHistoryValidity(UniversalLightData lightData,
            in PerObjectShadowLightData perObjectShadowLight, bool hasHistoryDepth, bool hasHistoryNormal,
            bool shadowHistoryReallocated)
        {
            ref var shadowState = ref _rendererData.CurrentScreenSpaceShadowTemporalState;
            float historyValidity = 1.0f;

            int mainLightIndex = lightData.mainLightIndex;
            if (mainLightIndex < 0 || mainLightIndex >= lightData.visibleLights.Length || lightData.visibleLights[mainLightIndex].light == null)
            {
                shadowState.HasDirectionalHistoryState = false;
                return 0.0f;
            }

            Vector3 currentMainLightDirection = lightData.visibleLights[mainLightIndex].light.transform.forward;
            Light currentPerObjectLight = perObjectShadowLight.VisibleLight.light;
            EntityId currentPerObjectLightId = currentPerObjectLight ? currentPerObjectLight.GetEntityId() : EntityId.None;
            Vector3 currentPerObjectLightDirection = currentPerObjectLight
                ? currentPerObjectLight.transform.forward
                : Vector3.zero;
            bool lightDirectionChanged = !shadowState.HasDirectionalHistoryState
                                         || (currentMainLightDirection - shadowState.LastMainLightDirection).sqrMagnitude > 1e-6f;
            bool perObjectLightChanged = !shadowState.HasDirectionalHistoryState
                                         || shadowState.LastPerObjectShadowMode != perObjectShadowLight.Mode
                                         || shadowState.LastPerObjectLightId != currentPerObjectLightId
                                         || (currentPerObjectLightDirection - shadowState.LastPerObjectLightDirection)
                                         .sqrMagnitude > 1e-6f;
            bool nonConsecutiveFrame = !shadowState.HasDirectionalHistoryState
                                       || (shadowState.LastHistoryFrameCount + 1) != _rendererData.FrameCount;
            bool invalidByFrame = _rendererData.IsFirstFrame || _rendererData.ResetPostProcessingHistory || nonConsecutiveFrame;
            bool invalidByHistoryResources = !hasHistoryDepth || !hasHistoryNormal || shadowHistoryReallocated;
            bool invalidByPerObjectAtlas = _rendererData.CurrentPerObjectShadowAtlasState.AllocationChangedThisFrame;

            if (lightDirectionChanged || perObjectLightChanged || invalidByFrame || invalidByHistoryResources ||
                invalidByPerObjectAtlas)
            {
                historyValidity = 0.0f;
            }

            shadowState.LastMainLightDirection = currentMainLightDirection;
            shadowState.LastPerObjectShadowMode = perObjectShadowLight.Mode;
            shadowState.LastPerObjectLightId = currentPerObjectLightId;
            shadowState.LastPerObjectLightDirection = currentPerObjectLightDirection;
            shadowState.LastHistoryFrameCount = _rendererData.FrameCount;
            shadowState.HasDirectionalHistoryState = true;
            return historyValidity;
        }

        private static float GetPixelSpreadTangent(float fov, int width, int height)
        {
            return Mathf.Tan(fov * Mathf.Deg2Rad * 0.5f) * 2.0f / Mathf.Min(width, height);
        }
    }
}
