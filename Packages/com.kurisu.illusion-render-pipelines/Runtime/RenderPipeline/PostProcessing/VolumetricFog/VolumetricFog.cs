using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering.PostProcessing
{
    public enum VolumetricFogDensityMode
    {
        Constant = 0,
        Height = 1,
        Texture = 2
    }

    public enum VolumetricFogLightFilter
    {
        AllLights = 0,
        DirectionalOnly = 1,
        LocalOnly = 2
    }

    [Flags]
    public enum VolumetricFogDenoisingMode
    {
        None = 0,
        Reprojection = 1 << 0,
        Gaussian = 1 << 1,
        Both = Reprojection | Gaussian
    }

    [Serializable]
    public sealed class VolumetricFogDensityModeParameter : VolumeParameter<VolumetricFogDensityMode>
    {
        public VolumetricFogDensityModeParameter(VolumetricFogDensityMode value, bool overrideState = false)
            : base(value, overrideState) { }
    }

    [Serializable]
    public sealed class VolumetricFogLightFilterParameter : VolumeParameter<VolumetricFogLightFilter>
    {
        public VolumetricFogLightFilterParameter(VolumetricFogLightFilter value, bool overrideState = false)
            : base(value, overrideState) { }
    }

    [Serializable]
    public sealed class VolumetricFogDenoisingModeParameter : VolumeParameter<VolumetricFogDenoisingMode>
    {
        public VolumetricFogDenoisingModeParameter(VolumetricFogDenoisingMode value, bool overrideState = false)
            : base(value, overrideState) { }
    }

    [Serializable]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [VolumeComponentMenu("Illusion/Volumetric Fog")]
    public sealed class VolumetricFog : VolumeComponent, IPostProcessComponent
    {
        [Tooltip("Disabling this completely disables volumetric fog rendering.")]
        public BoolParameter enable = new(false, BoolParameter.DisplayType.EnumPopup);

        [Header("Medium")]
        [Tooltip("Single-scattering albedo of the participating medium.")]
        public ColorParameter albedo = new(Color.white, false, false, true);

        [Tooltip("Controls how fog density varies across world space.")]
        public VolumetricFogDensityModeParameter densityMode = new(VolumetricFogDensityMode.Height);

        [Tooltip("Physical extinction coefficient per logical meter. Higher values make the fog denser and attenuate light faster.")]
        public MinFloatParameter density = new(0.01f, 0.0f);

        [Tooltip("Optional 3D noise texture modulating fog density when Density Mode is Texture.")]
        public Texture3DParameter densityTexture = new(null);

        [Tooltip("3D density texture repetitions per logical meter.")]
        public MinFloatParameter densityTextureTiling = new(1.0f, 0.001f);

        [Tooltip("World height at which height fog stays at full density.")]
        public FloatParameter baseHeight = new(0.0f);

        [Tooltip("World height at which height fog decays to 0.1% of its base density.")]
        public FloatParameter maximumHeight = new(50.0f);

        [Tooltip("Cornette-Shanks phase asymmetry shared across all lights. Positive values favor forward scattering.")]
        public ClampedFloatParameter anisotropy = new(0.4f, -0.99f, 0.99f);

        [Header("Lighting")]
        [Tooltip("Controls which light categories contribute to volumetric scattering. Local punctual lights participate opt-in via VolumetricAdditionalLight.")]
        public VolumetricFogLightFilterParameter lightFilter = new(VolumetricFogLightFilter.AllLights);

        [Tooltip("Applies directional and punctual light cookies inside volumetric fog.")]
        public BoolParameter enableLightCookies = new(true);

        [Tooltip("Multiplier for sky ambient probe in-scattering. Set to 0 for studio scenes driven purely by direct lights and probe volumes.")]
        public ClampedFloatParameter ambientLightMultiplier = new(0.0f, 0.0f, 2.0f);

        [Tooltip("Samples probe volumes (APV or PRTGI) for diffuse indirect scattering in fog.")]
        public BoolParameter enableProbeVolumeContribution = new(false, BoolParameter.DisplayType.Checkbox, true);

        [Tooltip("Weight applied to indirect diffuse scattering sampled from probe volumes.")]
        public ClampedFloatParameter probeVolumeContributionWeight = new(1.0f, 0.0f, 1.0f);

        [Header("Analytic Fallback")]
        [Tooltip("Continues analytic fog beyond the froxel volume distance.")]
        public BoolParameter enableAnalyticFallback = new(false, BoolParameter.DisplayType.Checkbox, true);

        [Tooltip("In-scattered color used by analytic fog beyond the froxel volume.")]
        public ColorParameter analyticFogColor = new(new Color(0.5f, 0.55f, 0.6f, 1.0f), false, false, true);

        [AdditionalProperty]
        [Header("Froxel Volume")]
        [Tooltip("Maximum logical distance from the camera covered by the 3D froxel volume.")]
        public MinFloatParameter distance = new(64.0f, 0.1f);

        [AdditionalProperty]
        [Tooltip("Temporal reprojection and spatial Gaussian filtering applied to the froxel volume.")]
        public VolumetricFogDenoisingModeParameter denoisingMode = new(VolumetricFogDenoisingMode.Both);

        [AdditionalProperty]
        [Tooltip("Froxel grid XY resolution as a percentage of camera resolution. 12.5% corresponds to an 8x8 pixel voxel.")]
        public ClampedFloatParameter screenResolutionPercentage = new(12.5f, 6.25f, 50.0f);

        [AdditionalProperty]
        [Tooltip("Number of logarithmic depth slices along the camera frustum.")]
        public ClampedIntParameter sliceCount = new(64, 16, 256);

        [AdditionalProperty]
        [Tooltip("Controls slice depth spacing from logarithmic (0, more near detail) to uniform (1).")]
        public ClampedFloatParameter sliceDistributionUniformity = new(0.75f, 0.0f, 1.0f);

        [AdditionalProperty]
        [Tooltip("Skips lighting evaluation for voxels whose extinction is at or below this threshold.")]
        public MinFloatParameter densityCutoff = new(0.0001f, 0.0f);

        [AdditionalProperty]
        [Tooltip("View-aligned shadow bias as a fraction of voxel width to reduce thin-geometry self-shadowing.")]
        public ClampedFloatParameter shadowViewBias = new(0.15f, 0.0f, 1.0f);

        private void OnValidate()
        {
            maximumHeight.value = Mathf.Max(baseHeight.value, maximumHeight.value);
        }

        public bool IsActive()
        {
            return enable.value
                && distance.value > 0.0f
                && density.value > 0.0f;
        }
    }
}
