using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    public static class UpscalerSelection
    {
        public const string DLSS = "illusion.dlss";

        private static Upscaling _pipeline;
        private static string _preference;
        private static bool _dlssAllowed;

        public static string Resolve(string preference)
        {
            bool allowDLSS = IllusionRuntimeRenderingConfig.Get().EnableDLSSSuperResolution;
            return UniversalRenderingUtility.ResolveUpscaler(preference, allowDLSS ? null : DLSS);
        }

        public static bool IsAvailable(string id) => Resolve(id) == id;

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
            var pipeline = UniversalRenderingUtility.GetUpscaling();
            if (pipeline == null) return;

            var config = IllusionRuntimeRenderingConfig.Get();
            if (_pipeline == pipeline && _preference == config.Upscaler && _dlssAllowed == config.EnableDLSSSuperResolution)
                return;

            _pipeline = pipeline;
            _preference = config.Upscaler;
            _dlssAllowed = config.EnableDLSSSuperResolution;
            string id = Resolve(_preference);
            if (pipeline.activeUpscaler?.upscalerId != id)
                pipeline.SetActiveUpscaler(id);
        }
    }
}
