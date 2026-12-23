using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal
{
    public sealed partial class UniversalRenderer
    {
#if UNITY_6000_7_OR_NEWER
        // URP 17.7 keeps one pair of shadow passes per stacked camera while shadow map caching is on.
        internal MainLightShadowCasterPass GetMainLightShadowPass(UniversalCameraData camera, UniversalShadowData shadows) =>
            GetShadowPassGroup(camera, shadows).mainLightShadowmapPass;
        internal AdditionalLightsShadowCasterPass GetAdditionalLightsShadowPass(UniversalCameraData camera, UniversalShadowData shadows) =>
            GetShadowPassGroup(camera, shadows).additionalLightShadowmapPass;
#else
        internal MainLightShadowCasterPass GetMainLightShadowPass(UniversalCameraData camera, UniversalShadowData shadows) =>
            m_MainLightShadowCasterPass;
        internal AdditionalLightsShadowCasterPass GetAdditionalLightsShadowPass(UniversalCameraData camera, UniversalShadowData shadows) =>
            m_AdditionalLightsShadowCasterPass;
#endif

        // SetupRenderGraphCameraProperties is private from URP 17.7.
        internal void RestoreCameraProperties(RenderGraph renderGraph, in TextureHandle target) =>
            SetupRenderGraphCameraProperties(renderGraph, target);
    }
}

namespace UnityEngine.Rendering.Universal.Internal
{
    public partial class MainLightShadowCasterPass
    {
#if UNITY_6000_7_OR_NEWER
        internal bool IsEmptyShadowmap => m_ShadowPassMode == ShadowPassMode.Empty;
#else
        internal bool IsEmptyShadowmap => m_CreateEmptyShadowmap;
#endif
        internal int CascadeCount => m_ShadowCasterCascadesCount;
        internal ShadowSliceData[] CascadeSlices => m_CascadeSlices;
    }

    public partial class AdditionalLightsShadowCasterPass
    {
#if UNITY_6000_7_OR_NEWER
        internal bool IsEmptyShadowmap => m_ShadowPassMode == ShadowPassMode.Empty;
#else
        internal bool IsEmptyShadowmap => m_CreateEmptyShadowmap;
#endif
        internal short[] VisibleLightIndexToAdditionalLightIndex => m_VisibleLightIndexToAdditionalLightIndex;
        internal bool[] VisibleLightIndexToIsCastingShadows => m_VisibleLightIndexToIsCastingShadows;
        internal Vector4[] AdditionalLightIndexToShadowParams => m_AdditionalLightIndexToShadowParams;
        internal Matrix4x4[] ShadowSliceIndexToWorldShadowMatrix => m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix;
        internal ShadowSliceData[] ShadowSlices => m_AdditionalLightsShadowSlices;
    }
}
