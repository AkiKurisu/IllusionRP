using UnityEngine;

namespace Illusion.Rendering.PathTracing.UnityRHI
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    internal static class UnityRHIPathTracingRegistration
    {
        static UnityRHIPathTracingRegistration() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            // UnityRHI only runs on D3D12, and other backends compiled into the editor register into the same slots.
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D12)
                return;
            PathTracingRayReconstructionLoader.Register(() => new UnityRHIPathTracingRayReconstruction());
            PathTracingInlineDispatchBackend.Register(program => new UnityRHIPathTracingInlineDispatch(program));
            PathTracingOpacityMicromapBackend.Register(() => new UnityRHIPathTracingOpacityMicromaps());
            IllusionLog.VerboseEnabledChanged -= ForwardVerboseEnabled;
            IllusionLog.VerboseEnabledChanged += ForwardVerboseEnabled;
            ForwardVerboseEnabled(IllusionLog.VerboseEnabled);
        }

        private static void ForwardVerboseEnabled(bool enabled) => global::UnityRhi.RhiLog.VerboseEnabled = enabled;
    }
}
