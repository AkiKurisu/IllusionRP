#if ENABLE_UPSCALER_FRAMEWORK
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#endif

namespace Illusion.Rendering
{
    public static class DLSSSuperResolution
    {
        internal const string UpscalerId = "illusion.dlss";

#if ENABLE_UPSCALER_FRAMEWORK
        private static Upscaling _suspended;

        /// <summary>
        /// Whether the active pipeline asset selects DLSS on this device, regardless of the runtime switch.
        /// </summary>
        public static bool IsAvailable => UniversalRenderPipeline.asset is { } asset
            && UniversalRenderingUtility.SelectsUpscaler(asset, UpscalerId);

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#else
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
#endif
        private static void Initialize()
        {
            RenderPipelineManager.beginContextRendering += ApplyRuntimeSwitch;
        }

        private static void ApplyRuntimeSwitch(ScriptableRenderContext context, List<Camera> cameras)
        {
            var upscaling = UniversalRenderingUtility.GetUpscaling();
            if (upscaling == null) return;

            if (!IllusionRuntimeRenderingConfig.Get().EnableDLSSSuperResolution)
            {
                if (upscaling.activeUpscaler?.upscalerId != UpscalerId) return;
                UniversalRenderingUtility.SelectFallbackUpscaler(UniversalRenderPipeline.asset, UpscalerId);
                _suspended = upscaling;
            }
            else if (_suspended != null)
            {
                // A rebuilt pipeline has already selected its upscaler from the asset.
                if (_suspended == upscaling) upscaling.SetActiveUpscaler(UpscalerId);
                _suspended = null;
            }
        }
#else
        public static bool IsAvailable => false;
#endif
    }
}
