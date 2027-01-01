using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class GenerateMaxZMaskPass : ScriptableRenderPass
    {
        private static class ShaderIDs
        {
            public static readonly int _InputTexture = Shader.PropertyToID("_InputTexture");
            public static readonly int _OutputTexture = Shader.PropertyToID("_OutputTexture");
        }

        private readonly ComputeShader _shader;
        private readonly int _maxZKernel;
        private readonly int _finalMaskKernel;
        private readonly int _dilateKernel;
        private readonly LocalKeyword _disableTexture2DArrayKeyword;

        private class GenerateMaxZPassData
        {
            public ComputeShader cs;
            public LocalKeyword disableTexture2DArrayKeyword;
            public bool depthIsArray;
            public int maxZKernel;
            public int finalMaskKernel;
            public int dilateKernel;
            public int intermediateMaskW;
            public int intermediateMaskH;
            public int finalMaskW;
            public int finalMaskH;
            public int viewCount;
            public Vector4 zBufferParams;
            public TextureHandle depthTexture;
            public TextureHandle maxZ8xBuffer;
            public TextureHandle maxZBuffer;
            public TextureHandle dilatedMaxZBuffer;
        }

        public GenerateMaxZMaskPass(IllusionRendererData rendererData)
        {
            profilingSampler = new ProfilingSampler("Volumetric Fog MaxZ Mask");
            renderPassEvent = IllusionRenderPassEvent.VolumetricFogMaxZPass;
            _shader = rendererData.RuntimeResources.volumetricFogMaxZCS;
            if (_shader != null)
            {
                _maxZKernel = _shader.FindKernel("ComputeMaxZ");
                _finalMaskKernel = _shader.FindKernel("ComputeFinalMask");
                _dilateKernel = _shader.FindKernel("DilateMask");
                _disableTexture2DArrayKeyword = new LocalKeyword(_shader, "DISABLE_TEXTURE2D_X_ARRAY");
            }
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_shader == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogParamsValid || !fogData.volumetricFogEnabled || !resourceData.cameraDepthTexture.IsValid())
                return;

            int screenWidth = cameraData.cameraTargetDescriptor.width;
            int screenHeight = cameraData.cameraTargetDescriptor.height;

            int intermediateMaskW = CoreUtils.DivRoundUp(screenWidth, 8);
            int intermediateMaskH = CoreUtils.DivRoundUp(screenHeight, 8);
            int finalMaskW = CoreUtils.DivRoundUp(intermediateMaskW, 2);
            int finalMaskH = CoreUtils.DivRoundUp(intermediateMaskH, 2);

            bool depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;
            int slices = depthIsArray ? Mathf.Max(1, cameraData.cameraTargetDescriptor.volumeDepth) : 1;
            var texDim = depthIsArray ? TextureDimension.Tex2DArray : TextureDimension.Tex2D;

            using (var builder = renderGraph.AddComputePass<GenerateMaxZPassData>("Volumetric Fog MaxZ Mask", out var passData))
            {
                passData.cs = _shader;
                passData.disableTexture2DArrayKeyword = _disableTexture2DArrayKeyword;
                passData.depthIsArray = depthIsArray;
                passData.maxZKernel = _maxZKernel;
                passData.finalMaskKernel = _finalMaskKernel;
                passData.dilateKernel = _dilateKernel;
                passData.intermediateMaskW = intermediateMaskW;
                passData.intermediateMaskH = intermediateMaskH;
                passData.finalMaskW = finalMaskW;
                passData.finalMaskH = finalMaskH;
                passData.viewCount = slices;

                float near = cameraData.camera.nearClipPlane;
                float far = cameraData.camera.farClipPlane;
                float zc0 = SystemInfo.usesReversedZBuffer ? (far - near) / near : (near - far) / far;
                float zc1 = SystemInfo.usesReversedZBuffer ? 1.0f : far / near;
                passData.zBufferParams = new Vector4(zc0, zc1, zc0 / far, zc1 / far);

                passData.depthTexture = resourceData.cameraDepthTexture;
                builder.UseTexture(passData.depthTexture, AccessFlags.Read);

                passData.maxZ8xBuffer = renderGraph.CreateTexture(new TextureDesc(intermediateMaskW, intermediateMaskH)
                {
                    format = GraphicsFormat.R32_SFloat,
                    dimension = texDim,
                    slices = slices,
                    enableRandomWrite = true,
                    name = "MaxZ 8x"
                });
                builder.UseTexture(passData.maxZ8xBuffer, AccessFlags.ReadWrite);

                passData.maxZBuffer = renderGraph.CreateTexture(new TextureDesc(finalMaskW, finalMaskH)
                {
                    format = GraphicsFormat.R32_SFloat,
                    dimension = texDim,
                    slices = slices,
                    enableRandomWrite = true,
                    name = "MaxZ 16x"
                });
                builder.UseTexture(passData.maxZBuffer, AccessFlags.ReadWrite);

                passData.dilatedMaxZBuffer = renderGraph.CreateTexture(new TextureDesc(finalMaskW, finalMaskH)
                {
                    format = GraphicsFormat.R32_SFloat,
                    dimension = texDim,
                    slices = slices,
                    enableRandomWrite = true,
                    name = "Dilated MaxZ"
                });
                builder.UseTexture(passData.dilatedMaxZBuffer, AccessFlags.ReadWrite);

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (GenerateMaxZPassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    cmd.SetKeyword(cs, data.disableTexture2DArrayKeyword, !data.depthIsArray);
                    cmd.SetComputeVectorParam(cs, SharedIDs._ZBufferParams, data.zBufferParams);

                    cmd.SetComputeTextureParam(cs, data.maxZKernel, SharedIDs._CameraDepthTexture, data.depthTexture);
                    cmd.SetComputeTextureParam(cs, data.maxZKernel, ShaderIDs._OutputTexture, data.maxZ8xBuffer);
                    cmd.DispatchCompute(cs, data.maxZKernel, data.intermediateMaskW, data.intermediateMaskH, data.viewCount);

                    cmd.SetComputeTextureParam(cs, data.finalMaskKernel, ShaderIDs._InputTexture, data.maxZ8xBuffer);
                    cmd.SetComputeTextureParam(cs, data.finalMaskKernel, ShaderIDs._OutputTexture, data.maxZBuffer);
                    int dispatchX = CoreUtils.DivRoundUp(data.finalMaskW, 8);
                    int dispatchY = CoreUtils.DivRoundUp(data.finalMaskH, 8);
                    cmd.DispatchCompute(cs, data.finalMaskKernel, dispatchX, dispatchY, data.viewCount);

                    cmd.SetComputeTextureParam(cs, data.dilateKernel, ShaderIDs._InputTexture, data.maxZBuffer);
                    cmd.SetComputeTextureParam(cs, data.dilateKernel, ShaderIDs._OutputTexture, data.dilatedMaxZBuffer);
                    cmd.DispatchCompute(cs, data.dilateKernel, dispatchX, dispatchY, data.viewCount);
                });

                fogData.maxZMaskTexture = passData.dilatedMaxZBuffer;
            }
        }
    }
}
