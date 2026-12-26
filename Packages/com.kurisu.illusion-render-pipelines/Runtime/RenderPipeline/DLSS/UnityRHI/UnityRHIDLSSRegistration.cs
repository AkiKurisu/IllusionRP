#if ENABLE_UPSCALER_FRAMEWORK
using UnityEngine;
using UnityEngine.Rendering;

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
            UpscalerRegistry.Register<UnityRHIDLSSUpscaler, DLSSUpscalerOptions>(
                UnityRHIDLSSUpscaler.UpscalerId, UnityRHIDLSSUpscaler.UpscalerName);
        }
    }
}
#endif
