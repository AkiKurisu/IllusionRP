using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace Illusion.Rendering.Shadows
{
    /// <summary>
    /// Diffuse shadow denoiser for contact shadows using bilateral filtering.
    /// Supports both legacy CommandBuffer and RenderGraph paths.
    /// </summary>
    public class DiffuseShadowDenoiser
    {
        // The compute shader required by this component
        private readonly ComputeShader _shadowDenoiser;

        // Kernels that we are using
        private readonly int _bilateralFilterHSingleDirectionalKernel;
        
        private readonly int _bilateralFilterVSingleDirectionalKernel;

        private readonly int _bilateralFilterHColorDirectionalKernel;

        private readonly int _bilateralFilterVColorDirectionalKernel;

        public DiffuseShadowDenoiser(ComputeShader shadowDenoiserCS)
            : this(shadowDenoiserCS, contactShadows: false)
        {
        }

        internal DiffuseShadowDenoiser(ComputeShader shadowDenoiserCS, bool contactShadows)
        {
            _shadowDenoiser = shadowDenoiserCS;

            _bilateralFilterHSingleDirectionalKernel = _shadowDenoiser.FindKernel(contactShadows
                ? "BilateralFilterHContact" : "BilateralFilterHSingleDirectional");
            _bilateralFilterVSingleDirectionalKernel = _shadowDenoiser.FindKernel(contactShadows
                ? "BilateralFilterVContact" : "BilateralFilterVSingleDirectional");
            _bilateralFilterHColorDirectionalKernel = _shadowDenoiser.FindKernel("BilateralFilterHColorDirectional");
            _bilateralFilterVColorDirectionalKernel = _shadowDenoiser.FindKernel("BilateralFilterVColorDirectional");
        }

        /// <summary>
        /// Legacy path: Denoise buffer using CommandBuffer and RTHandles
        /// </summary>
        public void DenoiseBuffer(CommandBuffer cmd, 
            RTHandle depthBuffer, RTHandle normalBuffer,
            RTHandle noisyBuffer, RTHandle intermediateBuffer, RTHandle outputBuffer,
            int texWidth, int texHeight, int viewCount,
            float lightAngle, float cameraFov, int kernelSize,
            ProfilingSampler profilingSampler)
        {
            using (new ProfilingScope(cmd, profilingSampler))
            {
                // TODO: Add distance based denoise support
                const int denoiserTileSize = 64;
                int pass1TilesY = IllusionRenderingUtils.DivRoundUp(texHeight, denoiserTileSize);
                int pass2TilesX = IllusionRenderingUtils.DivRoundUp(texWidth, denoiserTileSize);

                cmd.SetComputeFloatParam(_shadowDenoiser, RayTracing.RayTracingShaderProperties.RaytracingLightAngle, lightAngle);
                cmd.SetComputeIntParam(_shadowDenoiser, RayTracing.RayTracingShaderProperties.DenoiserFilterRadius, kernelSize);
                cmd.SetComputeFloatParam(_shadowDenoiser, RayTracing.RayTracingShaderProperties.CameraFOV, cameraFov);

                // First pass filters along Y ([numthreads(1, 64, 1)]).
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterHSingleDirectionalKernel, 
                    RayTracing.RayTracingShaderProperties.DepthTexture, depthBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterHSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.NormalBufferTexture, normalBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterHSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.DenoiseInputTexture, noisyBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterHSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.DenoiseOutputTextureRW, intermediateBuffer);
                cmd.DispatchCompute(_shadowDenoiser, _bilateralFilterHSingleDirectionalKernel, texWidth, pass1TilesY, viewCount);

                // Second pass (FINAL_PASS) filters along X ([numthreads(64, 1, 1)]).
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterVSingleDirectionalKernel, 
                    RayTracing.RayTracingShaderProperties.DepthTexture, depthBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterVSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.NormalBufferTexture, normalBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterVSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.DenoiseInputTexture, intermediateBuffer);
                cmd.SetComputeTextureParam(_shadowDenoiser, _bilateralFilterVSingleDirectionalKernel,
                    RayTracing.RayTracingShaderProperties.DenoiseOutputTextureRW, outputBuffer);
                cmd.DispatchCompute(_shadowDenoiser, _bilateralFilterVSingleDirectionalKernel, pass2TilesX, texHeight, viewCount);
            }
        }

        private class DenoisePassData
        {
            // Camera parameters
            public int TexWidth;
            public int TexHeight;
            public int ViewCount;

            // Evaluation parameters
            public float LightAngle;
            public float CameraFov;
            public int KernelSize;

            // Kernels
            public int BilateralHKernel;
            public int BilateralVKernel;

            // Other parameters
            public ComputeShader DiffuseShadowDenoiserCs;

            public TextureHandle DepthStencilBuffer;
            public TextureHandle NormalBuffer;
            public TextureHandle NoisyBuffer;
            public TextureHandle IntermediateBuffer;
            public TextureHandle OutputBuffer;
        }

        /// <summary>
        /// RenderGraph path: Denoise buffer using RenderGraph and TextureHandles
        /// </summary>
        public void DenoiseBuffer(RenderGraph renderGraph,
            TextureHandle depthBuffer, TextureHandle normalBuffer,
            TextureHandle noisyBuffer, TextureHandle intermediateBuffer, TextureHandle outputBuffer,
            int texWidth, int texHeight, int viewCount,
            float lightAngle, float cameraFov, int kernelSize,
            ProfilingSampler profilingSampler, bool color = false)
        {
            using (var builder = renderGraph.AddComputePass<DenoisePassData>("Diffuse Shadow Denoise", out var passData, profilingSampler))
            {
                // Set the camera parameters
                passData.TexWidth = texWidth;
                passData.TexHeight = texHeight;
                passData.ViewCount = viewCount;

                // Evaluation parameters
                passData.CameraFov = cameraFov;
                passData.LightAngle = lightAngle;
                passData.KernelSize = kernelSize;

                // Kernels
                passData.BilateralHKernel = color
                    ? _bilateralFilterHColorDirectionalKernel
                    : _bilateralFilterHSingleDirectionalKernel;
                passData.BilateralVKernel = color
                    ? _bilateralFilterVColorDirectionalKernel
                    : _bilateralFilterVSingleDirectionalKernel;

                // Other parameters
                passData.DiffuseShadowDenoiserCs = _shadowDenoiser;

                // Input buffers
                builder.UseTexture(depthBuffer);
                passData.DepthStencilBuffer = depthBuffer;
                builder.UseTexture(normalBuffer);
                passData.NormalBuffer = normalBuffer;
                builder.UseTexture(noisyBuffer);
                passData.NoisyBuffer = noisyBuffer;

                // Temporary buffer
                // TODO: Transient has bug in Unity 2023
                // passData.IntermediateBuffer = builder.CreateTransientTexture(new TextureDesc(texWidth, texHeight, false, false)
                // { 
                //     colorFormat = GraphicsFormat.R16G16B16A16_SFloat, 
                //     enableRandomWrite = true, 
                //     name = "Intermediate buffer" 
                // });
                builder.UseTexture(intermediateBuffer, AccessFlags.ReadWrite);
                passData.IntermediateBuffer = intermediateBuffer;

                // Output buffer - write to the provided output texture
                builder.UseTexture(outputBuffer, AccessFlags.Write);
                passData.OutputBuffer = outputBuffer;

                builder.AllowPassCulling(false);

                builder.SetRenderFunc(static (DenoisePassData data, ComputeGraphContext context) =>
                {
                    const int denoiserTileSize = 64;
                    int pass1TilesY = IllusionRenderingUtils.DivRoundUp(data.TexHeight, denoiserTileSize);
                    int pass2TilesX = IllusionRenderingUtils.DivRoundUp(data.TexWidth, denoiserTileSize);

                    context.cmd.SetComputeFloatParam(data.DiffuseShadowDenoiserCs, RayTracing.RayTracingShaderProperties.RaytracingLightAngle, data.LightAngle);
                    context.cmd.SetComputeIntParam(data.DiffuseShadowDenoiserCs, RayTracing.RayTracingShaderProperties.DenoiserFilterRadius, data.KernelSize);
                    context.cmd.SetComputeFloatParam(data.DiffuseShadowDenoiserCs, RayTracing.RayTracingShaderProperties.CameraFOV, data.CameraFov);

                    // First pass filters along Y ([numthreads(1, 64, 1)]).
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralHKernel, 
                        RayTracing.RayTracingShaderProperties.DepthTexture, data.DepthStencilBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralHKernel, 
                        RayTracing.RayTracingShaderProperties.NormalBufferTexture, data.NormalBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralHKernel, 
                        RayTracing.RayTracingShaderProperties.DenoiseInputTexture, data.NoisyBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralHKernel, 
                        RayTracing.RayTracingShaderProperties.DenoiseOutputTextureRW, data.IntermediateBuffer);
                    context.cmd.DispatchCompute(data.DiffuseShadowDenoiserCs, data.BilateralHKernel, data.TexWidth, pass1TilesY, data.ViewCount);

                    // Second pass (FINAL_PASS) filters along X ([numthreads(64, 1, 1)]).
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralVKernel, 
                        RayTracing.RayTracingShaderProperties.DepthTexture, data.DepthStencilBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralVKernel, 
                        RayTracing.RayTracingShaderProperties.NormalBufferTexture, data.NormalBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralVKernel, 
                        RayTracing.RayTracingShaderProperties.DenoiseInputTexture, data.IntermediateBuffer);
                    context.cmd.SetComputeTextureParam(data.DiffuseShadowDenoiserCs, data.BilateralVKernel, 
                        RayTracing.RayTracingShaderProperties.DenoiseOutputTextureRW, data.OutputBuffer);
                    context.cmd.DispatchCompute(data.DiffuseShadowDenoiserCs, data.BilateralVKernel, pass2TilesX, data.TexHeight, data.ViewCount);
                });
            }
        }
    }
}

