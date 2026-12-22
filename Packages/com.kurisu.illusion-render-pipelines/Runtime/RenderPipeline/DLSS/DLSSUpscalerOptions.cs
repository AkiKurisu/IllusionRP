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
        internal delegate bool OptimalSettingsResolver(int outputWidth, int outputHeight,
            DLSSQualityMode mode, out int renderWidth, out int renderHeight);

        internal static OptimalSettingsResolver OptimalSettingsQuery;

        [Tooltip("DLSS performance and quality mode. Native runs DLAA at full internal resolution.")]
        public DLSSQualityMode qualityMode = DLSSQualityMode.Quality;

        [Tooltip("When enabled, Quality Mode drives the internal resolution and URP Render Scale. When disabled, Render Scale drives the DLSS input size.")]
        public bool fixedResolutionMode = true;

        [Tooltip("NGX network preset hint for the active quality mode.")]
        public DLSSPreset preset = DLSSPreset.Default;

        [HideInInspector]
        public Vector2 motionVectorScale = Vector2.one;

        public static float GetFixedRenderScale(DLSSQualityMode mode)
        {
            if (mode == DLSSQualityMode.Native)
                return 1.0f;

            const int referenceWidth = 1920;
            const int referenceHeight = 1080;
            if (OptimalSettingsQuery != null &&
                OptimalSettingsQuery(referenceWidth, referenceHeight, mode, out int renderWidth, out _))
            {
                return Mathf.Clamp((float)renderWidth / referenceWidth, 0.1f, 1.0f);
            }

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
