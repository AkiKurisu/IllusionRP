#if ENABLE_UPSCALER_FRAMEWORK
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
    public enum DLSSQualityMode : byte
    {
        [InspectorName("Native (DLAA)")]
        Native = 0,
        Quality = 2,
        Balanced = 3,
        Performance = 4,
        [InspectorName("Ultra Performance")]
        UltraPerformance = 5,
    }

    public enum DLSSPreset : byte
    {
        Default = 0,
        PresetJ = 10,
        PresetK = 11,
    }

    [Serializable]
    public sealed class DLSSUpscalerOptions : UpscalerOptions
    {
        [Tooltip("DLSS performance and quality mode. Native runs DLAA at full internal resolution.")]
        public DLSSQualityMode qualityMode = DLSSQualityMode.Quality;

        [Tooltip("NGX network preset hint for the active quality mode.")]
        public DLSSPreset preset = DLSSPreset.Default;

        [HideInInspector]
        public Vector2 motionVectorScale = Vector2.one;

        private static int QualityOverride => IllusionRuntimeRenderingConfig.Get().DLSSQuality;

        private static bool IsQualityOverridden => QualityOverride is 0 or >= 2 and <= 5;

        internal DLSSQualityMode ActiveQualityMode => IsQualityOverridden ? (DLSSQualityMode)QualityOverride : qualityMode;

        internal bool UsesCustomScaling => resolutionMode == UpscalerResolutionMode.CustomScaling && !IsQualityOverridden;

        // The default presets of the performance modes ignore exposure, which causes banding on near-black backgrounds.
        internal DLSSPreset ActivePreset => preset == DLSSPreset.Default
            && ActiveQualityMode is DLSSQualityMode.Performance or DLSSQualityMode.UltraPerformance
                ? DLSSPreset.PresetK
                : preset;

        public static float GetFixedRenderScale(DLSSQualityMode mode)
        {
            if (mode == DLSSQualityMode.Native)
                return 1.0f;

            return mode switch
            {
                DLSSQualityMode.Quality => 0.67f,
                DLSSQualityMode.Balanced => 0.58f,
                DLSSQualityMode.Performance => 0.50f,
                DLSSQualityMode.UltraPerformance => 0.33f,
                _ => 1.0f,
            };
        }
    }
}
#endif
