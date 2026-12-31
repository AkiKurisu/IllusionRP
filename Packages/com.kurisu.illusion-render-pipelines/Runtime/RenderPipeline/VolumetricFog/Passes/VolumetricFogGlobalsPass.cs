using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Illusion.Rendering.PostProcessing;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;
using VolumetricFogVolume = Illusion.Rendering.PostProcessing.VolumetricFog;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class VolumetricFogGlobalsPass : ScriptableRenderPass
    {
        private static class ShaderIDs
        {
            public static readonly int _MainLightFogDensity = Shader.PropertyToID("_MainLightFogDensity");
            public static readonly int _MainLightFogBaseHeight = Shader.PropertyToID("_MainLightFogBaseHeight");
            public static readonly int _MainLightFogExponents = Shader.PropertyToID("_MainLightFogExponents");
            public static readonly int _VBufferLastSliceDist = Shader.PropertyToID("_VBufferLastSliceDist");
            public static readonly int _VolumetricFilteringEnabled = Shader.PropertyToID("_VolumetricFilteringEnabled");
            public static readonly int _AnalyticFogColor = Shader.PropertyToID("_AnalyticFogColor");
            public static readonly int _MaxFogDistance = Shader.PropertyToID("_MaxFogDistance");
            public static readonly int _AnalyticFogEnabled = Shader.PropertyToID("_AnalyticFogEnabled");
            public static readonly int _AnalyticFogExtinction = Shader.PropertyToID("_AnalyticFogExtinction");
            public static readonly int _AnalyticFogHeightMode = Shader.PropertyToID("_AnalyticFogHeightMode");
            public static readonly int _AnalyticFogBaseHeight = Shader.PropertyToID("_AnalyticFogBaseHeight");
            public static readonly int _AnalyticFogExponents = Shader.PropertyToID("_AnalyticFogExponents");
        }

        private static readonly ProfilingSampler s_ProfilingSampler = new("Volumetric Fog Globals");
        private static readonly GlobalKeyword s_VolumetricFogKeyword = GlobalKeyword.Create(IllusionShaderKeywords._ILLUSION_VOLUMETRIC_FOG);

        // 1 / ln(1000): height fog decays to 0.1% of its base density at maximumHeight.
        private const float HeightScaleFactor = 0.144765f;

        private readonly IllusionRendererData _rendererData;

        private class PassData
        {
            public float density;
            public float baseHeight;
            public Vector4 exponents;

            public Vector4 encodingParams;
            public Vector4 decodingParams;
            public Vector4 viewportSize;
            public float rcpSliceCount;
            public float lastSliceDist;
            public bool volumetricFilteringEnabled;

            public Vector4 analyticFogColor;
            public float maxFogDistance;
            public bool analyticFogEnabled;
            public float analyticFogExtinction;
            public bool analyticFogHeightMode;
            public float analyticFogBaseHeight;
            public Vector4 analyticFogExponents;
        }

        public VolumetricFogGlobalsPass(IllusionRendererData rendererData)
        {
            _rendererData = rendererData;
            profilingSampler = s_ProfilingSampler;
            renderPassEvent = IllusionRenderPassEvent.VolumetricFogGlobalsPass;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            var fog = VolumeManager.instance.stack.GetComponent<VolumetricFogVolume>();

            float mainLightFogDensity = 0.0f;
            float mainLightFogBaseHeight = 0.0f;
            Vector4 mainLightFogExponents = new(1.0f, 1.0f, 0.0f, 0.0f);

            if (fog != null && fog.IsActive() && !cameraData.camera.orthographic)
            {
                float worldScale = Mathf.Max(0.001f, _rendererData.WorldScale);
                float scaledDistance = Mathf.Max(0.1f, _rendererData.ScaleWorldDistance(fog.distance.value));
                float scaledBaseHeight = _rendererData.ScaleWorldDistance(fog.baseHeight.value);
                float scaledMaxHeight = _rendererData.ScaleWorldDistance(fog.maximumHeight.value);

                float extinction = fog.density.value / worldScale;
                float layerDepth = Mathf.Max(0.01f, scaledMaxHeight - scaledBaseHeight);
                float H = layerDepth * HeightScaleFactor;
                Vector2 volumetricExponents = new(1.0f / H, H);

                VolumetricFogDensityMode densityMode = fog.densityMode.value;
                if (densityMode != VolumetricFogDensityMode.Constant)
                {
                    mainLightFogDensity = extinction;
                    mainLightFogBaseHeight = scaledBaseHeight;
                    mainLightFogExponents = new Vector4(volumetricExponents.x, volumetricExponents.y, 0.0f, 0.0f);
                }

                Color albedo = fog.albedo.value;
                bool enableAnalytic = fog.enableAnalyticFallback.value;
                Color analyticColor = fog.analyticFogColor.value;
                VolumetricFogDenoisingMode denoising = fog.denoisingMode.value;

                fogData.fogParamsValid = true;
                fogData.volumetricFogEnabled = true;
                fogData.analyticFogEnabled = enableAnalytic;
                fogData.volumetricFogDensity = extinction;
                fogData.globalScattering = new Vector4(albedo.r * extinction, albedo.g * extinction, albedo.b * extinction, 0.0f);
                fogData.analyticFogColor = enableAnalytic
                    ? new Vector4(analyticColor.r, analyticColor.g, analyticColor.b, 1.0f)
                    : Vector4.zero;
                fogData.fogAnisotropy = Mathf.Clamp(fog.anisotropy.value, -0.99f, 0.99f);
                fogData.maxFogDistance = enableAnalytic ? cameraData.camera.farClipPlane : scaledDistance;
                fogData.cutoffDistance = scaledDistance;
                fogData.screenFraction = Mathf.Clamp(fog.screenResolutionPercentage.value, 6.25f, 50.0f) * 0.01f;
                fogData.sliceCount = Mathf.Clamp(fog.sliceCount.value, 16, 256);
                fogData.sliceDistributionUniformity = Mathf.Clamp01(fog.sliceDistributionUniformity.value);
                fogData.enableReprojection = (denoising & VolumetricFogDenoisingMode.Reprojection) != 0;
                fogData.enableGaussian = (denoising & VolumetricFogDenoisingMode.Gaussian) != 0;
                fogData.extinctionCutoff = Mathf.Max(0.0f, fog.densityCutoff.value) / worldScale;
                fogData.enableLightCookies = fog.enableLightCookies.value;
                fogData.lightFilter = fog.lightFilter.value;
                fogData.ambientLightMultiplier = Mathf.Max(0.0f, fog.ambientLightMultiplier.value);
                fogData.enableProbeVolumeContribution = fog.enableProbeVolumeContribution.value;
                fogData.probeVolumeContributionWeight = fog.enableProbeVolumeContribution.value
                    ? fog.probeVolumeContributionWeight.value
                    : 0.0f;
                fogData.shadowViewBias = Mathf.Clamp01(fog.shadowViewBias.value);
                fogData.volumetricFogDensityMode = densityMode;
                fogData.volumetricFogBaseHeight = scaledBaseHeight;
                fogData.volumetricFogExponents = volumetricExponents;
                fogData.volumetricFogDensityTexture = fog.densityTexture.value;
                fogData.volumetricFogDensityTextureTiling = Mathf.Max(0.001f, fog.densityTextureTiling.value) / worldScale;

                fogData.analyticFogDensity = extinction;
                fogData.analyticFogDensityMode = densityMode == VolumetricFogDensityMode.Constant
                    ? AnalyticFogDensityMode.Constant
                    : AnalyticFogDensityMode.Height;
                fogData.analyticFogBaseHeight = scaledBaseHeight;
                fogData.analyticFogExponents = volumetricExponents;

                fogData.vBufferParams = new VBufferParams(
                    cameraData.camera,
                    cameraData.cameraTargetDescriptor,
                    fogData.screenFraction,
                    fogData.sliceCount,
                    fogData.cutoffDistance,
                    fogData.sliceDistributionUniformity);
                fogData.encodingParams = fogData.vBufferParams.encodingParams;
                fogData.decodingParams = fogData.vBufferParams.decodingParams;
                fogData.viewportSize = fogData.vBufferParams.viewportSize;
            }
            else
            {
                fogData.fogParamsValid = false;
            }

            using (var builder = renderGraph.AddUnsafePass<PassData>("Volumetric Fog Globals", out var passData, s_ProfilingSampler))
            {
                passData.density = mainLightFogDensity;
                passData.baseHeight = mainLightFogBaseHeight;
                passData.exponents = mainLightFogExponents;

                if (fogData.fogParamsValid && fogData.volumetricFogEnabled)
                {
                    passData.encodingParams = fogData.encodingParams;
                    passData.decodingParams = fogData.decodingParams;
                    passData.viewportSize = fogData.viewportSize;
                    passData.rcpSliceCount = 1.0f / fogData.vBufferParams.sliceCount;
                    float lastSliceDepth = 1.0f - 0.5f / fogData.vBufferParams.sliceCount;
                    passData.lastSliceDist =
                        fogData.decodingParams.x * Mathf.Pow(2.0f, lastSliceDepth * fogData.decodingParams.y)
                        + fogData.decodingParams.z;
                    passData.volumetricFilteringEnabled = fogData.enableGaussian;
                }

                passData.analyticFogColor = fogData.analyticFogColor;
                passData.maxFogDistance = fogData.maxFogDistance;
                passData.analyticFogEnabled = fogData.fogParamsValid && fogData.analyticFogEnabled;
                passData.analyticFogExtinction = fogData.analyticFogDensity;
                passData.analyticFogHeightMode = fogData.analyticFogDensityMode == AnalyticFogDensityMode.Height;
                passData.analyticFogBaseHeight = fogData.analyticFogBaseHeight;
                passData.analyticFogExponents = new Vector4(fogData.analyticFogExponents.x, fogData.analyticFogExponents.y, 0.0f, 0.0f);

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = CommandBufferHelpers.GetNativeCommandBuffer(ctx.cmd);
                    cmd.DisableKeyword(s_VolumetricFogKeyword);

                    cmd.SetGlobalFloat(ShaderIDs._MainLightFogDensity, data.density);
                    cmd.SetGlobalFloat(ShaderIDs._MainLightFogBaseHeight, data.baseHeight);
                    cmd.SetGlobalVector(ShaderIDs._MainLightFogExponents, data.exponents);

                    cmd.SetGlobalVector(SharedIDs._DepthEncodingParams, data.encodingParams);
                    cmd.SetGlobalVector(SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetGlobalVector(SharedIDs._VBufferSize, data.viewportSize);
                    cmd.SetGlobalFloat(SharedIDs._VBufferRcpSliceCount, data.rcpSliceCount);
                    cmd.SetGlobalFloat(ShaderIDs._VBufferLastSliceDist, data.lastSliceDist);
                    cmd.SetGlobalFloat(ShaderIDs._VolumetricFilteringEnabled, data.volumetricFilteringEnabled ? 1.0f : 0.0f);

                    cmd.SetGlobalVector(ShaderIDs._AnalyticFogColor, data.analyticFogColor);
                    cmd.SetGlobalFloat(ShaderIDs._MaxFogDistance, data.maxFogDistance);
                    cmd.SetGlobalFloat(ShaderIDs._AnalyticFogEnabled, data.analyticFogEnabled ? 1.0f : 0.0f);
                    cmd.SetGlobalFloat(ShaderIDs._AnalyticFogExtinction, data.analyticFogExtinction);
                    cmd.SetGlobalFloat(ShaderIDs._AnalyticFogHeightMode, data.analyticFogHeightMode ? 1.0f : 0.0f);
                    cmd.SetGlobalFloat(ShaderIDs._AnalyticFogBaseHeight, data.analyticFogBaseHeight);
                    cmd.SetGlobalVector(ShaderIDs._AnalyticFogExponents, data.analyticFogExponents);
                });
            }
        }
    }
}
