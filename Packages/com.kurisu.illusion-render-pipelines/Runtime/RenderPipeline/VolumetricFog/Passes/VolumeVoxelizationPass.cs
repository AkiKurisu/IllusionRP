using System;
using Illusion.Rendering.PostProcessing;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class VolumeVoxelizationPass : ScriptableRenderPass, IDisposable
    {
        private static class ShaderIDs
        {
            public static readonly int _VolumetricFogDensity = Shader.PropertyToID("_VolumetricFogDensity");
            public static readonly int _VolumetricFogScattering = Shader.PropertyToID("_VolumetricFogScattering");
            public static readonly int _VolumetricFogDensityMode = Shader.PropertyToID("_VolumetricFogDensityMode");
            public static readonly int _VolumetricFogBaseHeight = Shader.PropertyToID("_VolumetricFogBaseHeight");
            public static readonly int _VolumetricFogExponents = Shader.PropertyToID("_VolumetricFogExponents");
            public static readonly int _VolumetricFogDensityTexture = Shader.PropertyToID("_VolumetricFogDensityTexture");
            public static readonly int _VolumetricFogDensityTextureTiling = Shader.PropertyToID("_VolumetricFogDensityTextureTiling");
        }

        private readonly ComputeShader _shader;
        private readonly int _kernel;
        private RTHandle _densityTextureRTHandle;
        private Texture _densityTextureSrc;

        private class PassData
        {
            public ComputeShader cs;
            public int kernel;
            public int vbufferW;
            public int vbufferH;
            public int sliceCount;
            public Vector4 vbufferViewportSize;
            public Matrix4x4 coordToViewDirWS;
            public Vector4 decodingParams;
            public Vector4 cameraPositionWS;
            public float cameraNearPlane;
            public Vector4 volumetricFogScattering;
            public float volumetricFogDensity;
            public VolumetricFogDensityMode densityMode;
            public float baseHeight;
            public Vector2 exponents;
            public TextureHandle densityTexture;
            public float densityTextureTiling;
            public TextureHandle vbufferDensity;
        }

        public VolumeVoxelizationPass(IllusionRendererData rendererData)
        {
            profilingSampler = new ProfilingSampler("Volumetric Fog Voxelization");
            renderPassEvent = IllusionRenderPassEvent.VolumetricFogVoxelizationPass;
            _shader = rendererData.RuntimeResources.volumetricFogVoxelizationCS;
            if (_shader != null)
                _kernel = _shader.FindKernel("VolumeVoxelization");
        }

        public void Dispose()
        {
            _densityTextureRTHandle?.Release();
            _densityTextureRTHandle = null;
            _densityTextureSrc = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_shader == null)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogParamsValid || !fogData.volumetricFogEnabled)
                return;

            ref readonly var vBufferParams = ref fogData.vBufferParams;

            using (var builder = renderGraph.AddComputePass<PassData>("Volumetric Fog Voxelization", out var passData))
            {
                passData.cs = _shader;
                passData.kernel = _kernel;
                passData.vbufferW = vBufferParams.vbufferW;
                passData.vbufferH = vBufferParams.vbufferH;
                passData.sliceCount = vBufferParams.sliceCount;
                passData.vbufferViewportSize = vBufferParams.viewportSize;
                passData.coordToViewDirWS = vBufferParams.coordToViewDirWS;
                passData.decodingParams = vBufferParams.decodingParams;
                passData.cameraPositionWS = cameraData.camera.transform.position;
                passData.cameraNearPlane = cameraData.camera.nearClipPlane;
                passData.volumetricFogScattering = fogData.globalScattering;
                passData.volumetricFogDensity = fogData.volumetricFogDensity;
                passData.densityMode = fogData.volumetricFogDensityMode;
                if (passData.densityMode == VolumetricFogDensityMode.Texture && fogData.volumetricFogDensityTexture == null)
                    passData.densityMode = VolumetricFogDensityMode.Height;
                passData.baseHeight = fogData.volumetricFogBaseHeight;
                passData.exponents = fogData.volumetricFogExponents;
                Texture densitySrc = (passData.densityMode == VolumetricFogDensityMode.Texture && fogData.volumetricFogDensityTexture != null)
                    ? fogData.volumetricFogDensityTexture
                    : CoreUtils.blackVolumeTexture;
                // CoreUtils.blackVolumeTexture lacks HideAndDontSave and is destroyed on scene unload.
                if (_densityTextureRTHandle == null || _densityTextureRTHandle.externalTexture == null || _densityTextureSrc != densitySrc)
                {
                    _densityTextureRTHandle?.Release();
                    _densityTextureRTHandle = RTHandles.Alloc(densitySrc);
                    _densityTextureSrc = densitySrc;
                }
                passData.densityTexture = renderGraph.ImportTexture(_densityTextureRTHandle);
                passData.densityTextureTiling = fogData.volumetricFogDensityTextureTiling;
                builder.UseTexture(passData.densityTexture, AccessFlags.Read);

                passData.vbufferDensity = renderGraph.CreateTexture(new TextureDesc(vBufferParams.vbufferW, vBufferParams.vbufferH)
                {
                    format = GraphicsFormat.R16G16B16A16_SFloat,
                    dimension = TextureDimension.Tex3D,
                    slices = vBufferParams.sliceCount,
                    enableRandomWrite = true,
                    name = "VBuffer Density"
                });
                builder.UseTexture(passData.vbufferDensity, AccessFlags.Write);

                builder.SetRenderFunc(static (PassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    cmd.SetComputeMatrixParam(cs, SharedIDs._VBufferCoordToViewDirWS, data.coordToViewDirWS);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._VBufferSize, data.vbufferViewportSize);
                    cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);
                    cmd.SetComputeFloatParam(cs, SharedIDs._CameraNearPlane, data.cameraNearPlane);
                    cmd.SetComputeIntParam(cs, SharedIDs._VBufferSliceCount, data.sliceCount);
                    cmd.SetComputeFloatParam(cs, SharedIDs._VBufferRcpSliceCount, 1.0f / data.sliceCount);

                    cmd.SetComputeVectorParam(cs, ShaderIDs._VolumetricFogScattering, data.volumetricFogScattering);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricFogDensity, data.volumetricFogDensity);
                    cmd.SetComputeIntParam(cs, ShaderIDs._VolumetricFogDensityMode, (int)data.densityMode);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricFogBaseHeight, data.baseHeight);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._VolumetricFogExponents, data.exponents);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricFogDensityTextureTiling, data.densityTextureTiling);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._VolumetricFogDensityTexture, data.densityTexture);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._VBufferDensity, data.vbufferDensity);

                    int dispatchX = CoreUtils.DivRoundUp(data.vbufferW, 8);
                    int dispatchY = CoreUtils.DivRoundUp(data.vbufferH, 8);
                    cmd.DispatchCompute(cs, kernel, dispatchX, dispatchY, 1);
                });

                fogData.vbufferDensity = passData.vbufferDensity;
            }
        }
    }
}
