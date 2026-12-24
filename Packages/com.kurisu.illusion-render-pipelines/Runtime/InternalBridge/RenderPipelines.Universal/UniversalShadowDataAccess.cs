using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal
{
    public sealed partial class UniversalRenderer
    {
        private ShadowPassGroup CurrentShadowPassGroup =>
            GetShadowPassGroup(frameData.Get<UniversalCameraData>(), frameData.Get<UniversalShadowData>());

        internal MainLightShadowCasterPass MainLightShadowPass => CurrentShadowPassGroup.mainLightShadowmapPass;
        internal AdditionalLightsShadowCasterPass AdditionalLightsShadowPass => CurrentShadowPassGroup.additionalLightShadowmapPass;

        internal void RestoreRenderGraphCameraProperties(RenderGraph renderGraph)
        {
            var resources = frameData.Get<UniversalResourceData>();
            SetupRenderGraphCameraProperties(renderGraph,
                resources.activeColorTexture.IsValid() ? resources.activeColorTexture : resources.activeDepthTexture);
        }
    }
}

namespace UnityEngine.Rendering.Universal.Internal
{
    public partial class MainLightShadowCasterPass
    {
        internal bool IsEmptyShadowmap => m_ShadowPassMode == ShadowPassMode.Empty;
        internal int CascadeCount => m_ShadowCasterCascadesCount;
        internal ShadowSliceData[] CascadeSlices => m_CascadeSlices;
    }

    public partial class AdditionalLightsShadowCasterPass
    {
        internal bool IsEmptyShadowmap => m_ShadowPassMode == ShadowPassMode.Empty;
        internal short[] VisibleLightIndexToAdditionalLightIndex => m_VisibleLightIndexToAdditionalLightIndex;
        internal bool[] VisibleLightIndexToIsCastingShadows => m_VisibleLightIndexToIsCastingShadows;
        internal Vector4[] AdditionalLightIndexToShadowParams => m_AdditionalLightIndexToShadowParams;
        internal Matrix4x4[] ShadowSliceIndexToWorldShadowMatrix => m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix;
        internal ShadowSliceData[] ShadowSlices => m_AdditionalLightsShadowSlices;
    }
}
