#if ENABLE_UPSCALER_FRAMEWORK
using UnityEngine;
using UnityEngine.Rendering;
using global::UnityRhi;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Illusion.Rendering.UnityRHI
{
#if UNITY_EDITOR
    [InitializeOnLoad]
#endif
    internal static class UnityRHIDLSSRegistration
    {
        static UnityRHIDLSSRegistration() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            DLSSUpscalerOptions.OptimalSettingsQuery = QueryOptimalSettings;
            UpscalerRegistry.Register<UnityRHIDLSSUpscaler, DLSSUpscalerOptions>(
                UnityRHIDLSSUpscaler.UpscalerName);
        }

        private static bool QueryOptimalSettings(int outputWidth, int outputHeight,
            DLSSQualityMode mode, out int renderWidth, out int renderHeight)
        {
#if !UNITY_EDITOR || UNITY_EDITOR_WIN
            return RhiCore.QueryDlssOptimalSettings(outputWidth, outputHeight,
                (UpscalerMode)mode, out renderWidth, out renderHeight);
#else
            renderWidth = outputWidth;
            renderHeight = outputHeight;
            return false;
#endif
        }
    }
}
#endif
