using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    public class TransparentMotionVectorsPass : ScriptableRenderPass, IDisposable
    {
        private const string PassName = "Transparent Motion Vectors";
        private static readonly ShaderTagId MotionVectorsTagId = new("MotionVectors");
        private static readonly int MotionVectorDepthTextureId = Shader.PropertyToID("_MotionVectorDepthTexture");
        private static readonly int MotionModeId = Shader.PropertyToID("_IllusionTransparentMotionMode");
        private static readonly RenderQueueRange TransparentQueueRange =
            new((int)RenderQueue.GeometryLast + 1, (int)RenderQueue.Overlay - 1);

        private readonly RenderStateBlock _renderStateBlock;
        private bool _drawOitMotionVectors;
        private LayerMask _oitLayerMask;

        public TransparentMotionVectorsPass()
        {
            profilingSampler = new ProfilingSampler(PassName);
            renderPassEvent = IllusionRenderPassEvent.TransparentMotionVectorsPass;
            _renderStateBlock = new RenderStateBlock(RenderStateMask.Depth)
            {
                depthState = new DepthState(true, CompareFunction.LessEqual)
            };
        }

        public void Setup(bool drawOitMotionVectors, LayerMask oitLayerMask)
        {
            _drawOitMotionVectors = drawOitMotionVectors;
            _oitLayerMask = oitLayerMask;
        }

        public void Dispose()
        {
        }

        private class PassData
        {
            internal bool HasConvOnly;
            internal bool HasConvAndOit;
            internal bool HasOitOnly;
            internal RendererListHandle ConvOnlyList;
            internal RendererListHandle ConvAndOitList;
            internal RendererListHandle OitOnlyList;
#if ENABLE_VR && ENABLE_XR_MODULE
            internal XRPass Xr;
#endif
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resource = frameData.Get<UniversalResourceData>();
            if (!renderGraph.IsGlobalTextureRegistered(MotionVectorDepthTextureId) ||
                !resource.motionVectorColor.IsValid() || !resource.motionVectorDepth.IsValid())
                return;

            var renderingData = frameData.Get<UniversalRenderingData>();
            int convMask = renderingData.transparentLayerMask.value;
            int oitMask = _drawOitMotionVectors ? _oitLayerMask.value : 0;

            int convOnlyMask = convMask & ~oitMask;
            int convAndOitMask = convMask & oitMask;
            int oitOnlyMask = oitMask & ~convMask;
            if (convOnlyMask == 0 && convAndOitMask == 0 && oitOnlyMask == 0)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();

            using (var builder = renderGraph.AddRasterRenderPass<PassData>(PassName, out var passData, profilingSampler))
            {
                builder.AllowGlobalStateModification(true);
#if ENABLE_VR && ENABLE_XR_MODULE
                passData.Xr = cameraData.xr;
                if (cameraData.xr.enabled)
                {
                    builder.EnableFoveatedRasterization(
                        cameraData.xr.supportsFoveatedRendering && cameraData.xrUniversal.canFoveateIntermediatePasses);
                    if (!cameraData.xr.isQuadViewInnerPass)
                        builder.SetExtendedFeatureFlags(ExtendedFeatureFlags.MultiviewRenderRegionsCompatible);
                }
#endif

                if (resource.cameraDepthTexture.IsValid())
                    builder.UseTexture(resource.cameraDepthTexture, AccessFlags.Read);

                builder.SetRenderAttachment(resource.motionVectorColor, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(resource.motionVectorDepth, AccessFlags.ReadWrite);

                var sortingSettings = new SortingSettings(cameraData.camera)
                {
                    criteria = SortingCriteria.CommonOpaque
                };
                var drawingSettings = new DrawingSettings(MotionVectorsTagId, sortingSettings)
                {
                    perObjectData = PerObjectData.MotionVectors,
                    enableInstancing = true,
                    lodCrossFadeStencilMask = 0
                };

                passData.HasConvOnly = convOnlyMask != 0;
                if (passData.HasConvOnly)
                {
                    var filter = new FilteringSettings(TransparentQueueRange, convOnlyMask);
                    RenderingUtils.CreateRendererListWithRenderStateBlock(
                        renderGraph, ref renderingData.cullResults, drawingSettings, filter, _renderStateBlock, ref passData.ConvOnlyList);
                    builder.UseRendererList(passData.ConvOnlyList);
                }

                passData.HasConvAndOit = convAndOitMask != 0;
                if (passData.HasConvAndOit)
                {
                    var filter = new FilteringSettings(TransparentQueueRange, convAndOitMask);
                    RenderingUtils.CreateRendererListWithRenderStateBlock(
                        renderGraph, ref renderingData.cullResults, drawingSettings, filter, _renderStateBlock, ref passData.ConvAndOitList);
                    builder.UseRendererList(passData.ConvAndOitList);
                }

                passData.HasOitOnly = oitOnlyMask != 0;
                if (passData.HasOitOnly)
                {
                    var filter = new FilteringSettings(TransparentQueueRange, oitOnlyMask);
                    RenderingUtils.CreateRendererListWithRenderStateBlock(
                        renderGraph, ref renderingData.cullResults, drawingSettings, filter, _renderStateBlock, ref passData.OitOnlyList);
                    builder.UseRendererList(passData.OitOnlyList);
                }

                builder.SetGlobalTextureAfterPass(resource.motionVectorColor, IllusionShaderProperties._MotionVectorTexture);
                builder.SetGlobalTextureAfterPass(resource.motionVectorDepth, MotionVectorDepthTextureId);

                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                {
#if ENABLE_VR && ENABLE_XR_MODULE
                    bool foveatedRendering = data.Xr.supportsFoveatedRendering;
                    if (foveatedRendering)
                        context.cmd.SetFoveatedRenderingMode(FoveatedRenderingMode.Enabled);
#endif
                    if (data.HasConvOnly)
                    {
                        context.cmd.SetGlobalFloat(MotionModeId, 0f);
                        context.cmd.DrawRendererList(data.ConvOnlyList);
                    }
                    if (data.HasConvAndOit)
                    {
                        context.cmd.SetGlobalFloat(MotionModeId, 1f);
                        context.cmd.DrawRendererList(data.ConvAndOitList);
                    }
                    if (data.HasOitOnly)
                    {
                        context.cmd.SetGlobalFloat(MotionModeId, 2f);
                        context.cmd.DrawRendererList(data.OitOnlyList);
                    }
                    context.cmd.SetGlobalFloat(MotionModeId, 0f);
#if ENABLE_VR && ENABLE_XR_MODULE
                    if (foveatedRendering)
                        context.cmd.SetFoveatedRenderingMode(FoveatedRenderingMode.Disabled);
#endif
                });
            }
        }
    }
}
