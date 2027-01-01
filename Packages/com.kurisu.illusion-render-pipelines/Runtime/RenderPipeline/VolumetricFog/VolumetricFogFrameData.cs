using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using Illusion.Rendering.PostProcessing;

namespace Illusion.Rendering.VolumetricLighting
{
    internal enum AnalyticFogDensityMode
    {
        Constant = 0,
        Height = 1
    }

    internal static class VolumetricFogShaderIDs
    {
        public static readonly int _CameraDepthTexture = Shader.PropertyToID("_CameraDepthTexture");
        public static readonly int _CameraNearPlane = Shader.PropertyToID("_CameraNearPlane");
        public static readonly int _CameraPositionWS = Shader.PropertyToID("_CameraPositionWS");
        public static readonly int _DepthDecodingParams = Shader.PropertyToID("_DepthDecodingParams");
        public static readonly int _DepthEncodingParams = Shader.PropertyToID("_DepthEncodingParams");
        public static readonly int _VBuffer = Shader.PropertyToID("_VBuffer");
        public static readonly int _VBufferCoordToViewDirWS = Shader.PropertyToID("_VBufferCoordToViewDirWS");
        public static readonly int _VBufferDensity = Shader.PropertyToID("_VBufferDensity");
        public static readonly int _VBufferRcpSliceCount = Shader.PropertyToID("_VBufferRcpSliceCount");
        public static readonly int _VBufferSize = Shader.PropertyToID("_VBufferSize");
        public static readonly int _VBufferSliceCount = Shader.PropertyToID("_VBufferSliceCount");
        public static readonly int _ZBufferParams = Shader.PropertyToID("_ZBufferParams");
    }

    internal sealed class VolumetricFogFrameData : ContextItem
    {
        public bool fogParamsValid;
        public float volumetricFogDensity;
        public Vector4 globalScattering;
        public Vector4 analyticFogColor;
        public float fogAnisotropy;
        public float maxFogDistance;
        public float cutoffDistance;
        public float screenFraction;
        public int sliceCount;
        public float sliceDistributionUniformity;
        public bool enableReprojection;
        public bool enableGaussian;
        public float extinctionCutoff;
        public bool enableLightCookies;
        public VolumetricFogLightFilter lightFilter;
        public bool analyticFogEnabled;
        public float analyticFogDensity;
        public AnalyticFogDensityMode analyticFogDensityMode;
        public float analyticFogBaseHeight;
        public Vector2 analyticFogExponents;
        public bool volumetricFogEnabled;
        public VolumetricFogDensityMode volumetricFogDensityMode;
        public float volumetricFogBaseHeight;
        public Vector2 volumetricFogExponents;
        public Texture volumetricFogDensityTexture;
        public float volumetricFogDensityTextureTiling;
        public float ambientLightMultiplier;
        public bool enableProbeVolumeContribution;
        public float probeVolumeContributionWeight;
        public float shadowViewBias;

        public VBufferParams vBufferParams;

        public TextureHandle maxZMaskTexture;
        public TextureHandle vbufferDensity;
        public TextureHandle vbuffer;
        public TextureHandle opacityTexture;

        public Vector4 encodingParams;
        public Vector4 decodingParams;
        public Vector4 viewportSize;

        public override void Reset()
        {
            fogParamsValid = false;
            volumetricFogDensity = 0f;
            globalScattering = Vector4.zero;
            analyticFogColor = Vector4.zero;
            fogAnisotropy = 0f;
            maxFogDistance = 0f;
            cutoffDistance = 0f;
            screenFraction = 0.125f;
            sliceCount = 64;
            sliceDistributionUniformity = 0.75f;
            enableReprojection = false;
            enableGaussian = false;
            extinctionCutoff = 0f;
            enableLightCookies = false;
            lightFilter = VolumetricFogLightFilter.AllLights;
            analyticFogEnabled = false;
            analyticFogDensity = 0f;
            analyticFogDensityMode = AnalyticFogDensityMode.Constant;
            analyticFogBaseHeight = 0f;
            analyticFogExponents = Vector2.zero;
            volumetricFogEnabled = false;
            volumetricFogDensityMode = VolumetricFogDensityMode.Height;
            volumetricFogBaseHeight = 0f;
            volumetricFogExponents = Vector2.zero;
            volumetricFogDensityTexture = null;
            volumetricFogDensityTextureTiling = 0f;
            ambientLightMultiplier = 0f;
            enableProbeVolumeContribution = false;
            probeVolumeContributionWeight = 0f;
            shadowViewBias = 0.15f;
            vBufferParams = default;
            maxZMaskTexture = TextureHandle.nullHandle;
            vbufferDensity = TextureHandle.nullHandle;
            vbuffer = TextureHandle.nullHandle;
            opacityTexture = TextureHandle.nullHandle;
            encodingParams = Vector4.zero;
            decodingParams = Vector4.zero;
            viewportSize = Vector4.zero;
        }
    }
}
