using UnityEngine;

namespace Illusion.Rendering.RayTracedGlobalIllumination.UnityRHI
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    internal static class UnityRHIRayTracedGIRegistration
    {
        static UnityRHIRayTracedGIRegistration() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
#if UNITY_EDITOR_WIN
            PathTracingInlineBackend.EditorAvailable = true;
#endif
            // UnityRHI only runs on D3D12, and other backends compiled into the editor register into the same slots.
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D12)
                return;
            PathTracingInlineBackend.Register(() => new UnityRHIPathTracingInlineResourceTable());
            RayTracedGIDenoiserLoader.Register(() => new UnityRHIRayTracedGIDenoiser());
        }
    }
}
