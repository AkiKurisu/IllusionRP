using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class VolumetricFilteringPass : ScriptableRenderPass
    {
        private static class ShaderIDs
        {
            public static readonly int inputTex3D = Shader.PropertyToID("inputTex3D");
            public static readonly int outputTex3D = Shader.PropertyToID("outputTex3D");
        }

        private readonly ComputeShader _shader;
        private readonly int _kernel;

        private class PassData
        {
            public ComputeShader cs;
            public int kernel;
            public int vbufferW;
            public int vbufferH;
            public int sliceCount;
            public Vector4 vbufferViewportSize;
            public TextureHandle inputTex3D;
            public TextureHandle outputTex3D;
        }

        public VolumetricFilteringPass(IllusionRendererData rendererData)
        {
            profilingSampler = new ProfilingSampler("Volumetric Fog Filtering");
            renderPassEvent = IllusionRenderPassEvent.VolumetricFogFilteringPass;
            _shader = rendererData.RuntimeResources.volumetricFogFilteringCS;
            if (_shader != null)
                _kernel = _shader.FindKernel("FilterVolumetricLighting");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_shader == null)
                return;

            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (!fogData.fogParamsValid || !fogData.enableGaussian || !fogData.vbuffer.IsValid())
                return;

            ref readonly var vBufferParams = ref fogData.vBufferParams;

            using (var builder = renderGraph.AddComputePass<PassData>("Volumetric Fog Filtering", out var passData))
            {
                passData.cs = _shader;
                passData.kernel = _kernel;
                passData.vbufferW = vBufferParams.vbufferW;
                passData.vbufferH = vBufferParams.vbufferH;
                passData.sliceCount = vBufferParams.sliceCount;
                passData.vbufferViewportSize = vBufferParams.viewportSize;
                passData.inputTex3D = fogData.vbuffer;

                builder.UseTexture(passData.inputTex3D, AccessFlags.Read);
                passData.outputTex3D = renderGraph.CreateTexture(new TextureDesc(vBufferParams.vbufferW, vBufferParams.vbufferH)
                {
                    format = GraphicsFormat.R16G16B16A16_SFloat,
                    dimension = TextureDimension.Tex3D,
                    slices = vBufferParams.sliceCount,
                    enableRandomWrite = true,
                    name = "VBuffer Lighting Filtered"
                });
                builder.UseTexture(passData.outputTex3D, AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(passData.outputTex3D, SharedIDs._VBuffer);

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (PassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    cmd.SetComputeVectorParam(cs, SharedIDs._VBufferSize, data.vbufferViewportSize);
                    cmd.SetComputeIntParam(cs, SharedIDs._VBufferSliceCount, data.sliceCount);

                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs.inputTex3D, data.inputTex3D);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs.outputTex3D, data.outputTex3D);

                    int dispatchX = CoreUtils.DivRoundUp(data.vbufferW, 8);
                    int dispatchY = CoreUtils.DivRoundUp(data.vbufferH, 8);
                    cmd.DispatchCompute(cs, kernel, dispatchX, dispatchY, data.sliceCount);
                });

                fogData.vbuffer = passData.outputTex3D;
            }
        }
    }
}
