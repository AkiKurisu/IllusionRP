#if CERES_INSTALL
using Ceres.Capture;
using Illusion.Rendering.Shadows;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting;

namespace Illusion.Rendering
{
    [Preserve]
    internal sealed class IllusionCeresCaptureHooks : IRenderPipelineCaptureHooks
    {
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Register()
        {
            RenderPipelineCaptureHooks.Current ??= new IllusionCeresCaptureHooks();
        }

        public bool TryGetTemporalCaptureStatus(Camera camera, out TemporalCaptureStatus status)
        {
            var rendererData = IllusionRendererData.Active;
            if (rendererData == null || !rendererData.TryGetTemporalCaptureStatus(camera, out var source))
            {
                status = default;
                return false;
            }

            status = new TemporalCaptureStatus(source.HasCameraState, source.FrameCount, source.RecommendedWarmupFrames,
                source.IsReady, source.Blockers.ToString());
            return true;
        }

        public IOffscreenCaptureSession BeginOffscreenCapture(Camera source, Camera target)
        {
            var asset = UniversalRenderPipeline.asset;
            if (asset == null)
                return null;

            var renderer = target.TryGetComponent(out UniversalAdditionalCameraData cameraData)
                ? cameraData.scriptableRenderer
                : asset.scriptableRenderer;
            var rendererData = UniversalRenderingUtility.GetRendererData(asset, renderer);
            if (rendererData == null ||
                !UniversalRenderingUtility.TryGetRendererFeature<IllusionRendererFeature>(rendererData, out var feature) ||
                !feature.isActive)
                return null;

            return new CeresOffscreenCaptureSession(new OffscreenCaptureSession(source, target));
        }

        private sealed class CeresOffscreenCaptureSession : IOffscreenCaptureSession
        {
            private readonly OffscreenCaptureSession _capture;

            public CeresOffscreenCaptureSession(OffscreenCaptureSession capture) => _capture = capture;

            public OffscreenCaptureStatus Status => _capture.Completed ? OffscreenCaptureStatus.Complete
                : _capture.SeedSubmitted ? OffscreenCaptureStatus.NeedsFinalRender
                : OffscreenCaptureStatus.Pending;

            public void BeginFinalRender() => _capture.BeginFinalRender();

            public void Dispose() => _capture.Dispose();
        }

        public void CopyCameraData(Camera source, Camera target)
        {
            var sourceData = source.GetComponent<PerObjectShadowLightSource>();
            var targetData = target.GetComponent<PerObjectShadowLightSource>();
            if (!sourceData)
            {
                if (targetData)
                {
                    targetData.Source = null;
                    targetData.enabled = false;
                }

                return;
            }

            if (!targetData)
            {
                targetData = target.gameObject.AddComponent<PerObjectShadowLightSource>();
            }

            targetData.Source = sourceData.Source;
            targetData.enabled = sourceData.isActiveAndEnabled;
        }
    }
}
#endif
