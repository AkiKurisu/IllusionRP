using System;
using UnityEngine;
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

        private readonly FilteringSettings _filteringSettings;
        private readonly RenderStateBlock _renderStateBlock;

        public TransparentMotionVectorsPass()
        {
            profilingSampler = new ProfilingSampler(PassName);
            renderPassEvent = IllusionRenderPassEvent.TransparentMotionVectorsPass;
            _filteringSettings = new FilteringSettings(
                new RenderQueueRange((int)RenderQueue.GeometryLast + 1, (int)RenderQueue.Overlay - 1));
            _renderStateBlock = new RenderStateBlock(RenderStateMask.Depth)
            {
                depthState = new DepthState(true, CompareFunction.LessEqual)
            };
        }

        public void Dispose()
        {
        }

        private class PassData
        {
            internal RendererListHandle RendererList;
#if ENABLE_VR && ENABLE_XR_MODULE
            internal XRPass Xr;
#endif
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resource = frameData.Get<UniversalResourceData>();
            if (!resource.motionVectorColor.IsValid() || !resource.motionVectorDepth.IsValid())
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var renderingData = frameData.Get<UniversalRenderingData>();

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

                RenderingUtils.CreateRendererListWithRenderStateBlock(
                    renderGraph,
                    ref renderingData.cullResults,
                    drawingSettings,
                    _filteringSettings,
                    _renderStateBlock,
                    ref passData.RendererList);
                builder.UseRendererList(passData.RendererList);

                builder.SetGlobalTextureAfterPass(resource.motionVectorColor, IllusionShaderProperties._MotionVectorTexture);
                builder.SetGlobalTextureAfterPass(resource.motionVectorDepth, MotionVectorDepthTextureId);

                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                {
#if ENABLE_VR && ENABLE_XR_MODULE
                    bool foveatedRendering = data.Xr.supportsFoveatedRendering;
                    if (foveatedRendering)
                        context.cmd.SetFoveatedRenderingMode(FoveatedRenderingMode.Enabled);
#endif
                    context.cmd.DrawRendererList(data.RendererList);
#if ENABLE_VR && ENABLE_XR_MODULE
                    if (foveatedRendering)
                        context.cmd.SetFoveatedRenderingMode(FoveatedRenderingMode.Disabled);
#endif
                });
            }
        }
    }
}
